using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **P2.1 / P2.2 同父候选对账**：从一个父状态出发，把**每一个合法候选**各自当首动作，
/// 然后用同一条世界线把后续续跑完，逐行打印
/// <c>动作 / 教师值 / 模型值 / 实际续跑收益 / 差额归到哪一段</c>。
///
/// <para>
/// 为什么必须"同一父"。现有的 `rankingSibling` 按 <c>EpisodeKey</c>（<c>stage{阶段}-start{起点}</c>）
/// 分组，那 8 个状态是同一次随机游走散出来的——它们共享前缀，但**父状态不是同一个**。
/// 用它们做配对比较等于拿"两个不同起点的最优值"相减，差值里混着起点本身的差距，
/// 于是"模型排错了"与"这两条路本来就一好一坏"在读数上同形。
/// </para>
/// <para>
/// 为什么必须"同一世界线"。诗心 80%、鹰眼 35% 这些机会节点在两条候选上会走出不同相位；
/// 若各掷各的骰子，两个续跑收益的差里就混着运气。<see cref="ScenarioRandomSource"/> 的
/// 输入是语义键（接缝 + 绝对时刻 + 同刻序号），与候选走了哪条分支无关，
/// 所以同一刻同处的判定在两条候选上拿到同一个结果——配对差才只剩策略差。
/// </para>
/// <para>
/// <b>教师值用 <see cref="PlanOracle.Solve"/> 带同一条世界线求解</b>，不是用 <c>PlanTeacher.Label</c>
/// 的求积版本。理由同上：求积版本回答"期望上哪个好"，而这里要回答"在这条世界上哪个好"，
/// 两者在非线性处（资源上限、阈值档位）不等，混用会让差额里混进"期望 vs 实现"的项。
/// </para>
/// <para>
/// <b>P2.2 的拆账口径</b>：差额按**首步**的三段拆账归因，而不是按整段续跑。
/// 整段续跑里两边的动作序列早已分叉，"差在直伤还是差在 DoT"没有唯一答案；
/// 首步是两条路唯一的共同点，它那一笔收益（含 DoT 在首步区间内的跳）是真正可归因的部分。
/// 剩下的部分打成一列 <c>tail</c>，明确标成"从第二步起就不可归因"。
/// </para>
/// </summary>
internal static class SiblingsCommand
{
    private const long KernelHorizonMs = 60_000;

    /// <summary>续跑视界：从父状态起算，与训练标签的口径一致（60 秒）。</summary>
    private const long DefaultRolloutHorizonMs = 60_000;

    /// <summary>
    /// 续跑上限。教师与续跑各解一次同一个题，所以这条预算被调用两遍。
    /// 8 个动作 / 15 万节点是"够覆盖一段完整循环、又不至于让 26 个候选跑上一个小时"的折中。
    /// </summary>
    private const int DefaultOracleBudget = 150_000;

    /// <summary>
    /// 教师搜索的上限。**它能不能证明最优，是这条命令唯一的正当性来源。**
    ///
    /// <para>
    /// 实测（2026-11-04，交战夹具，60 秒视界）：60 000 ms + 8 个动作下
    /// `expanded=150 009`、`BudgetReached=true`、`OptimalityProven=false`——
    /// 每一条候选都撞满了预算。于是 24 行的 `regret` **全是负数**，
    /// "贪心续跑比教师还高"。那不是策略赢，是教师根本没解完。
    /// </para>
    /// <para>
    /// 所以视界与预算都做成可扫的（`--horizon` / `--oracle-budget`），
    /// 并且**每次运行都把 `OptimalityProven` 印出来**：一个证明不了最优的"教师值"
    /// 不该被当成教师值用，而这件事必须看得见，不能靠读代码去猜。
    /// </para>
    /// </summary>
    private static PlanOracleLimits LimitsOf(CliOptions options) => PlanOracleLimits.Small with
    {
        MaxActions = options.OracleActions > 0 ? options.OracleActions : 8,
        MaxWaits = options.OracleWaits > 0 ? options.OracleWaits : 8,
        NodeBudget = options.OracleBudget > 0 ? options.OracleBudget : DefaultOracleBudget,
    };

    /// <summary>默认世界线：与训练样本的 seed 同一个。</summary>
    private const ulong DefaultSeed = 20261104UL;

    /// <summary>最多打印多少行；候选比这多时按教师值降序取前 N，并明确标出被砍掉几条。</summary>
    private const int MaxRows = 24;

