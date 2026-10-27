using AEAssist.ACR.Shared.Planning;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **决策配置快照**：<see cref="BardPolicy"/> 的属性 setter 把值同步进
/// <see cref="BardDecisionLoop"/>，循环只读这份纯值，不回读策略对象。两个 `long` 是**安全与诊断**
/// 参数，不是收益参数（收益参数只有 <see cref="BardTuning"/> 一份）。
/// </summary>
internal readonly record struct BardDecisionConfig
{
    public int BeamDepth { get; init; }

    public int BeamWidth { get; init; }

    /// <summary>每个 GCD 槽的 oGCD 预算（D6 结构参数；0 = 未设，构造时按出厂 2 补）。</summary>
    public int OgcdPerSlot { get; init; }

    /// <summary>GCD 分支上限（D6 结构参数；0 = 未设，构造时按出厂 6 补）。</summary>
    public int GcdBranches { get; init; }

    /// <summary>开窗时机：`Auto` 由 <see cref="BardWindowPlanner"/> 算窗口起点，`Off` = 到期就交。</summary>
    public BardWindowPlan WindowPlan { get; init; }

    /// <summary>歌轴：`Auto` 允许"放浪神复唱就绪且规划窗覆盖范围内"重唱，`Off` = 只在没歌时唱。</summary>
    public BardSongPlan SongPlan { get; init; }

    /// <summary>伶牙俐齿安全冗余（毫秒，0 = 关掉这条强制）。</summary>
    public long IronJawsSafetyMs { get; init; }

    /// <summary>诊断用的强制开窗时刻（毫秒，0 = 关；只给 `free` 第二窗那次对照）。</summary>
    public long ForceWindowMs { get; init; }

    /// <summary>
    /// 当次收益参数集（<see cref="BardTuning"/>，构造后不变）：θ、绝峰箭压窗、完美音调余量、伶牙俐齿
    /// 倍率比、开窗提前量 / 死区、两个溢出价与 oGCD 分支上限都从这里流进评分器与候选资格。
    /// 生产 = `BardPolicy.Tuning`；先验值等于改造前的硬编码常量。
    /// </summary>
    public BardTuning Tuning { get; init; }

    /// <summary>
    /// D3 的影子价格；null = 叶子不加价格项（默认，与没有这一层时逐位相同）。
    /// 构造后不变：搜索实例在 `BardDecisionLoop` 的构造函数里一次性拿到这份引用。
    /// </summary>
    public BardPrices? Prices { get; init; }

    /// <summary>
    /// D4 的续期价值；null = 叶子不加价值项（默认，与没有这一层时逐位相同）。
    /// 构造后不变：搜索实例在 `BardDecisionLoop` 的构造函数里一次性拿到这份引用。
    /// </summary>
    public BardUtility? Utility { get; init; }

    /// <summary>
    /// 规划器约束集；null = 没有约束（默认，候选门逐位不变）。
    ///
    /// <para>
    /// 给了它，候选资格就多一道 <see cref="PlanConstraintSet.IsProhibited"/>：
    /// 于是"这一发不许打"只有一个来源（约束），而不是候选门与约束各一份判据。
    /// 生产者是 <see cref="BardConstraintSource"/>，生产入口每帧把
    /// <see cref="BardControl"/> 的当前状态喂进去。
    /// </para>
    /// <para>
    /// <b>它是引用而不是快照</b>：约束集由调用方在帧内更新（热键按下 → 下一帧生效），
    /// 而本类型每帧只读一次。快照会让"这一帧按下的抑制"晚一帧才生效——
    /// 而那一帧里规划器已经选好了要打的爆发。
    /// </para>
    /// </summary>
    public PlanConstraintSet? Constraints { get; init; }
}

