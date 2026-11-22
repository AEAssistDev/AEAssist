using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist.ACR.BardAI.Policy;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;


namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 把 <see cref="BardControl"/> 的玩家控制翻译成规划器约束。**这是约束的生产路径，不是第二份控制状态。**
///
/// <para>
/// 约束的形状已经定死；若 <c>new PlanConstraintSet()</c> 只出现在 <c>test/</c> 里，
/// "玩家按了热键"到"规划器看得见"之间就没有一条链，<see cref="PlanConstraintSet.ConstraintVersion"/>
/// 永远不会因为玩家控制而变，缓存因此不会失效。本类型就是那条链。
/// </para>
/// <para>
/// <b>三类输入，三种归属</b>（归属决定"谁能让步"，见 <see cref="PlanOwnershipGate"/>）：
/// </para>
/// <list type="bullet">
/// <item><description>定时抑制（"停爆发 60 秒"）：<see cref="PlanConstraintOwnership.PlayerHeld"/>。
/// 它是玩家按住的意图，规划器不得主动放弃，但紧急策略下可覆盖。</description></item>
/// <item><description>设置开关（"永久关掉爆发/DoT"）：<see cref="PlanConstraintOwnership.PlayerHeld"/>
/// + **结束时刻未知**（只知道现在生效，不知道什么时候解禁——玩家不按回来就一直生效）。</description></item>
/// <item><description>禁用名单里的单个动作：<see cref="PlanConstraintOwnership.PlayerHeld"/>。
/// 同样是未知结束。</description></item>
/// </list>
/// <para>
/// <b>保底填充不是约束。</b> <see cref="BardControl"/> 里"禁掉爆发射击会让 GCD lane 没有候选"
/// 这条下界在 <see cref="BardControl.IsBlockedBy"/> 里实现，本类**不**为它造约束——
/// 否则"玩家禁了所有动作"与"玩家什么都没禁"在规划器里会变成同一个空域，
/// 而前者是一个可报告的不可行，后者是正常战斗。
/// </para>
/// </summary>
public sealed class BardConstraintSource : IPlanConstraintSource
{
    // 爆发类别在 PlanActionKind 上没有对应值（爆发是职业概念，不是"GCD/oGCD"）。
    // 所以类别禁令用 ActionBan 逐条禁止，而不是 CategoryBan：
    // 拿 PlanActionKind.Gcd 去表达"禁爆发"会把整个 GCD lane 关掉。
    //
    // 这条选择是有意的：CategoryBan 的主体是 PlanActionKind，而诗人的"爆发"是
    // { 猛者强击, 战斗之声, 光明神的最终乐章, 纷乱箭, 绝峰箭 } —— 它们横跨 GCD 与 oGCD。
    private const string BurstSource = BardConstraintRoleMap.BurstSuppressionSource;
    private const string DotSource = BardConstraintRoleMap.DotSuppressionSource;
    private const string BanSource = BardConstraintRoleMap.BannedActionSource;

    /// <summary>
    /// 复活后 10 秒不许重上"已经在身上的 DoT"。
    ///
    /// <para>
    /// 单独一个来源串，不和 <see cref="DotSource"/>（玩家/开关的 DoT 禁用）混用：
    /// 两者重叠时 `PlanConstraintSet` 会看到两条内容不同的约束指向同一个动作，
    /// 合并成一条会把"谁的窗口"这件事弄丢，而 `Owns` 按精确来源判归属，混用会让
    /// 下一个生产者误删。
    /// </para>
    /// </summary>
    private const string RecoveryDotSource = BardConstraintRoleMap.ResurrectionDotSource;

    private readonly BardControl _control;

    /// <summary>恢复控制器的只读视图：只用来读那条 DoT 重上门的窗口。</summary>
    private readonly BardRecoveryController? _recovery;

    /// <summary>排班：只用来问"歌轴覆盖中吗"（裁剪那一条族的裁定在排班自己身上）。</summary>
    private readonly BardScheduler? _scheduler;

    // 本帧的裁剪 ledger：由 `ObservePrune` 填，候选门读，本类的 `Contribute` 把它镜像成软约束。
    private readonly BardConstraintLedger _ledger = new();