    /// <summary>
    /// 拆账窗口：6 000 ms（两个 DoT 跳间隔）。
    ///
    /// <para>
    /// **不能用首步的 `effectiveAtMs` 当窗口终点。** 第一版就是这么写的，于是 oGCD 与
    /// "GCD 已就绪"的动作窗口长度为 0，`dot` 段恒为 0、`direct` 只剩动作本身——
    /// 那一列看起来"没东西可拆"，其实是窗口取错了。GCD 每 2 500 ms 一发、
    /// DoT 每 3 000 ms 一跳，6 000 ms 保证两者都跨过。
    /// </para>
    /// </summary>
    private const long SplitWindowMs = 6_000;

    internal static int Run(CliOptions options)
    {
        // `--seed` 是既有的整数选项（默认 12 345）。它同时决定了夹具的续跑世界线；
        // 不额外造一个开关，因为"这条读数来自哪条世界线"必须与别处同一个来源。
        var seed = options.Seed < 0 ? DefaultSeed : (ulong)options.Seed;
        var limits = LimitsOf(options);
        var rolloutHorizonMs = options.SiblingHorizonMs > 0 ? options.SiblingHorizonMs : (int)DefaultRolloutHorizonMs;
        var coldResult = Report(coldStart: true, seed, limits, rolloutHorizonMs);
        var engagedResult = Report(coldStart: false, seed, limits, rolloutHorizonMs);
        return coldResult == 0 && engagedResult == 0 ? 0 : 1;
    }

