using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using Dalamud.Game.ClientState.Party;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace AEAssist4.Framework.MemApi;

// 动作执行 MemApi 适配器：目标解析锁定、提交前 live 校验，并把结果回派给宿主。
[Service(typeof(IMemApiAction))]
public sealed class MemApiAction : IMemApiAction, IFrameworkUpdate
{
    public const byte GcdCooldownGroup = 58;

    private static readonly string[] StandardHotbarAddons =
    [
        "_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03", "_ActionBar04",
        "_ActionBar05", "_ActionBar06", "_ActionBar07", "_ActionBar08", "_ActionBar09"
    ];

    private readonly IDataManager _dataManager;
    private readonly IObjectTable _objectTable;
    private readonly IPlayerState _playerState;
    // 静态 Action 表元信息缓存（ClassJobLevel 与 TargetArea 在运行期不变），避免每帧对每个动作查 Excel。
    private readonly Dictionary<uint, (byte ClassJobLevel, bool TargetArea, bool Found)> _actionMetaCache = new();

    private float _animationLock;

    // `PlayerState.Attributes` 的下标：FFXIVClientStructs 的 `PlayerAttribute` 枚举镜像 BaseParam 行号，
    // CriticalHit = 27、DirectHitRate = 22、Determination = 44、SkillSpeed = 45、SpellSpeed = 46。
    // 前三个是伤害判定的输入（暴击/直击/信念），后两个喂 GCD 公式。
    private const int CriticalHitAttributeIndex = 27;
    private const int DirectHitAttributeIndex = 22;
    private const int DeterminationAttributeIndex = 44;
    private const int SkillSpeedAttributeIndex = 45;
    private const int SpellSpeedAttributeIndex = 46;
    private uint? _criticalHit;
    private uint? _directHit;
    private uint? _determination;
    private uint? _skillSpeed;
    private uint? _spellSpeed;

    public MemApiAction(IDataManager dataManager, IObjectTable objectTable, IPlayerState playerState)
    {
        _dataManager = dataManager;
        _objectTable = objectTable;
        _playerState = playerState;
    }

    int IFrameworkUpdate.Priority => UpdatePriorities.MemApiActionTracking;

    unsafe void IFrameworkUpdate.OnFrameworkUpdate()
    {
        var am = ActionManager.Instance();
        if (am != null)
        {
            // `ActionManager.AnimationLock` 是**秒**（游戏里的动画锁计时器，float）；而接口契约与下游全是毫秒
            // （`IMemApiAction.cs:9`、`ExecutionHostState.AnimationLockMs`、`CombatScheduler.cs:298`）。
            // 不乘 1000 的后果：窗口里的 lock 恒为 0（`(long)0.54`），weave 容量把 540ms 的锁算成 0.54ms。
            _animationLock = am->AnimationLock * 1000f;
        }

        // 属性表在 UIState 里（`UIState.Instance()->PlayerState.Attributes`），不在 ActionManager 上；
        // 与 ActionManager 分开判空：动作锁读不到时，速度仍然可能是可读的。
        var ui = UIState.Instance();
        if (ui == null)
            return;

        // `Attributes` 的静态类型是 int；这些是正数，显式转成契约面上的 uint?。
        _criticalHit = (uint)ui->PlayerState.Attributes[CriticalHitAttributeIndex];
        _directHit = (uint)ui->PlayerState.Attributes[DirectHitAttributeIndex];
        _determination = (uint)ui->PlayerState.Attributes[DeterminationAttributeIndex];
        _skillSpeed = (uint)ui->PlayerState.Attributes[SkillSpeedAttributeIndex];
        _spellSpeed = (uint)ui->PlayerState.Attributes[SpellSpeedAttributeIndex];
    }

    // ── 施法跟踪 ────────────────────────────────────────────────

    public float AnimationLock => _animationLock;

    public uint? SkillSpeed => _skillSpeed;

    public uint? SpellSpeed => _spellSpeed;

    public uint? CriticalHit => _criticalHit;

    public uint? DirectHit => _directHit;

    public uint? Determination => _determination;

    // ── 就绪判定 ────────────────────────────────────────────────────

    public unsafe bool IsUnlocked(uint spellId)
    {
        var am = ActionManager.Instance();
        return am != null && am->GetActionStatus(ActionType.Action, spellId) != 559;
    }

    public unsafe bool IsReady(uint spellId)
    {
        var am = ActionManager.Instance();
        return am != null && am->GetActionStatus(ActionType.Action, spellId) == 0;
    }

    public unsafe bool IsReadyOnTarget(uint spellId, ulong targetObjectId)
    {
        var manager = ActionManager.Instance();
        return manager != null && manager->GetActionStatus(ActionType.Action, spellId, targetObjectId) == 0;
    }

