namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一帧执行回路的结论**：这一帧到底做了事，还是必须重新产出方案。
///
/// <para>
/// 只有两个出口。<b>没有"部分成功"这一档</b>：一帧要么干净地执行了一步，
/// 要么把控制权交回给调用方去重新规划。中间状态会让"这一帧到底发生了什么"
/// 变成一个需要解释的问题，而执行回路最不该有的就是这种问题。
/// </para>
/// </summary>
public enum PlanLoopOutcome : byte
{
    /// <summary>**必须重新产出方案**。理由在 <see cref="PlanLoopReport.Drill"/> 与 <see cref="PlanLoopReport.ReplanReason"/>。</summary>
    NeedsPlan = 0,

    /// <summary>执行了一个动作步。</summary>
    ExecutedAction = 1,

    /// <summary>执行了一个推进步（结算了一段被动事件）。</summary>
    ExecutedAdvance = 2,

    /// <summary>
    /// **这一帧什么都不做，方案仍然有效**：游标处的动作已经提交、还没生效。
    ///
    /// <para>
    /// 它与 <see cref="NeedsPlan"/> 必须分开。在途时重新规划会产出另一条同样以它开头的方案，
    /// 然后再次撞上在途——每帧一次，直到它生效。这个循环在读数上表现为"帧率掉了"，
    /// 而根因完全看不出来。
    /// </para>
    /// </summary>
    Waiting = 3,

    /// <summary>
    /// **观测滞后，这一帧不要做决定**：<see cref="PlanDrillResponse.Reobserve"/> 的落点。
    ///
    /// <para>
    /// 它与 <see cref="Waiting"/> 也不一样：`Waiting` 等的是**世界**（在途动作会自己生效），
    /// 本档等的是**我自己的眼睛**——观测时刻比现在旧太多，此时任何判断都建立在旧事实上，
    /// 而它们会**一致地错**。所以既不能执行（用旧事实做的决定），也不能重规划
    /// （用旧事实算出的方案），只能让调用方重读一次。
    /// </para>
    /// <para>
    /// 这不是"异常"，也不该被计成一次重算——把它折进 <see cref="NeedsPlan"/> 会让
    /// 每一帧滞后都付一次搜索的钱，而搜索拿到的还是同一份旧观测。
    /// </para>
    /// </summary>
    ObservationStale = 4
}