    private static int Report(bool coldStart, ulong seed, PlanOracleLimits limits, int rolloutHorizonMs)
    {
        var kernel = BardFixture.CreateKernel(KernelHorizonMs);
        var parent = BardFixture.CreateStart(kernel);

        if (!coldStart && !BardFixture.Engage(kernel, ref parent, out var reason))
        {
            Console.Error.WriteLine($"siblings: could not build the engaged fixture: {reason}");
            return 1;
        }

        var candidates = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(parent, candidates, out var truncated);
        if (count <= 0)
        {
            Console.Error.WriteLine("siblings: the parent has no legal candidate -- nothing to compare.");
            return 1;
        }

        var horizon = parent.NowMs + rolloutHorizonMs;
        var rows = new List<Row>(count);
        var horizonBuffer = new PlanAction[PlanCapacity.CandidateActions];

        for (var index = 0; index < count; index++)
        {
            // 等待也照样进表：**"现在什么都别打"是一个真实选择**，把它排除掉会让
            // 所有"打比不打强多少"的差额失去零点。
            rows.Add(Build(kernel, parent, candidates[index], seed, horizon, horizonBuffer, limits));
        }

        // **排序按实测续跑值，不按教师值。**
        //
        // 实测（2026-11-04）：60 秒视界 + 8 个动作 / 15 万节点时，26 条候选**每一条**都撞满预算
        // （expanded=150 009、BudgetReached=true、OptimalityProven=false）；把视界压到 15 秒、
        // 预算抬到 40 万、动作数压到 2 仍然 `capReached=True`（动作上限剪掉 12.8 万分支）。
        // 也就是说：**这个问题的真最优在这台机器上算不出来**，oracle 给的永远只是一个被剪断的
        // 现职解。拿它当"真值"去量模型，量到的是"模型 vs 一个更差的策略"。
        //
        // 所以参照换成**实测**：把每条候选真的续跑一遍（`rollout` 列，逐段拆账、与 oracle 同一世界线），
        // 以其中最强者当参照。它是真最优的**下界**，而且是可复现的数，不依赖任何预算是否够。
        rows.Sort(static (left, right) => right.RolloutValue.CompareTo(left.RolloutValue));

        var shown = Math.Min(rows.Count, MaxRows);
        Console.WriteLine(
            $"siblings fixture={(coldStart ? "cold" : "engaged")} seed={seed} horizon={rolloutHorizonMs}ms budget={limits.NodeBudget}"
            + $" parentNow={parent.NowMs}ms candidates={count} truncated={truncated} shown={shown}");

        Console.WriteLine(
            "  action                          teacher      model   rollout     regret  oracle  replaygap  | direct      dot    party");

        for (var index = 0; index < shown; index++)
        {
            var row = rows[index];
            Console.WriteLine(
                $"  {row.Key,-28} {row.TeacherValue,10:0.###} {row.ModelValue,10:0.###} {row.RolloutValue,10:0.###} {row.TailValue,9:0.###}"
                + $" {row.OracleAccumulated,7:0.###} {row.ReplayGap,7:0.###}"
                + $"  | {row.RolloutSplit.Direct,8:0.###} {row.RolloutSplit.Dot,8:0.###} {row.RolloutSplit.Party,8:0.###}");
        }

        // 三路对照：实测最强的、教师挑的、模型挑的。
        //
        // `agree` 只问**模型有没有选中实测最强的那条**——那才是"模型在这个决策点上对不对"。
        // 与教师比是另一个问题（"模型与一个被剪断的搜索谁更准"），它印在 `agreeTeacher` 里，
        // 因为教师在这里不保证最优，那个答案天然偏保守。
        var bestRollout = rows[0];
        var bestTeacher = rows[0];
        var bestModel = rows[0];
        for (var index = 1; index < rows.Count; index++)
        {
            if (rows[index].TeacherValue > bestTeacher.TeacherValue)
                bestTeacher = rows[index];

            if (rows[index].ModelValue > bestModel.ModelValue)
                bestModel = rows[index];
        }

        Console.WriteLine(
            $"  best      rollout={bestRollout.Key} teacher={bestTeacher.Key} model={bestModel.Key}"
            + $" agree={string.Equals(bestRollout.Key, bestModel.Key, StringComparison.Ordinal)}"
            + $" agreeTeacher={string.Equals(bestTeacher.Key, bestModel.Key, StringComparison.Ordinal)}"
            + $" agreeRolloutTeacher={string.Equals(bestRollout.Key, bestTeacher.Key, StringComparison.Ordinal)}");

        // 模型选中的那条，在实测里排第几、比实测最强差多少 —— P2.2 的成品读数。
        Console.WriteLine(
            $"  modelpick rollout={bestModel.RolloutValue,10:0.###} reference={bestRollout.RolloutValue,10:0.###}"
            + $" shortfall={(bestRollout.RolloutValue - bestModel.RolloutValue):0.###}");

        // 重放对账：拆账那一路重放出的总数与 oracle 自报的总数应当一致。
        // 不一致说明"沿路径累加"和"搜索走过的路"不是同一条——这是夹具的缺陷，不是策略差。
        var worstGap = 0f;
        var worstKey = "none";
        for (var index = 0; index < rows.Count; index++)
        {
            var gap = MathF.Abs(rows[index].ReplayGap);
            if (float.IsNaN(gap) || gap <= worstGap)
                continue;

            worstGap = gap;
            worstKey = rows[index].Key;
        }

        Console.WriteLine(
            $"  reconcile worst-replay-gap={worstGap:0.###} at={worstKey}"
            + " (a nonzero gap means the split replay and the oracle walked different paths)");

        // **oracle 自己是不是最优，必须印出来。**
        // 全部 24 行 regret 为负意味着"贪心续跑比 oracle 还高"，而在一个最大化搜索里
        // 那只可能是 oracle 被截断了。`CapReached` / `BudgetReached` / 剪枝计数是唯一能证实
        // 这一点的读数——没有它，"oracle 不是最优"就只是一个猜测。
        var stats = bestTeacher.OracleStatistics;
        Console.WriteLine(
            $"  oracle    capReached={stats.CapReached} budgetReached={stats.Search.BudgetReached}"
            + $" optimalProven={stats.OptimalityProven} expanded={stats.Search.ExpandedNodes}"
            + $" actionPrunes={stats.ActionCapPrunes} waitPrunes={stats.WaitCapPrunes}"
            + $" advancePrunes={stats.AdvanceCapPrunes} bufferPrunes={stats.BufferPrunes}"
            + $" planLengthPrunes={stats.PlanLengthPrunes} unscored={stats.UnscoredTerminals}"
            + $" verdict={stats.SupportVerdict}");

        // 模型没选中实测最强的那条时，把"差多少、差在哪一笔"直接算出来 —— 这就是 P2.2 的成品。
        //
        // 归因口径：两边的 `Split` 都是各自**整条续跑**的逐段累加（不是首步），
        // 所以三段之差是"两条完整的路差在直伤/DoT/队伍支援各多少"，
        // 而不是"首步差多少、剩下不可归因"。
        if (!string.Equals(bestRollout.Key, bestModel.Key, StringComparison.Ordinal))
        {
            var gap = bestRollout.RolloutValue - bestModel.RolloutValue;
            var direct = bestRollout.RolloutSplit.Direct - bestModel.RolloutSplit.Direct;
            var dot = bestRollout.RolloutSplit.Dot - bestModel.RolloutSplit.Dot;
            var party = bestRollout.RolloutSplit.Party - bestModel.RolloutSplit.Party;
            Console.WriteLine(
                $"  regret    measured reference {bestRollout.Key} beats model's {bestModel.Key} by {gap:0.###}"
                + $" | direct {direct:0.###} dot {dot:0.###} party {party:0.###} unattributed {gap - direct - dot - party:0.###}");
        }

        // **判据不是"两边相等"。** 模型与教师必然有差（模型是本帧的截断估值，教师是完整续跑），
        // 这条命令的产出是可归因的差额，不是"零差异"。所以只在"读不出来"时退非零。
        for (var index = 0; index < rows.Count; index++)
        {
            if (!rows[index].IsReadable)
            {
                Console.Error.WriteLine(
                    $"siblings: {rows[index].Key} produced an unreadable number on this fixture"
                    + " -- that is a finding, not a crash.");
                return 1;
            }
        }

        // 战斗局面必须至少有一条候选的 DoT 段非零，否则这个夹具没在测它声称要测的东西。
        // 与 `eval reconcile` 同一条纪律：读数恒为零时先怀疑夹具，不要先去改模型。
        if (!coldStart)
        {
            var anyDot = false;
            for (var index = 0; index < rows.Count; index++)
                anyDot |= rows[index].Split.Dot > 0f;

            if (!anyDot)
            {
                Console.Error.WriteLine(
                    "siblings: no candidate produced a DoT segment on the engaged fixture"
                    + " -- the attribution is not being exercised.");
                return 1;
            }
        }

        return 0;
    }