/// <summary>
/// **搜索 / 选招 / 开窗决策**：① 选招（<see cref="Select"/> 走 <see cref="BardSequenceSearch"/>）；
/// ② 搜索缓存与双焦点仲裁（<see cref="EnsureSequenceDecision"/>）；
/// ③ 开窗迟滞（<see cref="EnsureWindowStart"/>）。
/// **不持有 <see cref="BardPolicy"/>**：构造注入它真正依赖的四个组件（<see cref="BardObservation"/> /
/// <see cref="BardControl"/> / <see cref="BardSessionMemory"/> / <see cref="BardRecoveryController"/>）
/// 与一份 <see cref="BardDecisionConfig"/>；时间轴与只读诊断面按参数传入。
/// **每帧一次的两道门都在这里**：<see cref="_refreshedAtMs"/>（检查与写入分在
/// <see cref="TryBeginRefresh"/> / <see cref="EndRefresh"/>，写入时刻在刷新段末尾、`RecordLiveState`
/// 之前）与 <see cref="_searchAtMs"/>（搜索本身）。两条 lane 在同一帧上第二次进来会拿到缓存。
/// </summary>
internal sealed class BardDecisionLoop
{
    private readonly BardObservation _observation;
    private readonly BardControl _control;
    private readonly BardSessionMemory _memory;
    private readonly BardRecoveryController _recovery;
    private readonly PlanConstraintSet? _constraints;

    private BardDecisionConfig _config;

    // 当次收益参数集：`_config.Tuning` 的本地副本——`in` 参数只能传字段 / 局部变量，
    // 属性（`Tuning`）不能按引用传。构造后不变，与 `_config` 同寿命。
    private readonly BardTuning _tuning;

    private const long NeverMs = long.MinValue;

    // 上一次刷新用的帧时刻。同一个时刻两条 lane 只刷新一次：GCD lane 会把"这一帧选了什么"写进
    // 会话记忆，oGCD lane 若再刷一遍，同一个时刻就有了两份事实（观测层刻意避免的正是这个）。
    private long _refreshedAtMs = NeverMs;

    // 束搜索的实例：持有可复用的束缓冲（每帧一次搜索，不每帧新开数组）。
    private readonly BardSequenceSearch _sequenceSearch = new();

    // 决策帧缓存：同一帧的 GCD 与 oGCD 两条 lane **必须**读同一次搜索的结果，
    // 否则"同一序列"只是口头约定。键是 `BardState.NowMs`（观测层按帧缓存，它一帧只变一次）。
    private long _searchAtMs = NeverMs;
    private BardSequenceDecision _searchDecision;

    // P2b 的跨帧状态：这一轮爆发窗的起点（绝对战斗时刻）。`null` = 还没规划。
    // 迟滞见 EnsureWindowStart：窗内不改、兑现前不改、错过（t_w + 窗口长之后）才重算。
    // 作废有三处：`BardPolicy.Refresh` 的时间倒退检查（`DropCrossFrameStateBefore`）、
    // 死亡 / 复活边沿（`ClearOnRecoveryEdge`，由策略在识别到边沿当帧调用）、换场 / 换轴（`Reset`）。
    private long? _plannedWindowStartMs;

    public BardDecisionLoop(
        BardObservation observation,
        BardControl control,
        BardSessionMemory memory,
        BardRecoveryController recovery,
        BardDecisionConfig config)
    {
        // `default(BardTuning)` 是零值（θ = 0、倍率比 = 0），不是先验；零值一律按先验处理。
        if (config.Tuning == default)
            config = config with { Tuning = BardTuning.Prior };
        // D6：两个结构整数 0 表示"没设"（`BardPolicy` 总会填；直接构造配置的测试/诊断不填时按出厂值）。
        if (config.OgcdPerSlot == 0)
            config = config with { OgcdPerSlot = BardSequenceSearch.OgcdPerSlot };
        if (config.GcdBranches == 0)
            config = config with { GcdBranches = BardSequenceSearch.GcdBranches };
        _observation = observation;
        _control = control;
        _memory = memory;
        _recovery = recovery;
        _constraints = config.Constraints;
        _config = config;
        _tuning = config.Tuning;
        // D3：价格层是 opt-in 的一份纯值；null 时搜索的 `Prices` 也是 null，叶子逐位不变。
        _sequenceSearch.Prices = config.Prices;
        // D4：价值层同一条纪律——null 时搜索的 `Utility` 也是 null，叶分完全不进这一支。
        _sequenceSearch.Utility = config.Utility;
    }

    /// <summary>最近一次束搜索的决策（只读诊断：分数、槽数、两发 oGCD）。</summary>
    public BardSequenceDecision SequenceDecision => _searchDecision;


    public int BeamDepth
    {
        get => _config.BeamDepth;
        set => _config = _config with { BeamDepth = value };
    }

    public int BeamWidth
    {
        get => _config.BeamWidth;
        set => _config = _config with { BeamWidth = value };
    }