    // 每帧重建的合并缓冲（一次分配、逐帧复用）：`ContributeMerged` 曾经每帧 new 一份 256 格数组。
    private readonly PlanConstraint[] _merged = new PlanConstraint[PlanCapacity.Constraints];

    /// <summary>构造：直接读 <paramref name="control"/> 的当前状态。</summary>
    /// <param name="control">玩家控制层。</param>
    /// <param name="recovery">恢复控制器；为 null 时这一来源不贡献（老夹具与离线工具不必建它）。</param>
    /// <param name="scheduler">排班；为 null 时不做歌轴换歌裁剪。</param>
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
    /// 每帧登记一次"哪些合法动作这一帧被启发式裁剪剔除"，并把它填进ledger。
    ///
    /// <para>
    /// 与 <see cref="ObserveDotGuard"/> 同一个形状（先观察、再 <see cref="Contribute"/> 重建约束）：
    /// 裁剪的**裁定**需要当帧的规划状态（"此刻在唱轴上的歌吗"），而 <see cref="Contribute"/> 只拿得到时刻。
    /// 先观察后重建，保证软约束与ledger读到的是同一帧的同一个答案。
    /// </para>
    /// <para>
    /// 它**不必**有约束集也能工作：ledger是门上裁剪的唯一依据，软约束只是把它镜像进集合供归因与排序。
    /// 没有约束集的宿主（老夹具、轻量工具）因此不会静默失去裁剪。
    /// </para>
    /// </summary>
    /// <param name="song">当帧正在唱的歌（来自观测层，投影之前就能拿到）。</param>
    /// <param name="ragingRemainingMs">猛者剩余毫秒（观测层的自 buff 事实）。</param>
    /// <param name="ragingCooldownMs">猛者冷却剩余毫秒（观测层的动作事实）。</param>
    /// <param name="safetyForced">安全层这一拍判出的强制续期动作；裁剪不许盖过它（null = 不强制）。</param>
    /// <param name="pitchPerfect">
    /// PP 持层 gate 的当帧事实（诗心层数、歌剩余、GCD 剩余；默认值 = 0 层，不扣）。
    /// </param>
    public void ObservePrune(
        BardSong song,
        long ragingRemainingMs,
        long ragingCooldownMs,
        BardAction? safetyForced = null,
        PitchPerfectHoldFacts pitchPerfect = default)
    {
        BardPruneRules.Collect(
            _recovery,
            _scheduler,
            song,
            ragingRemainingMs,
            ragingCooldownMs,
            _ledger,
            safetyForced,
            out var exempted,
            pitchPerfect);
        LastPruneExemptions = exempted;
    }

    /// <summary>
    /// 上一次 <see cref="ObservePrune"/> 因安全层强制而放行的裁剪条数（诊断：扣留给安全层让了几次路）。
    /// 恒 0 说明两道门从未撞上；每次命中都必须是"安全层要的那一发本来会被扣留"。
    /// </summary>
    public int LastPruneExemptions { get; private set; }

    /// <inheritdoc />
    public string SourceName => BardConstraintRoleMap.ControlSource;

    /// <summary>
    /// 这条约束是不是**本生产者**写的（含本类每个种类各自的来源串）。
    ///
    /// <para>
    /// 存在的理由是"每帧重建"必须知道哪些是**自己上一帧写的**、哪些是别人写的：
    /// 只有前者可以丢，后者丢一次就是"某个系统塞进来的硬禁令凭空消失"。
    /// 判据委给 <see cref="BardConstraintRoleMap.IsOwnedSource"/>：族表登记过的来源都算自己人，
    /// 不在这里再手抄一份清单——手抄的那份漏了终章门的裁剪族，一条 open-ended 的软禁令
    /// 于是留到 episode 结束。也不按 <c>ai.bard:</c> 前缀扫：前缀属于整个包，
    /// 将来任何第二个 `ai.bard:` 生产者（时间轴窗口、义务）都会被误删。
    /// </para>
    /// </summary>
    public bool Owns(string? source) => BardConstraintRoleMap.IsOwnedSource(source);