    public unsafe PhantomActionSlots ReadPhantomActions()
    {
        if (DutyActionManager.Addresses.GetInstanceIfReady.Value == 0)
            return default;

        // 游戏当前启用副本动作后才读取槽位；动作的冷却、资源和解锁条件仍交给原生就绪检查。
        var manager = DutyActionManager.GetInstanceIfReady();
        if (manager == null || !manager->ActionActive[0])
            return default;
        var ids = manager->ActionId;
        var length = Math.Min(PhantomActionSlots.Count, Math.Min(manager->NumValidSlots, ids.Length));
        PhantomActionSlots slots = default;
        for (var index = 0; index < length; index++)
            slots[index] = ids[index];
        return slots;
    }

    // 留一点余量给游戏的约半秒排队窗；技能自己的复唱也必须能随本次 GCD 一起转好。
    private const float GcdQueueLeadMs = 450;

    public unsafe bool CanQueueGcd(uint spellId, float cooldownRemainingMs, ulong targetObjectId = 0xE000_0000)
    {
        if (!(cooldownRemainingMs is >= 0 and <= GcdQueueLeadMs) || AnimationLock > 0)
            return false;
        var gcdRemaining = GetRemainingGCDMs();
        if (!(gcdRemaining is > 0 and <= GcdQueueLeadMs) || cooldownRemainingMs > gcdRemaining + 1)
            return false;

        var manager = ReadableInstance();
        return manager != null && !manager->ActionQueued
            && manager->GetActionStatus(ActionType.Action, manager->GetAdjustedActionId(spellId), targetObjectId,
                checkRecastActive: false) == 0;
    }

    public bool IsLevelEnough(uint spellId)
    {
        var local = _objectTable.LocalPlayer;
        if (local == null) return false;
        return IsLevelEnoughForLevel(spellId, EffectivePlayerLevel);
    }

    internal int GetEffectivePlayerLevel() => EffectivePlayerLevel;

    private bool IsLevelEnoughForLevel(uint spellId, int effectiveLevel)
    {
        var meta = ReadActionMeta(spellId);
        return meta.Found && effectiveLevel >= meta.ClassJobLevel;
    }

    private (byte ClassJobLevel, bool TargetArea, bool Found) ReadActionMeta(uint spellId)
    {
        if (_actionMetaCache.TryGetValue(spellId, out var cached))
            return cached;

        var meta = _dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>() is { } sheet
            && sheet.TryGetRow(spellId, out var row)
            ? (row.ClassJobLevel, row.TargetArea, true)
            : ((byte)0, false, false);
        _actionMetaCache[spellId] = meta;
        return meta;
    }

    // 帧采样热路径批量读取单个动作的全部实时状态：复用同一次 ActionManager 指针、GetAdjustedActionId 与 GetActionStatus。
    internal unsafe ActionStateSnapshot SampleActionState(
        AEAssist4.CombatRoutine.ActionSamplerEntry entry,
        int effectiveLevel,
        long animationLockMs,
        out uint resolved,
        out bool unlocked)
    {
        var am = ReadableInstance();
        resolved = entry.RequiresReplacementResolution && am != null
            ? am->GetAdjustedActionId(entry.CanonicalId)
            : entry.CanonicalId;

        var adjusted = am != null ? am->GetAdjustedActionId(resolved) : resolved;
        var cap = am != null ? Math.Max((int)ActionManager.GetMaxCharges(adjusted, (uint)effectiveLevel), 1) : 0;
        var current = am != null ? am->GetCurrentCharges(resolved) : 0u;
        var group = am != null ? am->GetRecastGroup((int)ActionType.Action, adjusted) : -1;
        var resolvedGroup = am != null
            ? (resolved == adjusted ? group : am->GetRecastGroup((int)ActionType.Action, resolved))
            : -1;
        var detail = group >= 0 ? Detail(am, group) : null;

        float perChargeSeconds = group < 0 || am == null
            ? 0f
            : group != GcdRecastGroup && cap > 1
                ? SingleChargeSeconds(adjusted)
                : am->GetRecastTimeForGroup(group);

        var durationMs = am == null ? 0d : perChargeSeconds * 1000d;

        float remainingMs;
        if (am == null)
        {
            remainingMs = CooldownUnknownMs;
        }
        else
        {
            var readySeconds = group < 0
                ? 0f
                : detail == null
                    ? CooldownUnknownMs
                    : detail->IsActive ? MathF.Max(0f, perChargeSeconds - detail->Elapsed) : 0f;
            var extra = am->GetAdditionalRecastGroup(ActionType.Action, adjusted);
            if (extra >= 0)
                readySeconds = MathF.Max(readySeconds, GroupRemainingSeconds(am, extra));
            remainingMs = readySeconds * 1000f;
        }

        float nextChargeMs;
        if (am == null)
        {
            nextChargeMs = CooldownUnknownMs;
        }
        else if (cap <= 1 || am->GetCurrentCharges(adjusted) >= cap)
        {
            nextChargeMs = 0f;
        }
        else if (detail == null)
        {
            nextChargeMs = CooldownUnknownMs;
        }
        else
        {
            var perCharge = SingleChargeSeconds(adjusted);
            if (perCharge <= 0f)
            {
                nextChargeMs = 0f;
            }
            else
            {
                var progress = detail->Elapsed % perCharge;
                nextChargeMs = (progress <= 0f ? perCharge : perCharge - progress) * 1000f;
            }
        }

        var actionStatus = am != null ? am->GetActionStatus(ActionType.Action, resolved) : uint.MaxValue;
        unlocked = am != null && actionStatus != 559 && IsLevelEnoughForLevel(resolved, effectiveLevel);
        var ready = am != null && actionStatus == 0;
        var usable = unlocked && (ready
            || (entry.Kind == (byte)CombatRoutine.Contracts.ActionKind.Gcd
                && entry.TargetCompatibility != (byte)ActionTargetCompatibility.Ground
                && CanQueueGcd(resolved, remainingMs)));

        var castTimeMs = am != null ? Math.Max(0, ActionManager.GetAdjustedCastTime(ActionType.Action, adjusted)) : 0L;
        ushort? recastGroup = resolvedGroup < 0 ? null : (ushort)Math.Min(resolvedGroup, ushort.MaxValue);
        var offCooldown = am != null && am->IsActionOffCooldown(ActionType.Action, adjusted);
        var resourceSufficient = am != null && am->CheckActionResources(ActionType.Action, adjusted) == 0;

        return new ActionStateSnapshot(
            entry.Key,
            Availability.Available,
            entry.CanonicalId,
            resolved,
            unlocked,
            usable,
            (long)Math.Max(0d, durationMs),
            (long)Math.Max(0f, remainingMs),
            (byte)Math.Clamp(current, 0u, byte.MaxValue),
            (byte)Math.Clamp(cap, 0, byte.MaxValue),
            (long)Math.Max(0f, nextChargeMs),
            castTimeMs,
            animationLockMs,
            recastGroup,
            ActionManager.GetActionRange(resolved),
            (ActionTargetCompatibility)entry.TargetCompatibility,
            IsOffCooldown: offCooldown,
            IsResourceSufficient: resourceSufficient);
    }