    /// <summary>每个 GCD 槽的 oGCD 预算（D6 结构参数；默认 = 出厂 2）。</summary>
    public int OgcdPerSlot
    {
        get => _config.OgcdPerSlot;
        set => _config = _config with { OgcdPerSlot = value };
    }

    /// <summary>GCD 分支上限（D6 结构参数；默认 = 出厂 6）。</summary>
    public int GcdBranches
    {
        get => _config.GcdBranches;
        set => _config = _config with { GcdBranches = value };
    }

    public BardWindowPlan WindowPlan
    {
        get => _config.WindowPlan;
        set => _config = _config with { WindowPlan = value };
    }

    public BardSongPlan SongPlan
    {
        get => _config.SongPlan;
        set => _config = _config with { SongPlan = value };
    }

    /// <summary>伶牙俐齿安全冗余（毫秒，0 或负数 = 关掉这条强制）。</summary>
    public long IronJawsSafetyMs
    {
        get => _config.IronJawsSafetyMs;
        set => _config = _config with { IronJawsSafetyMs = value };
    }

    /// <summary>诊断：把某一轮爆发窗钉死在指定的绝对战斗时刻（毫秒，0 = 关）；语义见
    /// <see cref="BardPolicy.ForceWindowMs"/>。</summary>
    public long ForceWindowMs
    {
        get => _config.ForceWindowMs;
        set => _config = _config with { ForceWindowMs = value };
    }

    /// <summary>当次收益参数集（只读；构造后不变，改参数 = 重建策略）。</summary>
    public BardTuning Tuning => _tuning;

    // ── 每帧一次的门 ────────────────────────────────────────────────────────────────

    /// <summary>
    /// 这一帧还要不要刷新：`false` = 同一个帧时刻已经刷过（第二条 lane 直接返回）。
    /// **只回答，不写入**——写入在 <see cref="EndRefresh"/>。
    /// </summary>
    public bool TryBeginRefresh(long nowMs) => nowMs != _refreshedAtMs;

    /// <summary>帧刷新段结束：记下这一帧，后续 lane 不再重跑（含搜索与开窗）。</summary>
    public void EndRefresh(long nowMs) => _refreshedAtMs = nowMs;

    /// <summary>锚点换了（<see cref="BardPolicy.ResumeAt"/>）：下一帧必须重新刷新，跨帧记录不清。</summary>
    public void InvalidateFrame() => _refreshedAtMs = NeverMs;

    /// <summary>换场 / 换轴：作废开窗计划与每帧门；搜索缓存不在这里清（键是 `BardState.NowMs`）。</summary>
    public void Reset()
    {
        _plannedWindowStartMs = null;
        _refreshedAtMs = NeverMs;
    }

    /// <summary>死亡 / 复活边沿当帧：计划与搜索缓存作废；每帧门不动（那一帧已经刷过）。</summary>
    public void ClearOnRecoveryEdge()
    {
        _plannedWindowStartMs = null;
        _searchDecision = default;
        _searchAtMs = NeverMs;
    }

    /// <summary>
    /// 跨帧记录的作废分两半：GCD / 爆发窗起点在
    /// <see cref="BardSessionMemory.DropCrossFrameStateBefore"/>；开窗计划在这里——它存的是**绝对
    /// 战斗时刻**，时间倒退/相等就必须作废，否则会拿上一场的 t_w 门这一场。
    /// </summary>
    public void DropCrossFrameStateBefore(long elapsedMs, long timelineMs)
    {
        _memory.DropCrossFrameStateBefore(elapsedMs);

        if (_plannedWindowStartMs is { } plannedWindowStart && plannedWindowStart >= timelineMs)
            _plannedWindowStartMs = null;
    }

    // ── 候选面（只给离线蒸馏 / 强制动作判据读，生产路径不调） ────────────────────────────

    /// <summary>
    /// 把当前帧 GCD lane 的**全部候选与分数**摊开（只给离线蒸馏读，生产路径不调）。
    /// 与 `ResolveGcd` 同一套 mask 与打分，所以"标签不在候选里"（这一帧根本不可选）
    /// 与"分数算错"这两种失败能分开。返回写入的条数。
    /// </summary>
    public int CopyGcdCandidates(Span<BardCandidateScore> destination) =>
        CopyCandidates(BardActionTag.Gcd, destination);

