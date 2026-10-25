using System.Numerics;
using AEAssist4.Framework.Di;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace AEAssist4.Framework.MemApi;

// 战斗状态 MemApi 适配器。
[Service(typeof(IMemApiCombat))]
internal sealed class MemApiCombat : IMemApiCombat
{
    private readonly IObjectTable _objectTable;
    private readonly IDataManager _dataManager;
    private readonly ICommandManager _commandManager;

    public MemApiCombat(IObjectTable objectTable, IDataManager dataManager, ICommandManager commandManager)
    {
        _objectTable = objectTable;
        _dataManager = dataManager;
        _commandManager = commandManager;
    }

    // ── GCD ──────────────────────────────────────────────────────────

    // 读的是复唱组 0，**不是 GCD 那个组（57/58）**：这里只补判空，不改既有语义。
    // 这个成员今天零消费方（见 `MemApiInterface/AGENTS.md` 的存量清单），组号对不对没人验证过；
    // 判空与读数正确性是两件事，顺手改组号会让"这次改动只补了判空"这句话不成立。
    //
    // 返回的 `0f` **没有**跟着 `MemApiAction.GcdUnreadableRemainingMs` 取 600：这个值不进
    // `CalculateWindow` 的任何一条 lane 判定（两条 lane 看的是 `MemApiAction` 那两个读数），
    // 0 没人会被它骗到。看到这两个 0 长得不一样别当成漏改。
    public unsafe float LastGcdRemainingMs()
    {
        // 这个 `am == null` 与下面的 `detail == null` 今天都**不可达**（见 AGENTS.md 同名一节）。
        var am = ActionManager.Instance();
        if (am == null) return 0f;
        var detail = am->GetRecastGroupDetail(0);
        if (detail == null) return 0f;
        return (detail->Total - detail->Elapsed) * 1000f;
    }

    // ── 身位 ───────────────────────────────────────────────────

    public bool IsBehind(IBattleChara? target)
    {
        if (target == null) return false;
        var local = _objectTable.LocalPlayer;
        if (local == null) return false;

        var toTarget = target.Position - local.Position;
        if (toTarget.LengthSquared() < 0.000001f) return false;

        var forward = new Vector3(MathF.Sin(target.Rotation), 0f, MathF.Cos(target.Rotation));
        var angle = MathF.Acos(Vector3.Dot(Vector3.Normalize(toTarget), forward)) * 57.29578f;
        return angle < 45f;
    }

    public bool IsFront(IBattleChara? target)
    {
        if (target == null) return false;
        var local = _objectTable.LocalPlayer;
        if (local == null) return false;

        var toTarget = target.Position - local.Position;
        if (toTarget.LengthSquared() < 0.000001f) return false;

        var forward = new Vector3(MathF.Sin(target.Rotation), 0f, MathF.Cos(target.Rotation));
        var angle = MathF.Acos(Vector3.Dot(Vector3.Normalize(toTarget), forward)) * 57.29578f;
        return angle > 135f;
    }

    public bool IsFlanking(IBattleChara? target) =>
        !IsBehind(target) && !IsFront(target);

    // ── 移动 ─────────────────────────────────────────────────────

    // 读不到时报 `null`（未知），**不报 false**：`false` 在别处意味着"可以放技能"，拿它顶替"没读到"
    // 是个乐观值（`MemApiInterface/AGENTS.md` 约定 6/7）。`PlayerSnapshot.IsMoving` 是 `bool?`，
    // 所以未知能一路传到作者侧，不需要在某一层被迫塌成 false。
    //
    // 这个 `null` 分支今天**不可达**：`AgentMap.Instance()` 取不到时直接抛 `InvalidOperationException`，
    // 不会返回 `null`。能让它可达的改法见 `MemApi/AGENTS.md` 的"哪些守卫今天是死代码"一节。
    // **别因为"测不到"就把这个三元式改回 `&&`**——那是把"未知"重新压成乐观值。
    public unsafe bool? IsMoving()
    {
        var map = AgentMap.Instance();
        return map != null ? map->IsPlayerMoving : null;
    }

    // 写操作，`Address == 0` 时直接不写。解引用它的实测形态是可捕获的托管 NRE（不是 AV），
    // 但**写**仍然必须先判：真机上"地址陈旧但非 0"时这一句会把数据写进已被回收的内存。
    // **这一支是活的**（世界实体的 `Address` 恒为 0，条件真的成立），不是"取不到 `Instance()`"那一族。
    // 同 `IsTargetable` 上方那段说明。
    public unsafe void SetRotation(float rotation)
    {
        var local = _objectTable.LocalPlayer;
        if (float.IsNaN(rotation) || local == null || local.Address == 0) return;

        var r = rotation % (2 * MathF.PI);
        if (r < 0) r += 2 * MathF.PI;

        var player = (Character*)(void*)local.Address;
        player->SetRotation(r);
    }

