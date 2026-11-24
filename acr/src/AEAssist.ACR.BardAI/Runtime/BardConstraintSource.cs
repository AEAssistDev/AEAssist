using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Policy;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 把 <see cref="BardControl"/> 的玩家控制翻译成规划器约束：**这是约束的生产路径，不是第二份控制状态**
/// （没有它，玩家按热键不会改 <see cref="PlanConstraintSet.ConstraintVersion"/>，缓存也就不失效）。
/// 归属按 <see cref="BardConstraintRoleMap"/> 的族表判：定时抑制、设置开关、禁用名单都是
/// <see cref="PlanConstraintOwnership.PlayerHeld"/>，其中后两条的结束时刻未知。
/// 保底填充不是约束——"禁掉爆发射击会让 GCD lane 空"这条下界在 <see cref="BardControl.IsBlockedBy"/> 里，
/// 为它造约束会把"玩家禁了一切"与"什么都没禁"变成同一个空域。
/// </summary>
public sealed class BardConstraintSource : IPlanConstraintSource
{
    // 爆发是职业概念，横跨 GCD 与 oGCD，所以禁令逐条 ActionBan，不用 CategoryBan：
    // 拿 PlanActionKind.Gcd 表达"禁爆发"会把整个 GCD lane 关掉。
    private const string BurstSource = BardConstraintRoleMap.BurstSuppressionSource;
    private const string DotSource = BardConstraintRoleMap.DotSuppressionSource;
    private const string BanSource = BardConstraintRoleMap.BannedActionSource;

    /// <summary>
    /// 复活后 10 秒不许重上"已经在身上的 DoT"。独立来源串不与 <see cref="DotSource"/> 混用：
    /// 两者重叠时同一动作会有两条内容不同的约束，合并就丢了"谁的窗口"，而 `Owns` 按精确来源判归属。
    /// </summary>
    private const string RecoveryDotSource = BardConstraintRoleMap.ResurrectionDotSource;

    private readonly BardControl _control;

    /// <summary>恢复控制器的只读视图：只用来读那条 DoT 重上门的窗口。</summary>
    private readonly BardRecoveryController? _recovery;

    /// <summary>排班：只用来问"歌轴覆盖中吗"（裁剪那一条族的裁定在排班自己身上）。</summary>
    private readonly BardScheduler? _scheduler;

    // 本帧的裁剪 ledger：由 `ObservePrune` 填，候选门读，`Contribute` 把它镜像成软约束。
    private readonly BardConstraintLedger _ledger = new();

    // 每帧重建的合并缓冲：复用是硬要求，每帧 new 一份 256 格数组会直接进分配门。
    private readonly PlanConstraint[] _merged = new PlanConstraint[PlanCapacity.Constraints];

    /// <summary>构造：直接读 <paramref name="control"/> 的当前状态；恢复/排班为 null 时对应那一路不贡献。</summary>
    public BardConstraintSource(
        BardControl control,
        BardRecoveryController? recovery = null,
        BardScheduler? scheduler = null)
    {
        _control = control ?? throw new ArgumentNullException(nameof(control));
        _recovery = recovery;
        _scheduler = scheduler;
    }

    /// <summary>本帧的裁剪 ledger（候选门与审计读它；由 <see cref="ObservePrune"/> 填充）。</summary>
    public BardConstraintLedger Ledger => _ledger;

    /// <summary>
    /// 每帧登记一次"哪些合法动作这一帧被启发式裁剪剔除"，并填进 ledger。
    /// 裁定的**裁定**要当帧规划状态（"此刻在唱轴上的歌吗"），而 <see cref="Contribute"/> 只拿得到时刻，
    /// 所以先观察再重建，保证软约束与 ledger 读同一帧的同一个答案。
    /// 它不需要约束集也能工作：ledger 才是门上的依据，软约束只是镜像；没有集合的宿主不会静默失去裁剪。
    /// </summary>
    /// <param name="song">当帧正在唱的歌（来自观测层，投影之前就能拿到）。</param>
    /// <param name="ragingRemainingMs">猛者剩余毫秒（观测层的自 buff 事实）。</param>
    /// <param name="ragingCooldownMs">猛者冷却剩余毫秒（观测层的动作事实）。</param>
    /// <param name="safetyForced">安全层这一拍判出的强制续期动作；裁剪不许盖过它（null = 不强制）。</param>
    public void ObservePrune(
        BardSong song,
        long ragingRemainingMs,
        long ragingCooldownMs,
        BardAction? safetyForced = null)
    {
        BardPruneRules.Collect(
            _recovery,
            _scheduler,
            song,
            ragingRemainingMs,
            ragingCooldownMs,
            _ledger,
            safetyForced,
            out var exempted);
        LastPruneExemptions = exempted;
    }