    private static Row Build(
        BardPlanningKernel kernel,
        in PlannerState parent,
        in PlanAction action,
        ulong seed,
        long horizonMs,
        PlanAction[] buffer,
        PlanOracleLimits limits)
    {
        var key = BardFixture.KeyOf(action.ActionId);

        // ── ① 首步转移。 ──
        //
        // **区间终点必须是 `effectiveAtMs`，不是"父状态 + 6 秒"。**
        // 第一版用了固定 6 秒窗口，于是这一笔把 [生效时刻, 父状态 + 6 秒) 的 DoT 跳也算了进来，
        // 而续跑又从生效时刻重新开始算同一段——同一批跳被记了两遍，`teacher` 因此
        // 一度**低于** `rollout`。那是双重记账，不是策略差。
        if (!kernel.Apply(parent, action, out var afterAction, out var effectiveAtMs))
            return Row.Unreadable(key);

        var firstSplit = kernel.RewardSplitOfTransition(parent, action, parent.NowMs, effectiveAtMs);
        var firstValue = kernel.RewardOfTransition(parent, action, afterAction, parent.NowMs, effectiveAtMs);

        // ── ② 教师值：从首步之后起，这条世界线上的**最优续跑**，并沿轨迹逐段拆账。 ──
        //
        // 用 `ScenarioRandomSource` 而不是求积档：求积档算的是"期望上哪个好"，
        // 而这里要回答"在这条世界上哪个好"。混用会让配对差里混进"期望 vs 实现"的项。
        var source = new ScenarioRandomSource(seed);
        var plan = PlanOracle.Solve(kernel, afterAction, horizonMs, limits, buffer, source);
        // **教师值取 oracle 自己的账本，不取我的重放。**
        //
        // 第一版拿 `Accumulate` 重放出来的总数当 teacher，结果 24 行里每一行的
        // `regret` 都是负数——"贪心的续跑比最优还高"。那不是策略赢，是记账错：
        // 重放走的步与 oracle 走过的步不保证同一条（`AdvanceTo` 的默认实现会自己
        // 分段推进机会节点），于是两边末端状态不同、`HorizonScore` 尾巴也不同。
        // oracle 报的是 `CumulativeReward + HorizonScore + TerminalValue`，
        // 那才是它保证最优的那个量，就该拿它当 teacher。
        var teacherSplit = float.IsNaN(firstValue) || !plan.Reward.HasScore
            ? PlanRewardSplit.Unreadable
            : Accumulate(kernel, afterAction, plan.Steps.Span, horizonMs, source, limits, firstSplit);
        var teacher = float.IsNaN(firstValue) || !plan.Reward.HasScore
            ? float.NaN
            : firstValue + plan.Reward.CumulativeReward + plan.Reward.HorizonScore + plan.Reward.TerminalValue;
        var oracleAccumulated = plan.Reward.CumulativeReward;

        // ── ③ 模型值：问**模型自己**"从这个后继状态出发还值多少"，再加上首步那一发。 ──
        //
        // 问 `afterAction` 而不是父状态：问父状态得到的数对每个候选都一样——那不是读数，
        // 是一个常数。第一版就是这么写的，`model` 列 26 行全等于 278.048。
        var values = new BardValueEstimator(kernel, horizonMs - parent.NowMs, valueModel: null);
        var modelTail = values.EstimateReturnToGo(afterAction, horizonMs);
        var model = float.IsNaN(modelTail) || float.IsNaN(firstValue) ? float.NaN : firstValue + modelTail;

        // ── ④ 实际续跑收益：**照模型自己的策略真的走一遍**，同样逐段拆账。 ──
        //
        // 这一列是三列里唯一"不是估值"的数。教师与它的差就是"这条策略在这条世界上
        // 输给最优多少"——P2.2 要的那个可归因后悔值。
        var rolloutSplit = ReplayPolicy(kernel, afterAction, horizonMs, buffer, values, source, limits, firstSplit);
        var rollout = rolloutSplit.Total;

        return new Row(
            key,
            teacher,
            model,
            rollout,
            float.IsNaN(teacher) || float.IsNaN(rollout) ? float.NaN : teacher - rollout,
            teacherSplit,
            rolloutSplit,
            oracleAccumulated,
            float.IsNaN(teacherSplit.Total) || !plan.Reward.HasScore
                ? float.NaN
                : teacherSplit.Total - (firstValue + plan.Reward.CumulativeReward + plan.Reward.HorizonScore + plan.Reward.TerminalValue),
            plan.OracleStatistics);
    }