    /// <summary>
    /// 每帧重建约束集的**唯一正确顺序**：贡献先落暂存集 → 保留别人的 → 一次原子替换。
    ///
    /// <para>
    /// 为什么不能「先 <c>ReplaceAll([])</c> 再 <c>Contribute</c>」：
    /// </para>
    /// <list type="bullet">
    /// <item><description>**版本抖动**：清空那一瞬间集合真的空了，<c>ReplaceAll</c> 的内容比较
    /// 看到"非空 → 空 → 非空"三次变化，<c>ConstraintVersion</c> 即使内容一模一样也每帧跳。
    /// 按版本判"能不能复用上一份方案"的消费者于是退化成每帧重规划。</description></item>
    /// <item><description>**按前缀误删**：用 <c>StartsWith("ai.bard:")</c> 认"这是本包上一帧写的"，
    /// 同一前缀下的任何第二个生产者（时间轴窗口、义务）都会被当成自己人丢掉，而且丢得无声。</description></item>
    /// </list>
    /// <para>
    /// 归属用 <see cref="Owns"/> 按**族表**判，不用前缀。
    /// </para>
    /// </summary>
    /// <param name="nowMs">本帧时刻（与 <c>BardControl.Advance</c> 同一个时钟）。</param>
    /// <param name="destination">真集合：整帧只被写一次。</param>
    /// <param name="scratch">暂存集：调用方持有、每帧复用；内容随意清，不影响 <paramref name="destination"/> 的版本。</param>
    /// <param name="full">装不下被拒的条数（含外部来源占满容量的情形）。</param>
    /// <returns>写进 <paramref name="destination"/> 的总条数。</returns>
    public int ContributeMerged(long nowMs, PlanConstraintSet destination, PlanConstraintSet scratch, out int full)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(scratch);

        // ① 本帧的贡献先落暂存集。
        scratch.ReplaceAll([]);
        Contribute(nowMs, scratch, out var scratchFull);

        // ② 保留**不是本生产者写的**那些。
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

    // 本帧观察到的那条 DoT 重上门：哪些动作真的"已经在目标身上"。
    //
    // 这三个布尔是**每帧事实**，不能由 `Contribute` 自己推：约束源只拿得到 `nowMs`，
    // 而这条门是**按目标**的（"已经在身上的那条不许重上，缺的那条仍要补"）。
    // 由 lane 在 `Refresh` 里用当帧观测填好、紧接着重建约束集，两者读同一帧状态。
    private bool _dotGuardActive;
    private long _dotGuardUntilMs = PlannerClock.UnknownMs;
    private bool _dotGuardCaustic;
    private bool _dotGuardStorm;

    /// <summary>
    /// 每帧登记一次"这条 DoT 重上门此刻关着哪些动作"。
    /// </summary>
    /// <param name="target">当帧的当前目标（读它的两条 DoT 在不在、还剩多久）。</param>
    /// <param name="nowMs">本帧时刻，与 <c>Advance</c> 同一时钟。</param>
    /// <param name="guardUntilMs">门的右端点；<c>UnknownMs</c> 表示没在恢复。</param>
    /// <param name="refreshBelowMs">
    /// 剩余多少毫秒以下才允许重上：剩下超过这个数的 DoT 不重上（续上去只会吞掉还没打完的那部分），
    /// 剩下的不足这个数就正常补。传 <c>0</c> 时退化成"断了才补"。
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

        // ⓪ 复活后的 DoT 重上门：**进入合法性**，不是在 lane 上拦。
        //
        // 只禁"目标身上还剩得住的那些"——两条都在时连伶牙俐齿一起禁；缺的那条照样可以补，
        // 所以"补焦点缺的 DoT"永远是候选域里的一员。剩余时间由 `ObserveDotGuard` 当帧读，
        // 窗口两端都已知（起点是复活时刻，终点是复活 + `RecoveryDotGuardMs`），所以走 `AddWindowed`。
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

        // ① 定时抑制：**绝对窗口** [按下, 解禁)。两端都已知，于是规划器能把它排进未来。
        written += AddIfActive(
            destination, nowMs, _control.BurstSuppressStartMs, _control.BurstSuppressUntilMs,
            () => BurstActions(), BurstSource, ref full);
        written += AddIfActive(
            destination, nowMs, _control.DotSuppressStartMs, _control.DotSuppressUntilMs,
            () => DotActions(), DotSource, ref full);