    /// <summary>
    /// 把指定 lane 的**全部候选与分数**摊开（只给离线规划/蒸馏读，生产路径不调）。
    /// 与 `ResolveGcd`/`ResolveOgcd` 同一套 mask 与打分，所以"标签不在候选里"（这一帧根本不可选）
    /// 与"分数算错"这两种失败能分开。返回写入的条数。
    /// </summary>
    public int CopyCandidates(BardActionTag lane, Span<BardCandidateScore> destination)
    {
        if (destination.Length == 0)
            return 0;
        var state = _observation.State;
        var count = 0;
        for (var index = 0; index < BardActions.Count && count < destination.Length; index++)
        {
            var action = (BardAction)index;
            ref readonly var def = ref BardActions.Of(action);
            if ((def.Tags & lane) == 0)
                continue;
            ref readonly var view = ref _observation.View(action);
            if (!BardCandidateGate.AllowedByKnowledge(action, in view, in state, _control, _constraints, state.NowMs))
                continue;
            var score = ModelScore(action, in state);
            destination[count++] = new BardCandidateScore(action, score);
        }

        return count;
    }

    // ── 选招 ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 指定 lane 的选招：读本帧的搜索决策（同一帧 GCD / oGCD 读到的是同一个结果）。
    /// 返回 `null` = 这一帧没有合法候选。
    /// </summary>
    /// <param name="lane">要选的 tag（GCD / oGCD）。</param>
    /// <param name="state">本帧状态（调用方已刷新过的那一份）。</param>
    /// <param name="timeline">外部时间轴（策略输入，按参数传）。</param>
    /// <param name="diagnostics">只读诊断面（周期观察与 SecondOgcd 计划测量写在这里）。</param>
    /// <param name="bestScore">出手阈值用的那一个数，与 `CopyCandidates` 同一把尺。</param>
    public BardAction? Select(
        BardActionTag lane,
        in BardState state,
        BardTimeline timeline,
        BardDiagnostics diagnostics,
        out float bestScore) =>
        SelectBySequenceSearch(lane, in state, timeline, diagnostics, out bestScore);

    // ── 束搜索臂 ──────────────────────────────────────────────────────────────────
    //
    // 那个数不是"这一发此刻值多少"，而是"把这一发放进未来 N 个 GCD 槽里跑一遍，整条序列的
    // 累计伤害 + 终止存量"。三条口径：① 两条 lane 按 `BardState.NowMs` 读同一次搜索（GCD 与
    // oGCD 必然来自同一条序列）；② 候选集与 mask 一个字不动（第一槽用帧上的 `view.Ready` 再叠
    // `BardControl`，往后几槽用 `BardRollout.CanUse`，搜索绕不过玩家控制）；③ 出手阈值是
    // `ObjectiveDamage(chosen)`，`score <= 0` 不出手。
    private BardAction? SelectBySequenceSearch(
        BardActionTag lane,
        in BardState state,
        BardTimeline timeline,
        BardDiagnostics diagnostics,
        out float bestScore)
    {
        var decision = EnsureSequenceDecision(in state, timeline, diagnostics);
        var action = lane == BardActionTag.Gcd ? decision.Gcd : decision.FirstOgcd;
        var scoringState = decision.Target is { } target
            ? BardCandidateGate.ProjectTargetState(in state, in target) : state;
        bestScore = action is { } chosen ? ModelScore(chosen, in scoringState) : float.NegativeInfinity;
        return action;
    }