    // 冷却是否转好交给游戏判定：它会算上滑步窗口，拿 Total/Elapsed 自己比会漏掉那一段。
    public unsafe bool IsActionOffCooldown(uint spellId)
    {
        var am = ActionManager.Instance();
        return am != null && am->IsActionOffCooldown(ActionType.Action, am->GetAdjustedActionId(spellId));
    }

    // 资源检查只看资源：返回 0 表示资源这一项没问题，非 0 就是缺（572 = 资源不足）。
    // 它不看冷却也不看目标条件——这正是 IsReady 之外作者需要的那个细分。
    public unsafe bool IsResourceSufficient(uint spellId)
    {
        var am = ActionManager.Instance();
        return am != null && am->CheckActionResources(ActionType.Action, am->GetAdjustedActionId(spellId)) == 0;
    }

    // ── GCD ──────────────────────────────────────────────────────────

    // GCD 的复唱组下标：Action 表的 CooldownGroup 是 1 基的，GetRecastGroupDetail 收 0 基下标，
    // 所以取 GcdCooldownGroup - 1。对 GCD 来说走的就是这一个组。
    private const int GcdRecastGroup = GcdCooldownGroup - 1;

    public unsafe float GetGCDDurationMs()
    {
        var am = ReadableInstance();
        if (am == null) return 0f;
        // 走 GetRecastTimeForGroup 而不是直读 RecastDetail.Total：前者会修正
        // "多充能技能在低等级还被锁在一层"的那种情况，直读会给出未修正的值。
        // 读不到时报 0（= 时长未知）。这个值只喂 `SecondHalfOpen` 那个相位提示，
        // **不参与任何 lane 的开关**（两条 lane 分别看 GcdRemainingMs 与容量闸门），
        // 所以这里没有"取错值就多插一个技能"的风险，不必套用下面 GCD 剩余的那个保守常量。
        return am->GetRecastTimeForGroup(GcdRecastGroup) * 1000f;
    }

    // 读不到 GCD 剩余时的返回值。**0 和 +∞ 都是错的，两个都会把一条 lane 敞开**：
    //   0  → GCD 排队窗口放行（`CombatScheduler.CalculateWindow` 的 `GcdRemainingMs <= ActionQueueWindowMs`，
    //        也就是 `CombatScheduler.cs:249`），多插一个 GCD；
    //   +∞ → 自 .NET 9 起 float→int 转换是**饱和**的，`(int)((∞ - 180) / 600)` 得到 int.MaxValue，
    //        `AllowedWeaves` 于是变成策略上限 2，**oGCD lane 反而敞开**。
    // 保守值是"两条 lane 都关"的那一段：`v > 500` 关掉 GCD 窗口（排队窗口 `ActionQueueWindowMs = 500`），
    // 而 `(v - AnimationLockMs - LatencyMs - SafetyMarginMs) / WeaveLockBudgetMs` 必须截断为 0 才能让容量闸门
    // 挡住所有 oGCD。按默认值（`AnimationLockMs = 0`、`LatencyMs = 80`、`SafetyMarginMs = 100`、
    // `WeaveLockBudgetMs = 600`，见 `ActionExecutionHost.cs:8-34`）就是 `(v - 180) / 600 < 1`，即 `v < 780`。
    // 所以守恒区间是 **500 < v < 780**，取中段的 600。这个点已经被既有测试钉住：
    // `CombatSchedulerTests.cs:115-117` 断言 gcd = 600 ⇒ `CanSubmitGcd == false` 且 `CanSubmitOgcd == false`。
    private const float GcdUnreadableRemainingMs = 600f;