/// <summary>
/// **一帧执行回路的读数**：做了什么、为什么、游标走到哪。
///
/// <para>
/// <see cref="SkippedSteps"/> 单独一格而不是折进 <see cref="StepIndex"/>：
/// "跳过了 3 个已经过去的推进步"与"执行了 3 步"是两件不同的事，
/// 前者说明时间锚旧了（要重对齐），后者说明方案在推进。混在一个数字里就分不开。
/// </para>
/// </summary>
public readonly record struct PlanLoopReport(
    // 这一帧的出口。
    PlanLoopOutcome Outcome,
    // 需要重新规划时的演练类别（`None` = 不是异常，只是正常到期）。
    PlanDrillKind Drill,
    // 需要重新规划时的触发器理由。
    PlanReplanReason ReplanReason,
    // 这一帧因为落在过去而跳过的推进步数。
    int SkippedSteps,
    // 游标的新位置；`NoStep` 表示这一帧没有指向任何具体步骤。
    int StepIndex,
    // 这一帧执行的步；没执行时为 `default`。
    PlanStep Step,
    // 本帧所用方案是否来自一次"证完了"的搜索（见 `PlanCacheEntry.IsConclusive`）。
    // **只在 `Executed` 时有意义**：没执行的帧没拿任何方案下结论，一律报 `false`。
    // 等待帧、重算请求帧、观测过期帧都报 `false`——见 `IsProvisional` 上写的理由。
    bool IsConclusive = false)
{
    /// <summary>
    /// <see cref="StepIndex"/> 的"没有指向任何步骤"值。
    ///
    /// <para>
    /// 用一个具名常量而不是到处写 <c>-1</c>：`-1` 在两种情形下出现——
    /// "重算请求发生在对齐之前"（此时旧游标与结论无关）与"观测过期"（根本没读方案），
    /// 而**不是** "第 0 步之前"那个会被下一帧当成有效游标的位置。
    /// 直接写 `-1` 会让调用方以为它是个可以加一的游标。
    /// </para>
    /// </summary>
    public const int NoStep = -1;
    /// <summary>这一帧是否真的推进了什么东西。</summary>
    public readonly bool Executed =>
        Outcome is PlanLoopOutcome.ExecutedAction or PlanLoopOutcome.ExecutedAdvance;

    /// <summary>这一帧是否要求调用方重新产出方案。</summary>
    public readonly bool NeedsPlan => Outcome == PlanLoopOutcome.NeedsPlan;

    /// <summary>这一帧是否在等在途动作生效（方案仍然有效，不要重规划）。</summary>
    public readonly bool IsWaiting => Outcome == PlanLoopOutcome.Waiting;

    /// <summary>这一帧是否因为观测太旧而拒绝做决定（要求调用方重读）。</summary>
    public readonly bool NeedsReobserve => Outcome == PlanLoopOutcome.ObservationStale;

    /// <summary>
    /// 这一帧**执行了**一步，而用的方案是**暂定**的（没能证明最优）。
    ///
    /// <para>
    /// <b>它不是"不能执行"。</b> 暂定方案照样可以执行——"有一个次优方案"是可执行的，
    /// "没有方案"才是不可执行的。它说的是另一件事：执行完之后，**不许**把结果当成
    /// "这已经是最优打法"。这两件事混起来的后果是：一次预算受限的搜索被说成了穷尽结论，
    /// 而那正是本仓库反复禁止的形状。
    /// </para>
    /// <para>
    /// <b>没执行、没读方案的帧报 <c>false</c>。</b> 这里必须带 <see cref="Executed"/>：
    /// 单写 <c>!IsConclusive</c> 会让"这一帧什么也没做"被读成"这一帧执行了一个暂定方案"，
    /// 而调用方最可能拿它做的事恰恰是计数或告警——于是每次冷启动、每次重算请求
    /// 都会被记成一次"带着未证明方案执行"。这与我给 <see cref="IsConclusive"/> 写的
    /// "没执行的帧一律报 <c>false</c>"是同一口径，两处不能各说一套。
    /// </para>
    /// </summary>
    public readonly bool IsProvisional => Executed && !IsConclusive;
}

/// <summary>
/// **B4 执行回路**：把缓存里的一条方案按**绝对时刻**逐帧执行。
///
/// <para>
/// <b>它要解决的问题。</b> 计划 P5 第 1 项 ⑤ 记的是：`replan` 命令只证明了触发判定，
/// 没证明执行回路——"缓存方案是以 <c>now=0</c> 为锚的扁平步数组，而重规划产出从第 0 步开始的新方案，
/// 两者在时间上不可组合"。三个补丁（游标、`AlignTo`、把"推进到过去"当已完成）
/// 都只是把失败往后挪一步，因为真正的错法在**执行方式**上，不在锚点换算上。
/// </para>
/// <para>
/// <b>设计决策：方案是意图，不是脚本。</b> 那条"不可组合"的结论隐含了一个前提——
/// 执行方会把整条方案当成剧本，从方案自己的起点重放一遍。那种执行方式必然不可组合：
/// 它的时间轴是方案私有的一条，而现实的时间轴只有一条。
/// </para>
/// <para>
/// 实际上这套内核里的方案**本来就是绝对时刻的**：
/// </para>
/// <list type="bullet">
/// <item><description>推进步记的是 <see cref="PlanStep.AdvancedToMs"/>，一个绝对时刻；</description></item>
/// <item><description>动作步没有记时刻，它的生效时刻由 <c>Apply</c> 从 <c>state.NowMs</c> 现算
/// （瞬发 = <c>NowMs + 动画锁</c>，读条 = <c>NowMs + 读条时长</c>）。</description></item>
/// </list>
/// <para>
/// 所以"从 <c>now=T</c> 重规划出的方案"与"在 <c>now=T</c> 读一份早先建的方案"落在同一条时间轴上，
/// 只要后者被**对着活状态**执行：动作步的生效时刻由此刻的 <c>NowMs</c> 决定，不是由建方案时那个决定。
/// 这正是本类型做的事——它从不把方案从自己的起点重放一遍，它只问"游标处那一步，此刻还能不能做"。
/// </para>
/// <para>
/// <b>与 <see cref="PlanRecheck"/> 的分工</b>（混用是两个都做不好的原因）：
/// </para>
/// <list type="bullet">
/// <item><description><see cref="PlanRecheck"/> 问的是"**整条**方案是否仍然成立"，
/// 它必须从头重放到尾，因为要回答的是方案级的问题（训练标签、seal、gap 都要这个）。
/// 它需要方案自己的起点，因此不能对着活状态用。</description></item>
/// <item><description>本类型问的是"**下一步**是否仍然成立"，只检查游标处那一步。
/// 后面的步等走到那里再问——那时它们面对的是更新的状态，问得更准，
/// 而且不必为一步决策付一次整段重放的钱。</description></item>
/// </list>
/// <para>
/// <b>它不改世界。</b> 执行一步得到的是**推演**出来的下一状态；真正的提交、确认与失败
/// 由宿主经 <see cref="PlanExecutionLedger"/> 回填。回路只保证"我请求的那一步在规划语义下是成立的"，
/// 不声称世界一定照做——那件事由 ledger 的 `Confirmed`/`Rejected` 边回答，
/// 而"晚到"由 <see cref="PlanDrillKind.LateArrival"/> 那一档回答。
/// </para>
/// </summary>
public sealed class PlanExecutionLoop
{
    private readonly IPlanningKernel _kernel;
    private readonly PlanReplanCache _cache;
    private readonly PlanExecutionLedger? _ledger;
    private readonly long _staleAfterMs;