    private BardSequenceDecision EnsureSequenceDecision(
        in BardState state,
        BardTimeline timeline,
        BardDiagnostics diagnostics)
    {
        if (_searchAtMs == state.NowMs)
            return _searchDecision;

        // P4 只读测量：先过周期边界（`GcdRemainingMs` 上升沿 = 新 GCD 已开始），再让这一帧的决策
        // 记录/沿用计划。放在缓存检查之后，同一帧两条 lane 只跑一次。
        diagnostics.ObserveCycle(in state);

        // 第一槽的可用位图：帧上的 `Ready`（含复唱 / 射程 / 等级 / 前提）叠加手动控制的禁用判据。
        // 这是"搜索不许绕过玩家控制"的落点——位图之外的动作连候选都进不去。构造点只有
        // `BardTargetArbiter.FillSlotBitmap` 一处（A4：当前目标与次焦点读同一份判据）。
        Span<bool> allowed = stackalloc bool[BardActions.Count];
        BardTargetArbiter.FillSlotBitmap(
            state.CurrentTarget, _observation, _control, _recovery, timeline.NowMs(in state),
            requireInRange: false, allowed);

        var root = BardRollout.FromFrame(in state, _observation);
        var fightRemainingSec = RemainingSeconds(in state, timeline);
        var windowStart = EnsureWindowStart(in state, timeline);
        var windowStartRelative = windowStart is { } planned
            ? planned - timeline.NowMs(in state)
            : BardSequenceSearch.NoWindowGate;
        // 请求装配（A5）：一帧内不变的设置装配一次，两次搜索只换"根 / 帧 / 位图 / 剩余秒"。
        var settings = BuildSearchSettings(windowStartRelative);
        var request = new BardSearchRequest(
            root, state, _control, _tuning, settings, allowed, fightRemainingSec);

        var currentDecision = _sequenceSearch.Decide(in request);
        _searchDecision = currentDecision;

        var currentTargetUrgent = BardTargetArbiter.IsCurrentTargetUrgent(in state);
        if (!currentTargetUrgent && BardCandidateGate.PickSecondaryTarget(in state) is { } secondaryTarget)
        {
            var projected = BardCandidateGate.ProjectTargetState(in state, in secondaryTarget);
            var projectedRoot = BardRollout.FromFrame(in projected, _observation);
            Span<bool> secondaryAllowed = stackalloc bool[BardActions.Count];
            BardTargetArbiter.FillSlotBitmap(
                secondaryTarget, _observation, _control, _recovery, timeline.NowMs(in state),
                requireInRange: true, secondaryAllowed);

            // 次焦点只换那四项（`WithVariation`），设置沿用上面装配好的同一份。
            var secondaryRequest = request.WithVariation(
                projectedRoot, projected, secondaryAllowed, RemainingSeconds(in projected, timeline));
            var secondaryDecision = _sequenceSearch.Decide(in secondaryRequest);
            // 裁决规则全部在 `BardTargetArbiter.ChooseSecondary`（A4）：只取它的 DoT 首格 / 缺的那条
            // DoT，用同一个 `ObjectiveDamage` 与当前目标首格比；当前目标的首格分与 `Select` 后面读的
            // 是同一格。返回 null = 保持当前目标的决策。
            if (BardTargetArbiter.ChooseSecondary(
                    in state, in secondaryTarget, in projected, in currentDecision, in secondaryDecision,
                    in _tuning) is { } adopted)
            {
                _searchDecision = adopted;
            }
        }

        _searchAtMs = state.NowMs;
        // **必须补 DoT**：安全冗余（用户设置，默认 2 秒）触发时不再让束搜索投票——直接改判伶牙俐齿。
        // 判据见 `BardSafetyPolicy.MustRefresh`（B-安全层）：爆发窗最后一秒重拍快照 / 军神里双 DoT
        // 只剩安全冗余。只在伶牙俐齿这一帧真的可用时改判（`allowed` 里已叠了手动控制、DoT 黑名单
        // 与复活保护），所以玩家禁掉 DoT 时这条不会硬来。
        if (IronJawsSafetyMs > 0
            && allowed[(int)BardAction.IronJaws]
            && _searchDecision.Gcd != BardAction.IronJaws
            && BardSafetyPolicy.MustRefresh(in root, in state, IronJawsSafetyMs))
        {
            _searchDecision = _searchDecision with { Gcd = BardAction.IronJaws };
        }

        // P4 只读测量：记录本周期的 `SecondOgcd` 计划。这一步不改 `_searchDecision`。
        diagnostics.NotePlan(in _searchDecision, in state);
        return _searchDecision;
    }
    // A5 的请求装配：一帧内不变的搜索设置只装一次。歌轴两档的兜底判据与拆分前逐字相同。
    private BardSearchSettings BuildSearchSettings(long windowStartRelative)
    {
        var songOnBurst = SongPlan == BardSongPlan.Auto && !_control.BurstBlocked;
        // 爆发被玩家关掉时没有窗口要渡，歌轴整个退化成 `Off` 行为（不切歌、不提放浪神）；
        // `DotBlocked` 与歌轴无关，不参与这条判据。
        var songWindowStartRelative = songOnBurst
            ? windowStartRelative
            : BardSequenceSearch.NoWindowGate;
        if (songOnBurst
            && songWindowStartRelative == BardSequenceSearch.NoWindowGate
            && WindowPlan == BardWindowPlan.Auto)
        {
            // 起手阶段窗口归起手、规划器不给 t_w：歌轴仍要回答"放浪神还罩不罩得住"，用"现在"当窗。
            // 不给这个兜底的话第一首歌会被价值更高的歌占掉，放浪神要等 120 秒后才切，开场就少一次覆盖。
            // 只在 Auto + 开窗规划开启时兜底；--window-plan=off 下这一档仍然整个不开。
            songWindowStartRelative = 0L;
        }

        return new BardSearchSettings(
            BeamDepth, BeamWidth, windowStartRelative, songOnBurst, songWindowStartRelative,
            IronJawsSafetyMs, OgcdPerSlot, GcdBranches);
    }