    public unsafe float GetRemainingGCDMs()
    {
        var am = ReadableInstance();
        if (am == null) return GcdUnreadableRemainingMs;
        var detail = GcdDetail(am);
        if (detail == null) return GcdUnreadableRemainingMs;
        return MathF.Max(0f, am->GetRecastTimeForGroup(GcdRecastGroup) - detail->Elapsed) * 1000f;
    }

    public unsafe ComboSnapshot? ReadCombo()
    {
        var manager = ReadableInstance();
        if (manager == null)
            return null;

        var combo = manager->Combo;
        if (!float.IsFinite(combo.Timer))
            return null;
        if (combo.Action == 0 || combo.Timer <= 0)
            return default(ComboSnapshot);

        return new ComboSnapshot(combo.Action, (long)Math.Ceiling(combo.Timer * 1000d));
    }

    // ── 复唱组的判空入口 ─────────────────────────────────────────────
    //
    // `GetRecastGroupDetail` 会返回 null（登录 / 切图 / 换区的窗口期），同文件另外几处本来就为它判了空，
    // 说明它不是"理论上不会发生"。这里把判空收敛成两个入口，全部读复唱组的调用点都从它们过，
    // 免得下一个人再写一处裸解引用。
    //
    // 返回值取 `RecastDetail*` 而不是 `RecastDetail?`：这是判空的**入口**，不是对外读数，
    // 保持指针形态就不必在每个调用点多写一次 `.Value`。
    //
    // `am == null` 那一半**不可达**（调用方要么先过 `ReadableInstance()`，要么由
    // `ActionManager.Instance()` 直接抛），属于"取不到 `Instance()`"那一族死守卫；
    // 判据与死分支说明见 `MemApi/AGENTS.md` 的"Instance() 的两种读不到"一节。
    // `group` 的越界判与 `GetRecastGroupDetail` 自身返回 null 这一支**本机无法验证**。
    /// <summary>某个复唱组的读数；读不到（<paramref name="am"/> 为空、组号越界、游戏返回 null）报 null。</summary>
    private static unsafe RecastDetail* Detail(ActionManager* am, int group)
    {
        if (am == null || group < 0 || group >= RecastGroupCapacity) return null;
        return am->GetRecastGroupDetail(group);
    }

    /// <summary>GCD 复唱组的读数；读不到报 null。</summary>
    private static unsafe RecastDetail* GcdDetail(ActionManager* am) => Detail(am, GcdRecastGroup);