        // ② 设置开关：结束时刻**未知**（玩家不按回来就一直生效）。
        // 这一档必须用 CreateOpenEnded：编一个"到视界为止"的结束时刻会把一条仍然生效的禁令
        // 悄悄放掉，而那是契约点名禁止的。
        if (_control.BurstBlocked && !IsTimedActive(_control.BurstSuppressUntilMs, nowMs))
            written += AddOpenEnded(destination, nowMs, BurstActions(), BurstSource, ref full);
        if (_control.DotBlocked && !IsTimedActive(_control.DotSuppressUntilMs, nowMs))
            written += AddOpenEnded(destination, nowMs, DotActions(), DotSource, ref full);

        // ③ 禁用名单：逐条 ActionBan，结束未知。
        var banned = _control.BannedActions;
        foreach (var action in Enum.GetValues<BardAction>())
        {
            if (action == BardAction.BurstShot)
                continue; // 保底填充：名单对它无效（与 `BardControl.IsBlockedBy` 同一条下界）。
            if ((banned & (1UL << (int)action)) == 0)
                continue;
            written += AddOpenEnded(destination, nowMs, [(action, ActionKindOgcdOrGcd(action))], BanSource, ref full);
        }

        // ④ 启发式裁剪：**软** ActionBan。
        //
        // 与 ①②③ 只差一处，但决定性：那三条硬禁令进 `IsProhibited`，被禁的动作永远是非法；
        // 而恢复期按住的三件开关、排班覆盖中的换歌机制上完全打得出去，只是"这一帧不该轮到它"。
        // 它们必须留在合法集里——这样 `BardConstraintProfile.HeuristicPrune` 关掉时得到的是
        // 纯合法集，而不是"多出几张根本打不出去的动作"。
        written += AddPrune(destination, nowMs, ref full);

        return written;
    }

    // 把本帧的裁剪 ledger镜像成软 ActionBan。
    //
    // ledger才是裁剪的**判定依据**（门按它剔候选），软约束只是同一批事实在集合里的存档：
    // 有了它，`CountSoftProhibitions` 能在裁剪关掉时仍然把这几件排到后面，
    // 归因也能指着一条 `ai.bard: … (prune constraint)` 说"是这里裁的"。
    //
    // 起点写 0 而不是 `nowMs`：内容逐帧不变，`ReplaceAll` 才不会因为一条没变的禁令
    // 每帧把 `ConstraintVersion` 顶上去（版本抖动会让按版本复用方案的下游退化成每帧重规划）。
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

        // 起点必须已知：抑制的起点由按下那一刻写入，缺失说明状态不完整。
        // 拿 nowMs 顶替会把窗口起点变成一个"看起来合理"的猜测——那正是本仓反复出错的那种写法。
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

    // 爆发类动作：与 `BardControl.IsBlockedBy` 用的是**同一组标签**，
    // 两处各写一份名单早晚会分叉。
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

    // 计划侧的动作种类：只区分"吃不吃 GCD 槽"。爆发的 GCD 与 oGCD 都在同一组里被禁，
    // 所以这里只影响诊断可读性，不影响判定（`ActionBan` 只看动作 id）。
    private static PlanActionKind KindOf(in BardActionDef def) =>
        (def.Tags & BardActionTag.Gcd) != 0 ? PlanActionKind.Gcd : PlanActionKind.Ogcd;

    private static PlanActionKind ActionKindOgcdOrGcd(BardAction action) => KindOf(BardActions.Of(action));

    /// <summary>
    /// 诗人动作的**机制侧 id**（事实表里的那个数），转换的唯一出处。
    ///
    /// <para>
    /// 约束的 <see cref="PlanConstraint.Subject"/> 装的是机制侧动作 id，而
    /// <see cref="BardAction"/> 是包内的枚举序号——两者不是同一个数（前者是游戏动作 id，
    /// 后者是数组下标）。把序号当 id 写进约束会让禁令指向一个不存在的动作，
    /// 于是"玩家禁了猛者"在规划器里**一条都不生效**，而任何断言都不会红。
    /// </para>
    /// </summary>
    private static uint ActionIdOf(BardAction action) => BardActions.Of(action).CanonicalId;
}