    /// <summary>构造一条执行回路。</summary>
    /// <param name="kernel">内核：合法性、应用与事件推进的唯一来源。</param>
    /// <param name="cache">方案存储。**游标只有一份**，就在缓存条目里，本类型不另存。</param>
    /// <param name="staleAfterMs">陈旧上限；`&lt;= 0` 关闭周期刷新。</param>
    /// <param name="ledger">在途记录表（`PlanExecutionLedger`）；为 `null` 时不做"同一动作不许重复提交"的检查。</param>
    public PlanExecutionLoop(
        IPlanningKernel kernel,
        PlanReplanCache cache,
        long staleAfterMs,
        PlanExecutionLedger? ledger = null)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(cache);

        _kernel = kernel;
        _cache = cache;
        _staleAfterMs = staleAfterMs;
        _ledger = ledger;
    }

    /// <summary>累计真正执行的步数（动作步 + 推进步）。</summary>
    public int StepsExecuted { get; private set; }

    /// <summary>累计要求重新产出方案的帧数。</summary>
    public int ReplanRequests { get; private set; }

    /// <summary>累计因为落在过去而被跳过的推进步数。</summary>
    public int SkippedAdvances { get; private set; }

    /// <summary>最近一次要求重新规划时的演练类别。</summary>
    public PlanDrillKind LastDrill { get; private set; }

    /// <summary>最近一次要求重新规划时的触发器理由。</summary>
    public PlanReplanReason LastReplanReason { get; private set; }

    /// <summary>累计因为观测滞后而拒绝做决定的帧数。</summary>
    public int ReobserveRequests { get; private set; }

    /// <summary>累计**执行过**暂定方案的帧数。</summary>
    public int ProvisionalExecutions { get; private set; }

    /// <summary>累计**执行过**证完方案的帧数。</summary>
    public int ConclusiveExecutions { get; private set; }

    /// <summary>装一条新方案（游标归零）。调用方产出方案后必须调用它。</summary>
    public void Adopt(PlanCacheEntry entry) => _cache.Store(entry);

    /// <summary>
    /// **执行至多一步**。
    ///
    /// <para>
    /// 返回 <see cref="PlanLoopOutcome.NeedsPlan"/> 时 <paramref name="next"/> 等于 <paramref name="live"/>
    /// ——**规划状态没有前进**。调用方据此产出新方案并 <see cref="Adopt"/>，下一帧再进来。
    /// </para>
    /// <para>
    /// <b>"状态没前进"不等于"没有任何副作用"</b>：控制变化那一路会
    /// <see cref="PlanReplanCache.Clear"/> 掉缓存（这正是它的处置——旧方案据以成立的
    /// 前提已经变了，留着它只会让下一帧再判一次）。所以调用方不能把
    /// "这一帧什么都没发生"当成缓存仍然可用的证据。
    /// </para>
    /// <para>
    /// 返回执行档时 <paramref name="next"/> 是推演出的下一状态，游标已前进一格。
    /// </para>
    /// <para>
    /// <b>版本为什么要单独传，而不是读 <c>live.Versions</c>。</b>
    /// 这是本仓库既有的形状（<see cref="PlanRecheck.Check"/> 与
    /// <see cref="PlanReplanCache.ShouldReplan"/> 都是这样），而在这里它是**必须**的：
    /// <see cref="PlannerState.AdvanceTo"/> 与 <see cref="PlannerState.SetGauge"/> 每改一次都会
    /// 递增 <c>StateVersion</c>，而活状态每帧都在被推进时间。直接读 `live.Versions`
    /// 等于让缓存键每帧都变一次 ⇒ 缓存永不命中，而读数会显示"触发器工作正常"。
    /// 传进来的这一份是<b>世界声明的</b>版本（观测投影写的那一份），它只在世界真的变了时才动。
    /// </para>
    /// </summary>
    /// <param name="live">活状态：本帧从观测投影出来的起点。**时间必须是真实的现在**。</param>
    /// <param name="declared">世界声明的版本四元组（缓存键）。**不读 <paramref name="live"/> 里那一份**。</param>
    /// <param name="next">执行之后的下一状态；没执行时等于 <paramref name="live"/>。</param>
    /// <param name="observation">
    /// 本帧的演练观测。**默认值 = 不检查滞后**（`AllowedLagMs = 0` 命中 `IsLagging` 的第一道守卫），
    /// 所以不传它的调用方行为与从前逐位相同。
    /// </param>
    public PlanLoopReport Step(
        in PlannerState live,
        in PlanStateVersions declared,
        out PlannerState next,
        in PlanDrillObservation observation = default)
    {
        next = live;

        // ⓪ **演练判定及其处置**。这是 `PlanDrill.ResponseOf` 的**生产消费者**——
        //    在此之前它没有任何调用者，于是"五种演练各有处置"只是查表查对了。
        //
        //    只有两档在这里动手：状态滞后（拒绝做决定）与控制变化（作废重算）。
        //    晚到与提交失败**不在这里**——它们由下面执行步的失败路径产生，
        //    在这里判等于用调用方手填的布尔值替代真实裁决。
        //    模型拒载也不在这里：本回路本来就没有可装载的模型，"退回无模型路径"
        //    是唯一存在的路径（这一点已在计划里如实记为空洞）。
        var drill = PlanDrill.Classify(in observation);
        switch (PlanDrill.ResponseOf(drill))
        {
            case PlanDrillResponse.Reobserve:
                // 观测比现在旧太多 ⇒ 这一帧既不能执行也不能重算：两个动作都建立在旧事实上。
                ReobserveRequests++;
                LastDrill = drill;
                return new PlanLoopReport(
                    PlanLoopOutcome.ObservationStale, drill, PlanReplanReason.VersionsUnchanged,
                    SkippedSteps: 0, StepIndex: PlanLoopReport.NoStep, Step: default, IsConclusive: false);

            case PlanDrillResponse.DiscardPlanAndReplan:
                // 控制面变了 ⇒ 整份方案作废。**必须 Clear 而不是只报 NeedsPlan**：
                // 后者会留下一份仍然"可复用"的旧条目，而缓存键里的约束分量
                // 只要调用方漏传一次就会把它放回来。
                _cache.Clear();
                LastDrill = drill;
                return Needs(drill, PlanReplanReason.ConstraintsChanged, stepIndex: PlanLoopReport.NoStep, skipped: 0);
        }

        if (_cache.Entry is not { } stored)
            return Needs(PlanDrillKind.None, PlanReplanReason.ColdStart, stepIndex: PlanLoopReport.NoStep, skipped: 0);

        // ① **先把时间锚对齐，并如实记下跳过了几步。**
        //
        //    这一步必须在触发器之前。写反了是一个实测过的漏洞：触发器一旦判"要重算"，
        //    本帧就交出一条新方案、不再往下走，于是"跳过了几步"永远记不上，
        //    而这个计数恰恰在最需要它的时刻（剩下全是过去的推进步 ⇒ 整个方案作废）恒为 0。
        //    读数上只表现为"从没跳过早到的推进"。
        //
        //    跳过它们**不是**"假装它们执行过了"：它们要结算的被动事件已经由现实结算，
        //    再执行一次会把时间推回过去（内核会正确地拒绝）。
        var aligned = stored.AlignTo(live.NowMs);
        var alignedIndex = aligned is { } next2 ? next2.StepIndex : stored.Steps.Length;
        var skipped = alignedIndex - stored.StepIndex;
        if (skipped > 0)
        {
            SkippedAdvances += skipped;
            _cache.Store(stored with { StepIndex = alignedIndex });
        }

        // ② 再问触发器。判定发生在**执行之前**，所以"不重算"是真的省下了那次搜索。
        //
        //    这一句同时覆盖了冷启动、版本变化、陈旧与"上次交出去的方案自己已经不可用"
        //    四类理由——它们都在 `PlanReplanTrigger` 里逐分量判过，这里不再重写一遍。
        //    对齐之后的游标已经进缓存，所以这里看到的是**对齐后**的可用性，不会因为
        //    游标停在过去的推进步上而误判整条方案作废。
        var decision = _cache.ShouldReplan(_kernel, declared, live, _staleAfterMs);
        if (decision.ShouldReplan)
            return Needs(PlanDrillKind.None, decision.Reason, stepIndex: PlanLoopReport.NoStep, skipped);

        // ③ 越过视界 ⇒ 这条方案覆盖的时间已经用完了。这不是异常，是正常到期。
        if (live.NowMs >= stored.HorizonMs)
            return Needs(PlanDrillKind.None, PlanReplanReason.StalePlan, stepIndex: PlanLoopReport.NoStep, skipped);

        if (aligned is not { } entry)
        {
            // 剩下的全是过去的推进步 ⇒ 没有可执行的步了。
            return Needs(PlanDrillKind.None, PlanReplanReason.StalePlan, stepIndex: PlanLoopReport.NoStep, skipped);
        }

        var pending = entry.Steps[entry.StepIndex];
        return pending.IsAdvance
            ? StepAdvance(entry, pending, live, skipped, out next)
            : StepAction(entry, pending, live, skipped, out next);
    }

    // 推进步：用内核**重新导出**那一刻，而不是信方案里记的时刻。
    private PlanLoopReport StepAdvance(
        in PlanCacheEntry entry,
        in PlanStep pending,
        in PlannerState live,
        int skipped,
        out PlannerState next)
    {
        next = live;
        var wantedAtMs = pending.AdvancedToMs;

        if (!_kernel.AdvanceToNextEvent(live, entry.HorizonMs, out var advanced, out var atMs))
        {
            // 防御性分支：**接进回路的内核（今天只有 `BardPlanningKernel`）到不了这里**。事件表无条件报出视界（`BardEventSchedule.Walk` 的 `WaitBoundary`），而 `Step` 的 ③ 保证进入本函数时 `NowMs < HorizonMs`，所以总有一个严格未来的事件；`BardPlanningKernel` 在 `TryResolve` 之后还有两道守卫，同样不触发。仓里一共 5 个 `IPlanningKernel` 实现，**另外四个从不经过回路**：`ToyKernel` 与 CLI 自检内核恒返回 true，`LayeredCandidateKernel` 与 `TruncatedDomainKernel` 恒返回 false。所以"这条路径不可达"只对回路里的那一个内核成立，**不要**把它算成已验证，也不要拿另外四个的返回值去推回路行为。
            return Needs(PlanDrillKind.LateArrival, PlanReplanReason.StalePlan, entry.StepIndex, skipped);
        }

        // **`!=` 而不是 `>`。** 世界前进之后重新导出的事件时刻会**早于**方案记的那个，
        // 而那是唯一要紧的方向：放过的后果不是少一次检查，而是后续每一步都在错误的时刻上被验证。
        if (atMs.DueAtMs != wantedAtMs)
            return Needs(PlanDrillKind.LateArrival, PlanReplanReason.StalePlan, entry.StepIndex, skipped);

        next = advanced;
        StepsExecuted++;
        RecordConclusion(entry.IsConclusive);
        _cache.Store(entry.AdvanceCursor());
        return new PlanLoopReport(
            PlanLoopOutcome.ExecutedAdvance, PlanDrillKind.None, PlanReplanReason.VersionsUnchanged,
            SkippedSteps: skipped, StepIndex: entry.StepIndex + 1, Step: pending, IsConclusive: entry.IsConclusive);
    }

    // 动作步：**对着活状态**问合法性与应用，生效时刻由此刻的 `NowMs` 现算。
    private PlanLoopReport StepAction(
        in PlanCacheEntry entry,
        in PlanStep pending,
        in PlannerState live,
        int skipped,
        out PlannerState next)
    {
        next = live;
        var action = pending.Action;

        // 在途不复招：同一个动作已经提交未生效时，**这一帧什么都不做**，等下一帧。
        //
        // 这里与 `PlanRecheck` 的处置不同是有意的。`PlanRecheck` 把在途折成"不可复用"，
        // 因为它回答的是方案级问题；而执行回路面对在途的正确动作是**等**，
        // 不是作废重来——作废重来会让我们重新规划出一条同样以它开头的方案，
        // 然后再次撞上在途，每帧一次，直到它生效。
        if (_ledger is not null)
        {
            var resubmit = _ledger.CanResubmit(action.ActionId);
            if (resubmit is PlanResubmitDecision.BlockedByInFlight or PlanResubmitDecision.BlockedByConfirmed)
            {
                // **什么都不做，也不推进游标。** 宿主回填 ledger 之后，"已经确认"的那一步
                // 由下一次 `Check`/游标自然绕过；替它前移游标等于假装知道了确认结果。
                //
                // `SkippedSteps` 必须把本帧已经跳过的推进步带上：这一帧确实既跳过了过去的
                // 推进步、又在等在途，报告若写 0 就与 `SkippedAdvances` 这个累计读数自相矛盾。
                return new PlanLoopReport(
                    PlanLoopOutcome.Waiting,
                    PlanDrillKind.None,
                    PlanReplanReason.VersionsUnchanged,
                    SkippedSteps: skipped,
                    StepIndex: entry.StepIndex,
                    Step: pending,
                    // **报 `false`，尽管这一帧手里确实有一条方案。**
                    //
                    // 这个字段的契约是"**这一帧**所用的方案是否来自一次证完了的搜索"，
                    // 而"用"在这里指**已执行**：`ConclusiveExecutions`/`ProvisionalExecutions`
                    // 两个累计数就是这么记的（只在 `StepsExecuted++` 旁边）。
                    // 若这里报 `entry.IsConclusive`，同一个布尔在"回合读数"与"本帧读数"里
                    // 就有两套口径——等待帧会显示 `IsConclusive: true` 而计数器不动，
                    // 读的人无法判断到底是哪一边错了。
                    IsConclusive: false);
            }
        }

        if (!_kernel.IsLegal(live, action, out _))
            return Needs(PlanDrillKind.SubmissionFailed, PlanReplanReason.StalePlan, entry.StepIndex, skipped);

        if (!_kernel.Apply(live, action, out next, out _))
            return Needs(PlanDrillKind.SubmissionFailed, PlanReplanReason.StalePlan, entry.StepIndex, skipped);

        StepsExecuted++;
        RecordConclusion(entry.IsConclusive);
        _cache.Store(entry.AdvanceCursor());
        return new PlanLoopReport(
            PlanLoopOutcome.ExecutedAction, PlanDrillKind.None, PlanReplanReason.VersionsUnchanged,
            SkippedSteps: skipped, StepIndex: entry.StepIndex + 1, Step: pending, IsConclusive: entry.IsConclusive);
    }

    // 记下"这一帧执行的那一步，是拿哪一档方案做的决定"。
    //
    // 两个累计数分开而不是一个计数加一个布尔：真实运行里两者都非零，才说明
    // "两种方案都真的被拿来执行过"。合并成一个数字之后，"全部是暂定方案"与
    // "全部是穷尽结论"会是同一个读数，看不出来。
    private void RecordConclusion(bool isConclusive)
    {
        if (isConclusive)
            ConclusiveExecutions++;
        else
            ProvisionalExecutions++;
    }

    private PlanLoopReport Needs(PlanDrillKind drill, PlanReplanReason reason, int stepIndex, int skipped)
    {
        ReplanRequests++;
        LastDrill = drill;
        LastReplanReason = reason;
        return new PlanLoopReport(
            PlanLoopOutcome.NeedsPlan, drill, reason, skipped, stepIndex, default, IsConclusive: false);
    }
}