    // ── 开窗时机的迟滞（P2b） ───────────────────────────────────────────────────
    //
    // 三种情况**不重算**：① 窗内（任一爆发 buff 在身上）→ 保持计划；② 还没到点
    // （`now <= t_w + 20 s`）→ 保持计划（含"已经到点、正在交"）；③ `--window-plan=off` → 不做门。
    // 只有"错过了"（`now > t_w + 20 s` 还没兑现）才重算。`Reset()` 清空。
    //
    // **第一窗归起手**：起手 plan（3g100）本来就把猛者放在第 3 个 GCD（≈7.5 s），规划器再把窗压到
    // 队伍窗起点（5 s）就是两个调度器抢同一件事，`free` 的 −321（`partyBuff` −213、`expected` −109）
    // 全发生在开场。所以起手 plan 活跃、或开场 10 秒内，规划器一律不介入，只管第二窗之后。
    private const long OpenerOwnedWindowMs = 10_000;

    private long? EnsureWindowStart(in BardState state, BardTimeline timeline)
    {
        if (WindowPlan == BardWindowPlan.Off)
            return null;
        // 刚开完爆发就死的恢复门：到下一个 120 秒周期之前不做开窗门。开关本身也被 mask，
        // 这里再挡住"提前规划下一窗"的迟滞，复活后不会把下一窗的 t_w 锚在死前那一刻。
        if (_recovery.BurstSwitchesHeld)
            return null;

        // **诊断**（P2b-fix3）：把窗口钉死在指定时刻。它只回答"这一帧做不做门"，不参与规划——
        // 目的是把某一窗强制钉在 `T`，量 `partyBuff` 随 `T` 的形状。
        var timelineNow = timeline.NowMs(in state);
        if (ForceWindowMs > 0)
        {
            return timelineNow >= ForceWindowMs - BardWindowPlanner.HorizonMs
                   && timelineNow <= ForceWindowMs
                ? ForceWindowMs
                : null;
        }

        // 第一窗归起手：还在开场 10 秒里时规划器不介入。
        if (state.ElapsedMs < OpenerOwnedWindowMs)
            return null;

        if (state.RagingRemainingMs > 0 || state.BattleVoiceRemainingMs > 0 || state.RadiantFinaleRemainingMs > 0)
        {
            // 窗已经在跑：计划不许再变（变了下一次交开关的时机就漂了）。
            _plannedWindowStartMs ??= timelineNow;
            return _plannedWindowStartMs;
        }

        if (_plannedWindowStartMs is { } planned)
        {
            if (timelineNow <= planned + BardWindowPlanner.WindowMs)
                return planned;
            // 错过：这一窗没交出去（被禁用 / 时间轴挡住 / 帧太稀），重算。
            _plannedWindowStartMs = null;
        }

        _plannedWindowStartMs = BardWindowPlanner.ChooseWindowStart(in state, timeline, in _tuning);
        return _plannedWindowStartMs;
    }

    // 模型臂的分数（`CopyCandidates` 与 `Select` 必须同一份口径：前者是离线的
    // 候选观测面/强制动作判据，两者读不同的数会让"标签不在候选里"与"分数算错"混在一起）。
    private float ModelScore(BardAction action, in BardState state) =>
        BardDamageModel.ObjectiveDamage(in state, action, in _tuning);

    // 战斗剩余秒（`(FightEndMs − now) / 1000`）：`FightEndMs` 是**估计**，`null` = 不知道。
    // 它只用来把 DoT 估值终点（根帧 + 一个 DoT 周期）按战斗结束收紧（P2）。
    private static double? RemainingSeconds(in BardState state, BardTimeline timeline) =>
        timeline.FightEndMs is { } end ? Math.Max(0d, (end - timeline.NowMs(in state)) / 1_000d) : null;
}