    public void FaceTarget(IBattleChara? target)
    {
        var local = _objectTable.LocalPlayer;
        if (target == null || local == null || local.Address == 0) return;
        var dir = target.Position - local.Position;
        var rad = MathF.Atan2(dir.X, dir.Z);
        SetRotation(rad);
    }

    public void FaceAwayFromTarget(IBattleChara? target)
    {
        var local = _objectTable.LocalPlayer;
        if (target == null || local == null || local.Address == 0) return;
        var dir = local.Position - target.Position;
        var rad = MathF.Atan2(dir.X, dir.Z);
        SetRotation(rad);
    }

    public void SetAutoMove(bool enable) =>
        _commandManager.ProcessCommand(enable ? "/automove on" : "/automove off");

    // ── HP ───────────────────────────────────────────────────────────

    public float CurrentHpPercent(IBattleChara? chara)
    {
        if (chara is not { MaxHp: > 0 }) return 0f;
        return (float)chara.CurrentHp / chara.MaxHp;
    }

    // ── 目标 / 职能 / 分类 ───────────────────────────────

    // `Address == 0` 是"这个对象没有可用地址"（登录 / 切图 / 换区窗口期，以及模拟世界的每一帧）。
    // 解引用它的实测形态是**可捕获的托管 `NullReferenceException`**——不是 AV，所以 `App.RunUpdates`
    // 的 per-service 隔离兜得住；真正兜不住的是**陈旧/过期指针**（换区时内存被回收，`Address` 不是 0），
    // 那一种判空拦不住，会读到垃圾内存或撞内存。可选中性读不到时报 false——不声称"能选中"。
    //
    // **这一支是活的、且是承重的**：世界实体的 `Address` 恒为 0，所以条件真的成立、真的走 `return false`；
    // 正是它挡住了下面那次对 0 地址的解引用。对抗性证据：拿掉它之后
    // `SimulatedObjectLayerTests.RealCombatAdaptersNeverDereferenceAZeroAddress` 当场以 NRE 变红。
    // **别把它和"取不到 `Instance()`"那一族混为一谈**（那一族才是死代码），见 `MemApi/AGENTS.md`
    // 的"哪些守卫今天是死代码"一节里的两族对照。
    public unsafe bool IsTargetable(ICharacter? chara)
    {
        if (chara == null || chara.Address == 0) return false;
        var go = (GameObject*)(void*)chara.Address;
        return go->GetIsTargetable();
    }

    public byte Role(ICharacter? chara) =>
        chara?.ClassJob.Value.Role ?? 0;

    // Boss 与训练假人两条判定**只有这一处实现**（S15 收的：从前 `MemApiParty` 有一份一模一样的、
    // 帧快照源与 `IBattleCharaExtensions` 各自又硬编码了一遍 541）。要问"这怪是不是 Boss / 是不是训练假人"
    // 就走这两个方法，别在调用点重写判据——那种复制不会报错，只会在某天三条判据里的两条被改掉时
    // 给出两个答案。
    //
    // 训练假人的 NameId 是游戏事实（`541`）。它同时是"算 Boss"的第一条判据，所以这个数只写在这里。
    private const uint TrainingDummyNameId = 541;

    public bool IsBoss(IBattleChara? chara)
    {
        if (chara == null) return false;

        if (chara.NameId == TrainingDummyNameId) return true;

        if (IsBossRank(chara.BaseId)) return true;

        var local = _objectTable.LocalPlayer;
        if (local != null && chara.MaxHp >= local.MaxHp * 20) return true;

        return false;
    }

    public bool IsDummy(IBattleChara? chara) => chara is not null && chara.NameId == TrainingDummyNameId;

    // 游戏表那一半判定只跟 BaseId 有关，按 BaseId 记一份：帧快照要对每个实体问一次，
    // 每个实体一次 sheet 查询、每帧几百次，不记就等于每帧几百次表查询。
    // 血量量级那一半跟玩家有关，不进缓存。
    private readonly Dictionary<uint, bool> _bossRankByBaseId = new();

    private bool IsBossRank(uint baseId)
    {
        if (_bossRankByBaseId.TryGetValue(baseId, out var cached)) return cached;
        var row = _dataManager.GetExcelSheet<BNpcBase>()?.GetRow(baseId);
        var isBossRank = row?.Rank is 2 or 6;
        _bossRankByBaseId[baseId] = isBossRank;
        return isBossRank;
    }
}