    /// <summary>
    /// 上一次 <see cref="ObservePrune"/> 因安全层强制而放行的裁剪条数：恒 0 说明两道门从未撞上，
    /// 每次命中都必须是"安全层要的那一发本来会被扣留"。
    /// </summary>
    public int LastPruneExemptions { get; private set; }

    /// <inheritdoc />
    public string SourceName => BardConstraintRoleMap.ControlSource;

    /// <summary>
    /// 这条约束是不是本生产者写的（含本类每个种类各自的来源串）。
    /// 「每帧重建」必须分清自己上一帧写的（可以丢）与别人写的（丢一次就是硬禁令凭空消失），
    /// 判据委给族表：手抄清单漏了终章门那一族，一条 open-ended 软禁令会留到 episode 结束；
    /// 也不按 `ai.bard:` 前缀扫——前缀属于整个包，会把时间轴窗口与义务一起误删。
    /// </summary>
    public bool Owns(string? source) => BardConstraintRoleMap.IsOwnedSource(source);

    /// <summary>
    /// 每帧重建约束集的唯一正确顺序：贡献先落暂存集 → 保留别人的 → 一次原子替换。
    /// 不能「先 ReplaceAll([]) 再 Contribute」：清空那一瞬集合真的空了，内容比较看到
    /// "非空 → 空 → 非空"三次变化，<see cref="PlanConstraintSet.ConstraintVersion"/> 即使内容一样也每帧跳，
    /// 按版本复用方案的消费者退化成每帧重规划。
    /// </summary>
    /// <param name="nowMs">本帧时刻（与 <c>BardControl.Advance</c> 同一个时钟）。</param>
    /// <param name="destination">真集合：整帧只被写一次。</param>
    /// <param name="scratch">暂存集：调用方持有、每帧复用；清它不影响 <paramref name="destination"/> 的版本。</param>
    /// <param name="full">装不下被拒的条数（含外部来源占满容量的情形）。</param>
    /// <returns>写进 <paramref name="destination"/> 的总条数。</returns>
    public int ContributeMerged(long nowMs, PlanConstraintSet destination, PlanConstraintSet scratch, out int full)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(scratch);

        // ① 本帧的贡献先落暂存集。
        scratch.ReplaceAll([]);
        Contribute(nowMs, scratch, out var scratchFull);

        // ② 保留不是本生产者写的那些。
        Array.Clear(_merged);
        var merged = _merged;
        var mergedCount = 0;
        full = scratchFull;
        foreach (var existing in destination.Constraints)
        {
            if (Owns(existing.Source))
                continue;
            if (mergedCount >= merged.Length)
            {
                // 外部来源自己就把容量占满了：这是别人的账装不下，必须报，不能静默。
                full++;
                continue;
            }

            merged[mergedCount++] = existing;
        }

        // ③ 再追加本帧的贡献。
        foreach (var contributed in scratch.Constraints)
        {
            if (mergedCount >= merged.Length)
            {
                full++;
                continue;
            }

            merged[mergedCount++] = contributed;
        }