    /// <summary>
    /// 沿一条方案把每一段的三段拆账累起来，末端把 `HorizonScore` 记进 <c>Dot</c>。
    ///
    /// <para>
    /// 为什么要逐段累而不是拿 `plan.Reward` 的三个总数：<c>PlanRewardBreakdown</c>
    /// 只有 cumulative / horizon / terminal 三段，**没有 direct/dot/party**。
    /// 拆到那三段只有在每一段转移上做才说得清"这笔是打出来的还是跳出来的"，
    /// 事后反推只能猜。
    /// </para>
    /// <para>
    /// 末端的 `HorizonScore` 全是已挂 DoT 的剩余跳（<c>PassiveValueOver</c>），
    /// 所以整笔记进 <c>Dot</c> 是如实的，不是摊派。
    /// </para>
    /// </summary>
    private static PlanRewardSplit Accumulate(
        BardPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> steps,
        long horizonMs,
        IPlanRandomSource source,
        PlanOracleLimits limits,
        PlanRewardSplit seed)
    {
        var state = start;
        var direct = seed.Direct;
        var dot = seed.Dot;
        var party = seed.Party;

        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            PlanRewardSplit split;
            if (step.IsAdvance)
            {
                var advanced = kernel.AdvanceTo(state, step.AdvancedToMs, source, events: null);
                if (!advanced.IsValid)
                    return PlanRewardSplit.Unreadable;

                split = kernel.RewardSplitOfTransition(state, default, state.NowMs, advanced.NextState.NowMs);
                state = advanced.NextState;
            }
            else
            {
                if (!kernel.Apply(state, step.Action, source, out var next, out var effectiveAtMs))
                    return PlanRewardSplit.Unreadable;

                split = kernel.RewardSplitOfTransition(state, step.Action, state.NowMs, effectiveAtMs);
                state = next;
            }

            if (!split.IsKnown)
                return PlanRewardSplit.Unreadable;

            direct += split.Direct;
            dot += split.Dot;
            party += split.Party;
        }