    // `ActionManager.Instance()` 有**两种**读不到：地址解析不上时报 null（真机上的登录 / 切图窗口期），
    // 而脱离游戏进程时它**直接抛** `InvalidOperationException`（FFXIVClientStructs 的解析器没有初始化，
    // 模拟器与无头测试就是这个情形——抛在 `ActionManager.Instance()` 里面，走不到下面的 `== null`）。
    // 对调用方来说这两者是同一件事："读不到"。只有把它们收敛成同一个 null，
    // 上面那几处 `am == null` 的保守返回才是**可及、可测**的，而不是一段写了但永远不走的分支。
    //
    // 复唱、提交闸门与连击快照都走这里，由各读数的调用点决定读不到时的取舍。
    private static unsafe ActionManager* ReadableInstance()
    {
        try
        {
            return ActionManager.Instance();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // ── 冷却 ─────────────────────────────────────────────────────

    // 复唱组的读数按 RecastDetail 的"资源条"语义来，别当成普通的 CD 倒计时：
    //   Total   = 把整条资源条从空攒满要多久（多充能技能 = 单次复唱 × 满充能层数）
    //   Elapsed = 当前攒了多少；用掉一层会扣除"单次复唱"那么多，不是清零
    // 所以"还要多久能用"= max(0, 单次复唱 − Elapsed)：Elapsed 一旦超过单次复唱，
    // 就说明手里至少还握着一层，这时候动作本来就可用。
    // 拿 Total − Elapsed 当"冷却剩余"是错的——那是"攒满所有层"的时间，
    // 两层充能的技能剩一层时会报"还要 30 秒"，其实现在就能按。
    public unsafe float GetCooldownMs(uint spellId)
    {
        var am = ReadableInstance();
        if (am == null) return CooldownUnknownMs;
        var adjusted = am->GetAdjustedActionId(spellId);
        var ready = MainReadyInSeconds(am, adjusted);
        // 附加复唱组：这个动作除了主冷却之外自己还挂的那个（非 spell 恒为 -1）。两个都得等，取较大者。
        var extra = am->GetAdditionalRecastGroup(ActionType.Action, adjusted);
        if (extra >= 0)
            ready = MathF.Max(ready, GroupRemainingSeconds(am, extra));
        return ready * 1000f;
    }

    // "还要多久能用"读不到时的返回值。**0 是个乐观值，不能用**：0 在这个域里是"现在就能按"，
    // 帧快照会照它把 `CooldownRemainingMs` 填成 0，而 `FrameQuery.ActionReadySoon` 只判
    // `remaining <= withinMs`——于是"没采到"被读成"就绪在即"，作者侧的等待/保留判定会因此提前开闸。
    // +∞ 是"没读到"的唯一诚实取值，也和模拟世界那条既有约定同口径（`SimulatedCombatWorld.Submission.cs:102`
    // 的 `UnavailableDurationMs`，模拟侧的两个"还要多久"读不到时报的就是它）。
    // 注意它落到帧上会被 `(long)` 饱和成 `long.MaxValue`，那仍然是保守的那一侧（远端 > 任何窗口）。
    private const float CooldownUnknownMs = float.PositiveInfinity;

    /// <summary>下一层充能还要多久（ms）；已经满充能时为 0，读不到时为 <see cref="float.PositiveInfinity"/>。
    /// 与 <see cref="GetCooldownMs"/> 的区别：后者回答"现在能不能按"，这个回答"再攒一层要多久"。</summary>
    public unsafe float GetNextChargeMs(uint spellId)
    {
        var am = ReadableInstance();
        if (am == null) return CooldownUnknownMs;
        var adjusted = am->GetAdjustedActionId(spellId);
        var cap = EffectiveChargeCap(adjusted);
        if (cap <= 1) return 0f;
        if (am->GetCurrentCharges(adjusted) >= cap) return 0f;

        var group = am->GetRecastGroup((int)ActionType.Action, adjusted);
        var detail = Detail(am, group);
        if (detail == null) return CooldownUnknownMs;
        var perCharge = SingleChargeSeconds(adjusted);
        if (perCharge <= 0f) return 0f;
        // 攒满一层是 Elapsed 跨过单次复唱的下一个整数倍；刚好整除时说明刚用掉一层，等满一整轮。
        var progress = detail->Elapsed % perCharge;
        return (progress <= 0f ? perCharge : perCharge - progress) * 1000f;
    }

    /// <summary>单次复唱时长（不是剩余）。名字与 <see cref="ActionManager.GetRecastTime"/> 撞车，
    /// 读的时候注意：这里返回"按一次要等多久"，多充能技能报的是**单层**时长而不是攒满一条的时间；
    /// 剩余要看 <see cref="GetCooldownMs"/>。</summary>
    public unsafe TimeSpan GetRecastTime(uint spellId)
    {
        var am = ActionManager.Instance();
        if (am == null) return TimeSpan.Zero;
        var adjusted = am->GetAdjustedActionId(spellId);
        return TimeSpan.FromSeconds(MainPerChargeSeconds(am, adjusted));
    }

    private int EffectiveChargeCap(uint adjusted)
        => Math.Max((int)ActionManager.GetMaxCharges(adjusted, (uint)EffectivePlayerLevel), 1);

    // 复唱组的总时长可能仍按未同步的层数记账（如 60 级虹吸弹的总时长为 90 秒，手里只有两层）。
    // 多充能动作直接问客户端每层复唱。其余动作继续读组时长，公共 GCD 随最后使用的战技变化。
    private static unsafe float SingleChargeSeconds(uint adjusted)
        => ActionManager.GetAdjustedRecastTime(ActionType.Action, adjusted) / 1000f;

    private unsafe float MainPerChargeSeconds(ActionManager* am, uint adjusted)
    {
        var group = am->GetRecastGroup((int)ActionType.Action, adjusted);
        if (group < 0) return 0f;
        return group != GcdRecastGroup && EffectiveChargeCap(adjusted) > 1
            ? SingleChargeSeconds(adjusted)
            : am->GetRecastTimeForGroup(group);
    }

    // 主复唱组的"还要多久能用"；读不到复唱组时报"未知"（+∞）而不是 0。
    // 0 会被读成"现在就能按"，理由见 `CooldownUnknownMs`。
    private unsafe float MainReadyInSeconds(ActionManager* am, uint adjusted)
    {
        var group = am->GetRecastGroup((int)ActionType.Action, adjusted);
        if (group < 0) return 0f;
        var detail = Detail(am, group);
        return detail == null ? CooldownUnknownMs
            : detail->IsActive ? MathF.Max(0f, MainPerChargeSeconds(am, adjusted) - detail->Elapsed) : 0f;
    }

    // 某个复唱组的剩余时长，按单次冷却算（附加组不分充能——它是"除了主冷却之外另挂的一个冷却"）。
    // 读不到时同样报"未知"：这个值会和主冷却取较大者，报 0 等于放行。
    private static unsafe float GroupRemainingSeconds(ActionManager* am, int group)
    {
        var detail = Detail(am, group);
        if (detail == null) return CooldownUnknownMs;
        return MathF.Max(0f, am->GetRecastTimeForGroup(group) - detail->Elapsed);
    }

    // ── 充能次数 ──────────────────────────────────────────────────────

    public unsafe uint CurrentCharges(uint spellId)
    {
        var am = ActionManager.Instance();
        return am != null ? am->GetCurrentCharges(spellId) : 0u;
    }

    public unsafe int MaxCharges(uint spellId)
    {
        var am = ActionManager.Instance();
        // 等级同步会去掉增加充能的特性。无充能动作返回 0，逻辑上仍算一层。
        return am != null ? EffectiveChargeCap(am->GetAdjustedActionId(spellId)) : 0;
    }

    private int EffectivePlayerLevel
        => _playerState.IsLoaded && _playerState.EffectiveLevel > 0
            ? _playerState.EffectiveLevel : _objectTable.LocalPlayer?.Level ?? 0;

    // ── 连击 ────────────────────────────────────────────────────────

    public unsafe uint CheckActionChange(uint spellId)
    {
        var am = ActionManager.Instance();
        return am != null ? am->GetAdjustedActionId(spellId) : spellId;
    }

    // ── 射程 / 视线 ─────────────────────────────────────────────────

    // 射程与视线都问游戏自己——GetActionInRangeOrLoS 的返回值同时覆盖两者：
    // 566 超出技能距离，562 视线被挡。别自己再打一条射线判遮挡：那是第二套判定，
    // 会和游戏结论打架（游戏还知道这个技能到底要不要视线），而且白费一次 raycast。
    // 两个码分开报是因为宿主的错误码也分开，合成一个 bool 会让"隔着墙"永远显示成"太远了"。
    public unsafe ActionRangeCheck CheckActionRange(uint spellId, ResolvedActionTarget frozenTarget)
    {
        // 地面指向技能：坐标是玩家自己瞄的，射程由游戏在真正施加时夹取，这里不做判定。
        if (frozenTarget.Kind == ResolvedActionTargetKind.Location)
            return ActionRangeCheck.Ok;

        var am = ActionManager.Instance();
        var player = _objectTable.LocalPlayer;
        if (am == null || player == null)
            return ActionRangeCheck.TargetUnresolved;
        // 提交目标是锁定后的对象，不是当前选中目标——所以必须按它自己的坐标判定。
        if (ResolveEntity(frozenTarget.ObjectId).GameObject is not { } targetObject)
            return ActionRangeCheck.TargetUnresolved;

        var meta = ReadActionMeta(spellId);
        if (!meta.Found)
            return ActionRangeCheck.TargetUnresolved;
        // 地面 AoE 类动作没有可判定的目标，游戏也只要求能放下。
        if (meta.TargetArea)
            return ActionRangeCheck.Ok;

        var source = (GameObject*)(void*)player.Address;
        var target = (GameObject*)(void*)targetObject.Address;
        if (source == null || target == null)
            return ActionRangeCheck.TargetUnresolved;

        // 游戏返回的是 LogMessage 行号：0 = 没问题，566 = 超出技能距离，562 = 视线被挡。
        return ActionManager.GetActionInRangeOrLoS(am->GetAdjustedActionId(spellId), source, target) switch
        {
            OutOfRangeCode => ActionRangeCheck.OutOfRange,
            LineOfSightBlockedCode => ActionRangeCheck.LineOfSightBlocked,
            _ => ActionRangeCheck.Ok
        };
    }

    // GetActionInRangeOrLoS 的返回码（LogMessage 行号）：566 超出技能距离，562 视线被挡。
    // 判据与取舍见上面 `CheckActionRange` 的说明。
    private const uint OutOfRangeCode = 566;
    private const uint LineOfSightBlockedCode = 562;

    public float GetActionRange(uint spellId) => ActionManager.GetActionRange(spellId);

    // 复唱组下标：GetRecastGroup 返回负数表示这个动作没有组。作者用它判"同一个组＝共用复唱计时"。
    public unsafe ushort? RecastGroup(uint spellId)
    {
        var am = ActionManager.Instance();
        if (am == null) return null;
        var group = am->GetRecastGroup((int)ActionType.Action, spellId);
        return group < 0 ? null : (ushort)Math.Min(group, ushort.MaxValue);
    }

    // ── 咏唱 ────────────────────────────────────────────────────

    // 咏唱时长：瞬发动作返回 0，那是真实事实而不是缺失。
    public unsafe long GetCastTimeMs(uint spellId)
    {
        var am = ActionManager.Instance();
        if (am == null) return 0;
        var adjusted = am->GetAdjustedActionId(spellId);
        return Math.Max(0, ActionManager.GetAdjustedCastTime(ActionType.Action, adjusted));
    }

    // 每帧调用（CombatRoutineService）。
    // 当前签名返回 uint，读不到时返回 0（表示未读条）。
    // 此处对 Address == 0 及 GetCastInfo() 为空做守卫防御，避免无效地址解引用。
    public uint CurrentCastingActionId() => NativeBattleCast.Read(_objectTable.LocalPlayer?.Address ?? 0)?.ActionId ?? 0u;

    public unsafe void SuppressCombatActions(ulong expectedPlayerId)
    {
        if (_objectTable.LocalPlayer is not { Address: not 0 } player || player.EntityId != expectedPlayerId)
            return;

        // ActionQueued 是原生队列的有效位；保留动作、目标等其余字段交给游戏覆盖。
        var manager = ReadableInstance();
        if (manager != null && manager->ActionQueued)
            manager->ActionQueued = false;

        var ui = UIState.Instance();
        if (ui == null)
            return;

        if (Hotbar.MemberFunctionPointers.CancelCast != null && NativeBattleCast.Read(player.Address) is { IsCasting: true })
            ui->Hotbar.CancelCast();
        if (ui->WeaponState.AutoAttackState.IsAutoAttacking && AutoAttackState.MemberFunctionPointers.Set != null)
            ui->WeaponState.AutoAttackState.Set(false);
    }

    // ── 道具 / 药水 ───────────────────────────────────────────────────

    // 道具不走动作采样: 复唱按 ActionType.Item 直接问复唱计时器, 不自己算 recast group,
    // 免得把物品的 group 映射搞错(物品的 group 来自 Item 表, 与技能不是一套)。
    public unsafe ItemStateRead ReadItemState(uint itemId)
    {
        var am = ActionManager.Instance();
        if (am == null)
            return default;

        var inventory = InventoryManager.Instance();
        // 只看背包: 装备栏/军械库对消耗品没有意义, 显式关掉避免把同名装备算成"持有"。
        var owned = inventory != null && inventory->GetInventoryItemCount(itemId, false, false, false, 0) > 0;
        var active = am->IsRecastTimerActive(ActionType.Item, itemId);
        return new ItemStateRead(owned, active,
            am->GetRecastTime(ActionType.Item, itemId) * 1000f,
            am->GetRecastTimeElapsed(ActionType.Item, itemId) * 1000f);
    }

    // 复唱组数量：对应 ActionManager 的定长 _cooldowns 数组，用来整表比对"哪个组刚被触发"。
    private const int RecastGroupCapacity = RecastAdvanceDetector.GroupCapacity;

    // 复唱组读数的基线：**每帧**都拿本帧读数换一次，序号推进的那一帧顺手问一句"是哪个组刚被重新触发"。
    // 为什么"每帧都要换"是必需的一条、而不是顺手写的——见 `RecastGroupBaseline` 的说明：
    // 只在推进时换会让"同一动作连发"这条证据退化。
    private readonly RecastGroupBaseline _groupBaseline = new();
    // 本帧的整表读数落点：先攒进它，用完再由 `RecastGroupBaseline` 换成基线。
    private readonly RecastGroupSnapshot[] _groupSnapshotScratch = new RecastGroupSnapshot[RecastGroupCapacity];
    private bool _sequenceInitialized;
    private ushort _lastSequence;

    // 玩家动作序号：游戏自己为玩家动作维护的单调计数器，序号推进 = 确实用掉了一个动作。
    // 序号只说"用了一个"，不说是哪个，所以要拿复唱组反查一次真实 id。
    //
    // 序号也会为**不是我们提交的动作**推进（游戏自己的动作、热栏上的手动施放）。
    // 那一类本来就没有可归属的组，所以它继续走"少报"这条路（不产事件），见 `CopyEvents` 里的留痕。
    public unsafe ActionSequenceRead ReadActionSequence()
    {
        var am = ActionManager.Instance();
        if (am == null)
            return ActionSequenceRead.Unavailable;

        // 整表读数**每帧**都要抓：它是基线的来源，而基线必须是"上一帧的观测"（见 `RecastGroupBaseline`）。
        CaptureGroupSnapshots(am, _groupSnapshotScratch);
        var sequence = am->LastUsedActionSequence;
        // 首次观测只播种，不报推进：否则插件刚加载时会把历史状态当成"刚刚用了一个动作"。
        if (!_sequenceInitialized)
        {
            _sequenceInitialized = true;
            _lastSequence = sequence;
            _groupBaseline.Observe(_groupSnapshotScratch, sequenceAdvanced: false, GcdRecastGroup);
            return new(true, false, sequence, 0);
        }

        var advanced = sequence != _lastSequence;
        _lastSequence = sequence;
        var group = _groupBaseline.Observe(_groupSnapshotScratch, advanced, GcdRecastGroup);
        return new(true, advanced, sequence, group == RecastAdvanceDetector.NotFound ? 0u : _groupSnapshotScratch[group].ActionId);
    }

    public unsafe ActionQueueRead? ReadActionQueue()
    {
        var manager = ReadableInstance();
        if (manager == null)
            return null;
        return manager->ActionQueued && manager->QueuedActionType == ActionType.Action
            ? new(manager->QueuedActionId, manager->QueuedTargetId.Id, manager->LastUsedActionSequence)
            : new(0, 0, manager->LastUsedActionSequence);
    }

    public unsafe void PulseHotbarAction(uint actionId)
    {
        var manager = ReadableInstance();
        if (manager == null || actionId == 0)
            return;

        try
        {
            PulseStandardHotbars(manager, actionId);
        }
        catch (InvalidOperationException)
        {
            // 客户端未初始化热栏或当前 SDK 未解析到入口时，跳过动画。
        }
    }

    private static unsafe void PulseStandardHotbars(ActionManager* manager, uint actionId)
    {
        var units = RaptureAtkUnitManager.Instance();
        var hotbars = RaptureHotbarModule.Instance();
        if (units == null || hotbars == null)
            return;

        var adjusted = manager->GetAdjustedActionId(actionId);
        foreach (var name in StandardHotbarAddons)
        {
            var unit = units->GetAddonByName(name);
            if (unit == null || !unit->IsVisible || !unit->IsReady)
                continue;

            var bar = (AddonActionBarBase*)unit;
            if (bar->RaptureHotbarId >= StandardHotbarAddons.Length || bar->DisplayPetBar || bar->DragDropInProgress)
                continue;

            var count = Math.Min(Math.Min((int)bar->SlotCount, 12), bar->ActionBarSlotVector.Count);
            for (var index = 0; index < count; index++)
            {
                var slot = hotbars->GetSlotById(bar->RaptureHotbarId, (uint)index);
                if (slot == null || slot->CommandType != RaptureHotbarModule.HotbarSlotType.Action || slot->CommandId == 0)
                    continue;
                if ((slot->ApparentSlotType == RaptureHotbarModule.HotbarSlotType.Action && slot->ApparentActionId == adjusted)
                    || manager->GetAdjustedActionId(slot->CommandId) == adjusted)
                    bar->PulseActionBarSlot(index);
            }
        }
    }

    private unsafe void CaptureGroupSnapshots(ActionManager* am, RecastGroupSnapshot[] destination)
    {
        for (var group = 0; group < RecastGroupCapacity; group++)
        {
            var detail = Detail(am, group);
            destination[group] = detail != null ? new(detail->ActionId, detail->Elapsed) : default;
        }
    }

    public unsafe ActionUseResult TryUseAction(uint actionId, ActionKind actionKind, ResolvedActionTarget target)
    {
        var am = ActionManager.Instance();
        if (am == null)
            return ActionUseResult.Fail(ActionUseFailureKind.ActionManagerUnavailable, "ActionManager unavailable");

        var actionType = actionKind is ActionKind.Item or ActionKind.Potion ? ActionType.Item : ActionType.Action;
        var adjusted = actionType == ActionType.Action ? am->GetAdjustedActionId(actionId) : actionId;

        // 地面指向动作：坐标直接交给游戏的 UseActionLocation，它会自行夹取射程并校验视线。
        if (target.Kind == ResolvedActionTargetKind.Location)
            return UseAtLocation(am, actionType, adjusted, target.Location);

        var targetResult = ResolveEntity(target.ObjectId);
        if (targetResult.GameObject == null)
            return ActionUseResult.Fail(ActionUseFailureKind.TargetResolutionFailed, targetResult.FailureReason ?? "target resolution failed");

        // 道具路径要带 extraParam 0xFFFF：游戏就是这么标记"用在自己身上"的，
        // 少这个参数会让部分消耗品用不出去。
        var extraParam = actionType == ActionType.Item ? (uint)0xFFFF : 0u;
        return am->UseAction(actionType, adjusted, targetResult.GameObject.EntityId, extraParam)
            ? ActionUseResult.Success
            : ActionUseResult.Fail(ActionUseFailureKind.UseActionFailed, $"UseAction returned false for {actionKind} {adjusted} target {target.ObjectId}");
    }

    private static unsafe ActionUseResult UseAtLocation(ActionManager* am, ActionType actionType, uint actionId, System.Numerics.Vector3 location)
    {
        // targetId 用 0xE0000000（游戏自己的"无指定目标"哨兵），地面动作不看目标只看坐标。
        // location 是形参，本身就是栈上的副本，取地址安全。
        return am->UseActionLocation(actionType, actionId, 0xE0000000u, &location)
            ? ActionUseResult.Success
            : ActionUseResult.Fail(ActionUseFailureKind.UseActionFailed, $"UseActionLocation returned false for {actionId} at {location}");
    }

    private TargetResolutionResult ResolveEntity(ulong entityId)
    {
        if (entityId == 0)
            return new(null, "entity id must be greater than zero");

        foreach (var gameObject in _objectTable)
        {
            if (gameObject?.EntityId == entityId)
                return new(gameObject, null);
        }

        return new(null, $"entity {entityId} not found");
    }

    // 目标解析结果载体：成功附带 GameObject，失败附带原因（`ResolveEntity` 的两条失败路径都填它）。
    private sealed record TargetResolutionResult(
        // 解析到的目标对象；失败为 null。
        IGameObject? GameObject,
        // 失败原因；成功为 null，`TryUseAction` 直接把它塞进 `ActionUseResult`。
        string? FailureReason);
}