        // ④ 一次原子替换：内容与上一帧相同时 `PlanConstraintSet` 不递增版本。
        destination.ReplaceAll(merged.AsSpan(0, mergedCount));
        return mergedCount;
    }

    // 本帧观察到的那条 DoT 重上门：哪些动作真的"已经在目标身上"。三个布尔是每帧事实，
    // 不能由 `Contribute` 自己推——它只拿得到 `nowMs`，而这条门是**按目标**的。
    private bool _dotGuardActive;
    private long _dotGuardUntilMs = PlannerClock.UnknownMs;
    private bool _dotGuardCaustic;
    private bool _dotGuardStorm;

    /// <summary>每帧登记一次"这条 DoT 重上门此刻关着哪些动作"，由 lane 在重建约束集之前填。</summary>
    /// <param name="target">当帧的当前目标（读它的两条 DoT 在不在、还剩多久）。</param>
    /// <param name="nowMs">本帧时刻，与 <c>Advance</c> 同一时钟。</param>
    /// <param name="guardUntilMs">门的右端点；<c>UnknownMs</c> 表示没在恢复。</param>
    /// <param name="refreshBelowMs">
    /// 剩余多少毫秒以下才允许重上：剩下超过这个数的不重上（续上去只会吞掉还没打完的那部分）；
    /// 传 <c>0</c> 退化成"断了才补"。
    /// </param>
    public void ObserveDotGuard(in BardTarget target, long nowMs, long guardUntilMs, long refreshBelowMs)
    {
        _dotGuardActive = PlannerClock.IsKnown(guardUntilMs) && nowMs < guardUntilMs;
        _dotGuardUntilMs = guardUntilMs;
        var valid = _dotGuardActive && target.IsValid;
        var refreshAtMs = Math.Max(0, refreshBelowMs);
        _dotGuardCaustic = valid && target.HasCaustic && target.CausticRemainingMs > refreshAtMs;
        _dotGuardStorm = valid && target.HasStorm && target.StormRemainingMs > refreshAtMs;
    }

    /// <inheritdoc />
    public int Contribute(long nowMs, PlanConstraintSet destination, out int full)
    {
        ArgumentNullException.ThrowIfNull(destination);
        full = 0;
        var written = 0;

        // ⓪ 复活后的 DoT 重上门：进入合法性，不在 lane 上拦。只禁"还剩得住的那些"，
        // 缺的那条照样能补；窗口两端都已知（复活时刻 / + `RecoveryDotGuardMs`），所以走 `AddWindowed`。
        if (_dotGuardActive)
        {
            var guarded = new List<(BardAction Action, PlanActionKind Kind)>(3);
            if (_dotGuardCaustic)
                guarded.Add((BardAction.CausticBite, PlanActionKind.Gcd));
            if (_dotGuardStorm)
                guarded.Add((BardAction.Stormbite, PlanActionKind.Gcd));
            if (_dotGuardCaustic && _dotGuardStorm)
                guarded.Add((BardAction.IronJaws, PlanActionKind.Gcd));
            written += AddWindowed(destination, nowMs, _dotGuardUntilMs, [.. guarded], RecoveryDotSource, nowMs, ref full);
        }

        // ① 定时抑制：绝对窗口 [按下, 解禁)，两端都已知，规划器能把它排进未来。
        written += AddIfActive(
            destination, nowMs, _control.BurstSuppressStartMs, _control.BurstSuppressUntilMs,
            () => BurstActions(), BurstSource, ref full);
        written += AddIfActive(
            destination, nowMs, _control.DotSuppressStartMs, _control.DotSuppressUntilMs,
            () => DotActions(), DotSource, ref full);

        // ② 设置开关：结束时刻未知，必须 CreateOpenEnded——编一个"到视界为止"的结束时刻
        // 会把一条仍然生效的禁令悄悄放掉，那是契约点名禁止的。
        if (_control.BurstBlocked && !IsTimedActive(_control.BurstSuppressUntilMs, nowMs))
            written += AddOpenEnded(destination, nowMs, BurstActions(), BurstSource, ref full);
        if (_control.DotBlocked && !IsTimedActive(_control.DotSuppressUntilMs, nowMs))
            written += AddOpenEnded(destination, nowMs, DotActions(), DotSource, ref full);

        // ③ 禁用名单：逐条 ActionBan，结束未知。
        var banned = _control.BannedActions;
        // 走静态定义表而不是 Enum.GetValues：后者每次调用都新开一个数组（实测 144 B/帧）。
        foreach (var def in BardActions.Defs)
        {
            var action = def.Id;
            if (action == BardAction.BurstShot)
                continue; // 保底填充：名单对它无效（与 `BardControl.IsBlockedBy` 同一条下界）。
            if ((banned & (1UL << (int)action)) == 0)
                continue;
            written += AddOpenEnded(destination, nowMs, [(action, ActionKindOgcdOrGcd(action))], BanSource, ref full);
        }

        // ④ 启发式裁剪：**软** ActionBan。与 ①②③ 只差硬度，但决定性：那三条进 `IsProhibited`（永远非法），
        // 而恢复期按住的三件开关、排班覆盖中的换歌机制上完全打得出去，只是"这一帧不该轮到它"。
        // 它们必须留在合法集里，`BardConstraintProfile.HeuristicPrune` 关掉时才得到纯合法集。
        written += AddPrune(destination, nowMs, ref full);

        return written;
    }

    // 把本帧的裁剪 ledger 镜像成软 ActionBan：判定依据是 ledger（门按它剔候选），
    // 软约束只是同一批事实在集合里的存档，给归因与排序用。
    // 起点写 0 而不是 `nowMs`：内容逐帧不变，`ReplaceAll` 才不会每帧顶 `ConstraintVersion`。
    private int AddPrune(PlanConstraintSet destination, long nowMs, ref int full)
    {
        var written = 0;
        for (var index = 0; index < _ledger.Count; index++)
        {
            if (!_ledger.TryGet(index, out var actionId, out var tag))
                continue;

            var source = BardConstraintRoleMap.SourceOf(tag);
            if (source is null)
                continue;

            var constraint = PlanConstraint.CreateOpenEnded(
                PlanConstraintKind.ActionBan,
                PlanHardness.Soft,
                PlanConstraintOwnership.Automatic,
                actionId,
                startMs: 0,
                source);
            switch (destination.TryAdd(constraint, nowMs))
            {
                case PlanConstraintAddResult.Added:
                case PlanConstraintAddResult.EvictedExpired:
                    written++;
                    break;
                default:
                    full++;
                    break;
            }
        }

        return written;
    }

    // 定时窗口是否还在生效（用于"设置开关"与"定时抑制"不重复记同一条）。
    private static bool IsTimedActive(long untilMs, long nowMs) =>
        PlannerClock.IsKnown(untilMs) && untilMs > nowMs;

    // 把一组动作写成带绝对窗口的 ActionBan。
    private int AddIfActive(
        PlanConstraintSet destination,
        long nowMs,
        long startMs,
        long untilMs,
        Func<(BardAction Action, PlanActionKind Kind)[]> actions,
        string source,
        ref int full)
    {
        if (!IsTimedActive(untilMs, nowMs))
            return 0;

        // 起点必须已知：抑制起点由按下那一刻写入。拿 nowMs 顶替会把窗口起点变成"看起来合理"的猜测。
        if (!PlannerClock.IsKnown(startMs))
            return 0;

        return AddWindowed(destination, startMs, untilMs, actions(), source, nowMs, ref full);
    }

    // 写一组带已知窗口的 ActionBan。
    private static int AddWindowed(
        PlanConstraintSet destination,
        long startMs,
        long endMs,
        (BardAction Action, PlanActionKind Kind)[] actions,
        string source,
        long nowMs,
        ref int full)
    {
        // 窗口已经在过去：不写（历史由 `RemoveExpired` 清）。
        if (endMs <= nowMs)
            return 0;

        var written = 0;
        foreach (var (action, kind) in actions)
        {
            var constraint = PlanConstraint.Create(
                PlanConstraintKind.ActionBan,
                PlanHardness.Hard,
                PlanConstraintOwnership.PlayerHeld,
                (int)ActionIdOf(action),
                startMs,
                endMs,
                source);
            switch (destination.TryAdd(constraint, nowMs))
            {
                case PlanConstraintAddResult.Added:
                case PlanConstraintAddResult.EvictedExpired:
                    written++;
                    break;
                default:
                    full++;
                    break;
            }
        }

        return written;
    }

    // 写一组"结束时刻未知"的 ActionBan（设置开关与禁用名单）。
    private static int AddOpenEnded(
        PlanConstraintSet destination,
        long nowMs,
        (BardAction Action, PlanActionKind Kind)[] actions,
        string source,
        ref int full)
    {
        var written = 0;
        foreach (var (action, _) in actions)
        {
            var constraint = PlanConstraint.CreateOpenEnded(
                PlanConstraintKind.ActionBan,
                PlanHardness.Hard,
                PlanConstraintOwnership.PlayerHeld,
                (int)ActionIdOf(action),
                nowMs,
                source);
            switch (destination.TryAdd(constraint, nowMs))
            {
                case PlanConstraintAddResult.Added:
                case PlanConstraintAddResult.EvictedExpired:
                    written++;
                    break;
                default:
                    full++;
                    break;
            }
        }

        return written;
    }

    // 爆发类动作：与 `BardControl.IsBlockedBy` 用**同一组标签**，两处各写一份名单早晚会分叉。
    private static (BardAction Action, PlanActionKind Kind)[] BurstActions() =>
        Tagged(a => (a.Tags & (BardActionTag.BurstBuff | BardActionTag.BurstCooldown)) != 0);

    // DoT 类动作：同一条标签判据。
    private static (BardAction Action, PlanActionKind Kind)[] DotActions() =>
        Tagged(a => (a.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0);

    private static (BardAction Action, PlanActionKind Kind)[] Tagged(Func<BardActionDef, bool> predicate)
    {
        var result = new List<(BardAction, PlanActionKind)>();
        foreach (var action in Enum.GetValues<BardAction>())
        {
            ref readonly var def = ref BardActions.Of(action);
            if (!predicate(def))
                continue;
            result.Add((action, KindOf(def)));
        }

        return [.. result];
    }

    // 计划侧的动作种类只影响诊断可读性：`ActionBan` 只看动作 id。
    private static PlanActionKind KindOf(in BardActionDef def) =>
        (def.Tags & BardActionTag.Gcd) != 0 ? PlanActionKind.Gcd : PlanActionKind.Ogcd;

    private static PlanActionKind ActionKindOgcdOrGcd(BardAction action) => KindOf(BardActions.Of(action));

    /// <summary>
    /// 诗人动作的机制侧 id（事实表里的那个数），转换的唯一出处。
    /// <see cref="PlanConstraint.Subject"/> 装的是游戏动作 id，而 <see cref="BardAction"/> 是包内枚举序号；
    /// 把序号当 id 写进去，禁令会指向不存在的动作——"玩家禁了猛者"一条都不生效，而任何断言都不会红。
    /// </summary>
    private static uint ActionIdOf(BardAction action) => BardActions.Of(action).CanonicalId;
}