        dot += kernel.HorizonScore(state, horizonMs);
        return new PlanRewardSplit(direct, dot, party);
    }

    /// <summary>
    /// **按模型自己的策略真的走一遍**，最多 <see cref="TeacherLimits"/> 允许的动作数，
    /// 返回累计收益 + 末端 <c>HorizonScore</c>。
    ///
    /// <para>
    /// <b>动作上限必须与教师相同。</b>第一版这里用的是 <c>PlanDeadlineSearch</c>（深度 90），
    /// 于是它走 52 步、累计 11 464，而教师只被授权 8 个动作、累计 2 000——
    /// 两列差的不是"策略好坏"，是"谁被允许多打几十发"。那种读数看起来像惊天差距，
    /// 其实只是在比较两个不同的授权额度。这正是 §1.4 登记的那类口径分歧。
    /// </para>
    /// <para>
    /// 每一步的选择口径就是生产的那一个：把每个候选的**首步收益 + 后继的闭式估值**加起来取最大。
    /// 等价于深度 1 的搜索，与 <c>BardPlannerBridge</c> 每帧真正做的事同构。
    /// </para>
    /// <para>
    /// **推进与动作都用教师那条世界线（<paramref name="source"/>）。** 第一版这里走的是求积档，
    /// 于是同一个局面在两条不同的随机相位上被比较，`rollout` 一度**高于** `teacher`——
    /// 一个"最优"输给"策略"，那不可能，只能是两边不在同一世界线。
    /// </para>
    /// </summary>
    private static PlanRewardSplit ReplayPolicy(
        BardPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        PlanAction[] buffer,
        BardValueEstimator values,
        IPlanRandomSource source,
        PlanOracleLimits limits,
        PlanRewardSplit seed)
    {
        var state = start;
        var direct = seed.Direct;
        var dot = seed.Dot;
        var party = seed.Party;
        // 续跑步数上限与教师**同一个额度**：给贪心更多步会让"它赢了"变成
        // "它多走了几步"，而 P2.2 要的是同一题上的策略差。
        var steps = limits.MaxActions;

        for (var step = 0; step < steps; step++)
        {
            if (state.NowMs >= horizonMs)
                break;

            var count = kernel.CandidateActions(state, buffer, out _);
            if (count <= 0)
                break;

            var found = false;
            var bestScore = float.NegativeInfinity;
            var bestAction = default(PlanAction);
            var bestNext = state;
            var bestEffective = PlannerClock.UnknownMs;

            for (var index = 0; index < count; index++)
            {
                var candidate = buffer[index];

                // 等待与动作走同一条转移入口：`Apply` 拒掉等待，所以等它前面单独判。
                PlannerState next;
                long effectiveAtMs;
                if (candidate.IsWait)
                {
                    var waitUntil = Math.Min(candidate.WaitUntilMs, horizonMs);
                    if (waitUntil <= state.NowMs)
                        continue;

                    var advanced = kernel.AdvanceTo(state, waitUntil, source, events: null);
                    if (!advanced.IsValid)
                        continue;

                    next = advanced.NextState;
                    effectiveAtMs = waitUntil;
                }
                else
                {
                    if (!kernel.Apply(state, candidate, source, out next, out effectiveAtMs))
                        continue;
                }

                var immediate = kernel.RewardOfTransition(state, candidate, next, state.NowMs, effectiveAtMs);
                var tail = values.EstimateReturnToGo(next, horizonMs);
                if (float.IsNaN(immediate) || float.IsNaN(tail))
                    continue;

                var score = immediate + tail;
                if (score <= bestScore)
                    continue;

                bestScore = score;
                bestAction = candidate;
                bestNext = next;
                bestEffective = effectiveAtMs;
                found = true;
            }

            if (!found)
                break;

            var split = kernel.RewardSplitOfTransition(state, bestAction, state.NowMs, bestEffective);
            if (!split.IsKnown)
                return PlanRewardSplit.Unreadable;

            direct += split.Direct;
            dot += split.Dot;
            party += split.Party;
            state = bestNext;
        }

        dot += kernel.HorizonScore(state, horizonMs);
        return new PlanRewardSplit(direct, dot, party);
    }

    /// <summary>一行读数。字段名对齐 P2.1 要求的四列。</summary>
    private readonly record struct Row(
        string Key,
        float TeacherValue,
        float ModelValue,
        float RolloutValue,
        float TailValue,
        PlanRewardSplit Split,
        PlanRewardSplit RolloutSplit,
        float OracleAccumulated,
        float ReplayGap,
        PlanOracleStatistics OracleStatistics)
    {
        internal bool IsReadable =>
            !float.IsNaN(TeacherValue) && !float.IsNaN(ModelValue) && Split.IsKnown;

        internal static Row Unreadable(string key) =>
            new(key, float.NaN, float.NaN, float.NaN, float.NaN, PlanRewardSplit.Unreadable, PlanRewardSplit.Unreadable, float.NaN, float.NaN, default);
    }
}
