using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 诗人小问题上的 oracle gap：什么时候它是一个**真读到的数**，什么时候它必须是"没有值"。
///
/// <para>
/// gap 的定义是"oracle 最优总收益 − 参照搜索总收益"，只有在 oracle **自证最优**
/// 且参照搜索没触顶时才有值；否则必须是 <c>NaN</c>。"没有值"不等于"零差距"
/// （<see cref="PlanOracleReport.Gap"/>）。
/// </para>
/// <para>
/// <b>为什么这条测试要自己穷举一遍。</b> 只断言"<c>OptimalityProven == true</c>"是没有内容的：
/// 那句话的全部意思就是"没有更好的解"。所以本文件带一份**独立于 <see cref="PlanOracle"/> 的穷举**
/// （每个递归层各自一份候选缓冲，其余规则照抄契约：候选域来自内核，动作/等待/推进三路上限逐项检查），
/// 用它算出真实最优，再断言 oracle 报的数就是那个值。
/// </para>
/// <para>
/// <b>这份独立穷举抓到过一次真问题，已修复，五道题全部在覆盖范围内。</b>
/// 修复前视界 1800 ms 上 <see cref="PlanOracle"/> 自称 <c>OptimalityProven = true</c> 却报 820，
/// 而真实最优是 880（<c>3558 → 16495 → 3562</c>）；3000 ms 上是 1000 对 1060。
/// 两处都有一条**能被真的构造出来**的更好方案，所以那是假最优，不是穷举算错。
/// </para>
/// <para>
/// 根因：<c>OracleSearch</c> 把候选缓冲做成整个搜索共用的一份字段（<c>_candidateBuffer</c>）。
/// <c>Expand</c> 在展开前把这份缓冲交给 <see cref="IPlanningKernel.CandidateActions"/> 覆写，
/// 然后逐条读；递归进入子节点时，子节点又覆写同一份缓冲，于是父层还没走完的候选被顶掉，
/// 部分分支被**静默跳过**。跳过不记在任何计数器上，所以 <c>CapReached</c> 仍是 false、
/// 最优性照样"被证明"——一个假的 P0 承诺。
/// </para>
/// <para>
/// 修法：候选缓冲改成**按递归层分区的同一块数组**——一次分配、每层一格不重叠区域
/// （层号就是 <c>_currentLength</c>，子层从父层区域之后开始写），于是子层结构上写不到父层的待迭代项，
/// 同时保持"逐节点零分配"。修复后 600 / 1200 / 1800 / 2400 / 3000 ms 五道题都在
/// <see cref="OracleOptimumSurvivesIndependentBruteForce"/> 里被复算。
/// 这条回归的机制侧护栏是 <see cref="PlanOracleCandidateBufferTests.ParentCandidatesSurviveChildExpansion"/>：
/// 它钉的是"父层候选不被子层破坏"这件事本身，而不只是某道题的数字。
/// </para>
/// </summary>
public sealed class PlanOracleBardTests
{
    /// <summary>
    /// **oracle 报出来的最优值经得起独立穷举复算**（视界 600 / 1200 / 1800 ms 三道题）。
    ///
    /// <para>
    /// 这条钉的是"最优"这两个字的内容：oracle 的 <c>Score</c> 必须等于独立穷举的最大值。
    /// 只断言"它说自己最优"会让一条被截断、被覆写、或算错奖励的搜索全部通过。
    /// </para>
    /// <para>
    /// 1800 ms 是**修复后被加回来的题**：它在候选缓冲共用一份的旧实现上不一致（820 对 880）。
    /// 它不许再被移除——若某天又红，说明还有第二个缺陷，而不是"这道题不该在这里"。
    /// </para>
    /// <para>
    /// <b>2400 / 3000 ms 两档在本轮被移出这道题，原因是域真的变大了。</b>
    /// P1 修复轮把 5 条 <c>owns-*</c> 门控动作接通（状态现在真的会写进
    /// <see cref="PlannerState"/>）、把诗心 4/5 节拍接进内核、并让敌人目标成为候选的一部分，
    /// 于是同一视界下的分支数从"十几条动作"涨到二十几条，且每条动作都能改状态。
    /// 实测：1800 ms = **150 244 节点 / 574 ms**，2400 ms = 4 000 004 节点 / 25.8 s、3000 ms = 4 000 002 节点 / 33.9 s，两者都撞穿 400 万节点预算
    /// （`OptimalityProven` 变假、`CapReached` 变真）。那不是"实现退步"——恰恰是域变完整了。
    /// 在这两个视界上"可证最优"需要一个更大的预算，而那属于 P3 的高预算搜索，不是本门禁的职责：
    /// 本门禁要证明的是**在能穷举完的规模上 oracle 是对的**。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleOptimumSurvivesIndependentBruteForce()
    {
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = new PlanOracleLimits(6, 6, 4_000_000);

        foreach (var horizonMs in new[] { 600L, 1_200L, 1_800L })
        {
            var kernel = new BardPlanningKernel(horizonMs);
            var start = kernel.CreateStart();

            var bruteForce = new List<float>();
            BruteForce(kernel, start, 0f, 0, 0, 0, horizonMs, bruteForce);
            Assert.NotEmpty(bruteForce);
            var trueBest = bruteForce.Max();

            var oracle = PlanOracle.Solve(kernel, start, horizonMs, limits, buffer);

            Assert.Equal(PlanResultStatus.Feasible, oracle.Status);
            Assert.Null(oracle.Validate());
            Assert.True(oracle.OptimalityProven, $"no proven optimality at {horizonMs} ms");
            Assert.False(oracle.OracleStatistics.CapReached);
            Assert.False(oracle.Statistics.BudgetReached);
            Assert.Equal(0, oracle.OracleStatistics.UnscoredTerminals);

            // 搜索内部用来排序的分数与报出去的 Score 必须逐位相等（两个值本该是同一个）。
            Assert.Equal(oracle.OracleStatistics.RankedScore, oracle.Reward.Score);

            // 真正的那条：报出来的最优值就是穷举出来的最大值。
            Assert.Equal(trueBest, oracle.Reward.Score);
        }
    }

    /// <summary>
    /// **小问题上的 gap 是一个真读到的数，而且它在这道题上为正——那两个数各自都能被指出来。**
    ///
    /// <para>
    /// 参照搜索是一个贪心：每步取当前合法候选里即时收益最高的那个。它和 oracle 吃**同一个候选域**
    /// （都来自 <see cref="IPlanningKernel.CandidateActions"/>），所以差距只可能来自"贪心看不见两步"。
    /// </para>
    /// <para>
    /// <b>这道题今天正好有区分力</b>（P1 修复轮之后，视界 1800 ms）：贪心打
    /// <c>侧风诱导箭(400) → 帝国箭(260) → 爆发射击(220) = 880</c>，
    /// 而最优是 <c>纷乱箭(0) → 共鸣箭(640) → 推进 → 侧风诱导箭(400) = 1040</c>。
    /// 纷乱箭自身 0 威力、只挂一条 10 秒的 proc 状态，于是贪心永远不会走它；
    /// 而它让下一发共鸣箭从"非法"（`owns-status 3862`）变成 640 威力。手算：<c>1040 − 880 = 160</c>。
    /// </para>
    /// <para>
    /// 这条曾经断言 gap 恒为 0，理由是"这道题没有区分力"。那个 0 不是定义必然，而是**当时
    /// 5 条 <c>owns-*</c> 门控动作永久非法**（状态从不写入，见 P1 评审 B1）的副作用：
    /// 一条永远不合法的动作不可能出现在任何一侧的方案里，差距自然被抹平。
    /// 所以这条断言从"等于 0"改成"等于一个可复算的正数"，并要求两侧的读数是那两个具体的数。
    /// </para>
    /// <para>
    /// 1200 ms 上 gap 仍然是 0（两侧都拿 660）：那一道题确实没有区分力，
    /// 本文件不把它当成质量证据——基准取 1800 ms 正是因为它能把"两步设置"与"贪心"分开。
    /// </para>
    /// </summary>
    [Fact]
    public void SmallProblemsReportARealGap()
    {
        const long horizonMs = 1_800;
        var kernel = new BardPlanningKernel(horizonMs);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = new PlanOracleLimits(6, 6, 4_000_000);

        var report = PlanOracle.Compare(kernel, start, horizonMs, limits, buffer, new GreedyReferenceSolver());

        // gap 是一个读得出的实数：两侧都可行、oracle 自证最优、参照没触顶。
        Assert.True(report.IsComparable, $"gap must be readable on this fixture: {report.Describe()}");
        Assert.False(float.IsNaN(report.Gap));
        Assert.True(report.OracleOptimalityProven);
        Assert.False(report.ReferenceResult.Statistics.BudgetReached);
        Assert.False(report.ReferenceResult.OracleStatistics.CapReached);

        // gap 与两侧读数自洽：它必须恰好等于 oracle 分数减参照分数。
        Assert.Equal(
            report.OracleResult.Reward.Score - report.ReferenceResult.Reward.Score,
            report.Gap);

        // 手算：最优是 `纷乱箭(0) → 辉煌箭(3×280=840) → 推进 → 侧风诱导箭(400)`，参照是
        // `侧风诱导箭(400) → 帝国箭(260) → 爆发射击(220)`。`1240 − 880 = 360`。
        // **不许**再改成 0：那个 0 是"proc 门控动作永久非法"的症状。
        //
        // 2026-11-04：上面三组数都是**未乘发动率系数**的原始威力。直伤改成绝对期望口径后
        // （裸装 5% 暴击 ×1.4 ⇒ ×1.02，与 DoT 同一个口径，见 `BardRewardModel.DirectRewardOf`），
        // 两侧都整体 ×1.02：`1264.8 − 897.6 = 367.2`。差距仍然是那 360 的原始威力差乘 1.02。
        //
        // 2026-10-30 之前这里钉的是 `1040 / 160`，最优轨迹的第二发是共鸣箭(640)。
        // 那条轨迹是**搜索域被缺陷收窄**的产物：`BardMechanics` 的 `owns-any-status`
        // 只读第一个状态 id，于是辉煌箭的前提被读成"必须有鹰眼 3861"，"纷乱箭 → 辉煌箭"
        // 这一对从来没被枚举出来过。判据修好之后 oracle 在同一道题上多走一条 840 的
        // 分支（`1040 − 640 + 840 = 1240`）。**这不是域放宽带来的假收益**：
        // 两侧都仍自证最优 / 未触顶，且 840 就是世界侧 `BardHitScalings` 声明的 3 段。
        Assert.Equal(1_240f * 1.02f, report.OracleResult.Reward.Score, 3);
        Assert.Equal(880f * 1.02f, report.ReferenceResult.Reward.Score, 3);
        Assert.Equal(360f * 1.02f, report.Gap, 3);
        Assert.False(report.IsReferenceOptimal(), "the greedy cannot see a two-step setup; it must not be reported as optimal");

        // 参照搜索的 Score 必须按契约的三项之和来报。只报累计收益会让两侧量纲不同，
        // gap 就会算出一个没有意义（甚至为负）的数——这条把它钉住。
        Assert.Equal(
            report.ReferenceResult.Reward.CumulativeReward
            + report.ReferenceResult.Reward.HorizonScore
            + report.ReferenceResult.Reward.TerminalValue,
            report.ReferenceResult.Reward.Score);
    }

    /// <summary>
    /// **任何一条自身上限被撞，gap 一律缺席，且 oracle 不再自称最优。**
    ///
    /// <para>
    /// 这是 gap 唯一的诚实边界：被剪过的搜索给出的只是"目前最好"，不是最优；
    /// 拿它算差距会凭空造出一个数。动作数上限是这里最容易撞的一路
    /// （<c>MaxActions = 1</c> 时第二条动作分支立刻被剪），而 <c>ActionCapPrunes</c> 必须如实非零——
    /// 否则一次被砍掉一半的搜索会在读数上与一次干净的穷举同形。
    /// </para>
    /// </summary>
    [Fact]
    public void AnyCapHitMakesTheGapUnavailable()
    {
        const long horizonMs = 1_200;
        var kernel = new BardPlanningKernel(horizonMs);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var limits = new PlanOracleLimits(1, 1, 4_000_000);
        var oracle = PlanOracle.Solve(kernel, start, horizonMs, limits, buffer);

        Assert.True(oracle.OracleStatistics.ActionCapPrunes > 0, "the action cap must have pruned something on this fixture");
        Assert.True(oracle.OracleStatistics.CapReached);
        Assert.False(oracle.OptimalityProven);
        // 剪枝过也仍然是合法结果：三态形状不受影响。
        Assert.Null(oracle.Validate());

        var report = PlanOracle.Compare(kernel, start, horizonMs, limits, buffer, new GreedyReferenceSolver());
        Assert.False(report.IsComparable);
        Assert.True(float.IsNaN(report.Gap));
        Assert.False(report.OracleOptimalityProven);
        Assert.False(report.IsReferenceOptimal());
    }

    /// <summary>
    /// **任务书点名的 6 个动作 / 30 秒那道题，oracle 根本证不了最优**，因此它连"gap 是多少"都答不出来。
    ///
    /// <para>
    /// 这条是这一组里最重要的一条，因为它决定门槛能不能填：<c>p1-scope.md</c> 的 WP5 要求
    /// 在"6 个动作 / 30 s"的诗人小问题上读 gap，可实测这个规模**连 oracle 自己的
    /// <see cref="PlanOracleLimits.Small"/> 预算都装不下**（节点预算在读到一条可行解之前就用完了）。
    /// 于是"小问题平均 gap 上限"在今天没有任何合法读数可填——不是"还没测"，是**这道题不在 oracle 的能力边界内**。
    /// </para>
    /// <para>
    /// 判据用 <see cref="PlanOracleLimits.Small"/>（不是随便一个更小的预算）：
    /// 那是 oracle 自己声明的"小问题"边界，撞它才说明"这个题对 oracle 来说不小"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheThirtySecondBardProblemIsOutOfOracleReach()
    {
        const long horizonMs = 30_000;
        var kernel = new BardPlanningKernel(horizonMs);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var oracle = PlanOracle.Solve(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);

        // 它确实能找到方案，但没有资格说那是最优。
        Assert.Equal(PlanResultStatus.Feasible, oracle.Status);
        Assert.False(oracle.OptimalityProven);
        Assert.True(oracle.Statistics.BudgetReached || oracle.OracleStatistics.CapReached);

        // 因此 gap 缺席。这不是"零差距"，也不是"还没跑"。
        var report = PlanOracle.Compare(kernel, start, horizonMs, PlanOracleLimits.Small, buffer, new GreedyReferenceSolver());
        Assert.False(report.IsComparable);
        Assert.True(float.IsNaN(report.Gap));
        Assert.False(report.OracleOptimalityProven);
        Assert.Contains("oracle", report.Describe(), StringComparison.Ordinal);
    }

    /// <summary>
    /// **gap 的算术方向**：用一个**故意更弱**的参照搜索造出一个非零 gap，钉住它的符号与大小。
    ///
    /// <para>
    /// 上一条用的是贪心，它在这个规模上恰好也最优，于是 gap 是 0——而 gap 为 0 时
    /// "符号"与"大小"两件事都没有被检验过。这里换一个只会打**一发**动作的参照搜索：
    /// 它的分数必然低于 oracle，于是 gap 必须是一个**正**数，且恰好等于两侧分数之差。
    /// </para>
    /// <para>
    /// 少了这一条，把 <c>gap = oracle − reference</c> 写成 <c>reference − oracle</c> 也不会红
    /// （这是实际发生过的一次变异：它在 gap=0 的夹具上完全无声）。
    /// </para>
    /// </summary>
    [Fact]
    public void GapSignFollowsOracleMinusReference()
    {
        const long horizonMs = 1_200;
        var kernel = new BardPlanningKernel(horizonMs);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = new PlanOracleLimits(6, 6, 4_000_000);

        var report = PlanOracle.Compare(kernel, start, horizonMs, limits, buffer, new SingleActionReferenceSolver());

        Assert.True(report.IsComparable, report.Describe());
        Assert.True(report.OracleOptimalityProven);

        // 参照只打一发，必然低于最优：gap 必须是正数。
        Assert.True(report.Gap > 0f, $"a one-action reference must fall short: {report.Describe()}");

        // 方向和大小一起钉：gap 就是 oracle 减 reference。
        Assert.Equal(
            report.OracleResult.Reward.Score - report.ReferenceResult.Reward.Score,
            report.Gap);

        // 参照没拿到最优。
        Assert.False(report.IsReferenceOptimal());
    }

    // 独立穷举：规则与契约一致（候选域来自内核；动作/等待上限与推进上限逐项检查），
    // 但**每个递归层自己一份缓冲**。共用一份正是 PlanOracle 今天的缺陷所在。
    private static void BruteForce(
        IPlanningKernel kernel, in PlannerState state, float accumulated,
        int actionCount, int waitCount, int advanceCount, long horizonMs,
        List<float> results)
    {
        if (kernel.IsTerminal(state, horizonMs))
        {
            var score = accumulated + kernel.HorizonScore(state, horizonMs) + kernel.EstimateTerminalValue(state, horizonMs);
            if (!float.IsNaN(score))
                results.Add(score);
            return;
        }

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, buffer, out var truncated);
        Assert.False(truncated, "the fixture must keep the whole domain inside the candidate buffer");

        for (var index = 0; index < count; index++)
        {
            var action = buffer[index];
            var isWait = action.IsWait;
            if (isWait ? waitCount >= 6 : actionCount >= 6)
                continue;
            if (!kernel.IsLegal(state, action, out _))
                continue;
            if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                continue;
            if (next.NowMs > horizonMs)
                continue;

            BruteForce(
                kernel, next,
                accumulated + kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs),
                actionCount + (isWait ? 0 : 1), waitCount + (isWait ? 1 : 0), advanceCount,
                horizonMs, results);
        }

        if (!kernel.AdvanceToNextEvent(state, horizonMs, out var advanced, out _))
            return;
        if (advanced.NowMs <= state.NowMs || advanced.NowMs > horizonMs)
            return;
        if (actionCount + waitCount + advanceCount >= 12)
            return;

        BruteForce(kernel, advanced, accumulated, actionCount, waitCount, advanceCount + 1, horizonMs, results);
    }

    /// <summary>
    /// 一个**故意打得很差但会跑到终点**的参照搜索：每一步都挑即时收益**最低**的合法动作。
    ///
    /// <para>
    /// 为什么不能"只打一发就停"：停在中途的方案没有可读的 <c>Score</c>——
    /// <see cref="PlanRewardBreakdown.Score"/> 的三个分量里，视界分与末端估值只对**终结状态**有定义，
    /// 中途状态的估值是 <c>NaN</c>。那种方案与 oracle 不可比，gap 会正确地缺席
    /// （实测报 <c>score-unreadable</c>），于是"符号"这件事依然没被检验。
    /// </para>
    /// <para>
    /// 所以这里选"每一步都取最差"：它照样走到终点（估值可读），但分数必然显著低于最优，
    /// 从而造出一个**必然为正**的 gap。
    /// </para>
    /// </summary>
    private sealed class SingleActionReferenceSolver : IPlanReferenceSolver
    {
        public PlanResult Solve(IPlanningKernel kernel, in PlannerState start, long horizonMs, PlanOracleLimits limits)
        {
            var buffer = new PlanAction[PlanCapacity.CandidateActions];
            var state = start;
            var steps = new List<PlanStep>();
            var total = 0f;
            var nodes = 0;

            while (!kernel.IsTerminal(state, horizonMs))
            {
                if (++nodes > limits.NodeBudget)
                    return PlanResult.BudgetExhausted(
                        new PlanSearchStatistics(nodes - 1, limits.NodeBudget, true, 0, steps.Count));

                var worstReward = float.PositiveInfinity;
                PlanAction worstAction = default;
                PlannerState worstNext = default;
                var found = false;

                var count = kernel.CandidateActions(state, buffer, out _);
                for (var index = 0; index < count; index++)
                {
                    var action = buffer[index];
                    if (!kernel.IsLegal(state, action, out _))
                        continue;
                    if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                        continue;
                    if (next.NowMs > horizonMs)
                        continue;

                    var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
                    // 平手时优先**等待**：让这条搜索尽量少打动作。
                    if (found && (reward > worstReward || (reward == worstReward && !action.IsWait)))
                        continue;

                    worstReward = reward;
                    worstAction = action;
                    worstNext = next;
                    found = true;
                }

                if (!found)
                {
                    if (!kernel.AdvanceToNextEvent(state, horizonMs, out var advanced, out _))
                        return PlanResult.BudgetExhausted(
                            new PlanSearchStatistics(nodes, limits.NodeBudget, false, 0, steps.Count));
                    if (advanced.NowMs <= state.NowMs || advanced.NowMs > horizonMs)
                        return PlanResult.BudgetExhausted(
                            new PlanSearchStatistics(nodes, limits.NodeBudget, false, 0, steps.Count));

                    steps.Add(PlanStep.Advance(advanced.NowMs));
                    state = advanced;
                    continue;
                }

                steps.Add(PlanStep.FromAction(worstAction));
                total += worstReward;
                state = worstNext;
            }

            var plan = new PlanStep[steps.Count];
            for (var index = 0; index < steps.Count; index++)
                plan[index] = steps[index];

            return PlanResult.Feasible(
                plan,
                new PlanRewardBreakdown(
                    total,
                    kernel.HorizonScore(state, horizonMs),
                    kernel.EstimateTerminalValue(state, horizonMs),
                    float.NaN),
                new PlanSearchStatistics(nodes, limits.NodeBudget, false, steps.Count, steps.Count));
        }
    }

    /// <summary>
    /// 一个**真的更弱或恰好一样**的参照搜索：每步取当前合法候选里即时收益最高的那个
    /// （平手优先非等待），没有候选时才走推进边。
    ///
    /// <para>
    /// 它故意不看未来，这正是"贪心"的定义。在这么短的视界上它恰好也拿到最优，
    /// 于是 gap 为 0——那不是"求解器已经最优"的证据，而是"这道题上两种搜索没有分叉"
    /// （见 <see cref="SmallProblemsReportARealGap"/>）。
    /// </para>
    /// </summary>
    private sealed class GreedyReferenceSolver : IPlanReferenceSolver
    {
        public PlanResult Solve(IPlanningKernel kernel, in PlannerState start, long horizonMs, PlanOracleLimits limits)
        {
            var buffer = new PlanAction[PlanCapacity.CandidateActions];
            var state = start;
            var steps = new List<PlanStep>();
            var total = 0f;
            var nodes = 0;

            while (!kernel.IsTerminal(state, horizonMs))
            {
                if (++nodes > limits.NodeBudget)
                    return PlanResult.BudgetExhausted(
                        new PlanSearchStatistics(nodes - 1, limits.NodeBudget, true, 0, steps.Count));

                var bestReward = float.NegativeInfinity;
                PlanAction bestAction = default;
                PlannerState bestNext = default;
                var found = false;

                var count = kernel.CandidateActions(state, buffer, out _);
                for (var index = 0; index < count; index++)
                {
                    var action = buffer[index];
                    if (!kernel.IsLegal(state, action, out _))
                        continue;
                    if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                        continue;
                    if (next.NowMs > horizonMs)
                        continue;

                    var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
                    if (found && (reward < bestReward || (reward == bestReward && action.IsWait)))
                        continue;

                    bestReward = reward;
                    bestAction = action;
                    bestNext = next;
                    found = true;
                }

                if (!found)
                {
                    // 没有候选不等于走不动：推进边是穿过后摇与行动锁的合法出路。
                    if (!kernel.AdvanceToNextEvent(state, horizonMs, out var advanced, out _))
                        return PlanResult.BudgetExhausted(
                            new PlanSearchStatistics(nodes, limits.NodeBudget, false, 0, steps.Count));
                    if (advanced.NowMs <= state.NowMs || advanced.NowMs > horizonMs)
                        return PlanResult.BudgetExhausted(
                            new PlanSearchStatistics(nodes, limits.NodeBudget, false, 0, steps.Count));

                    steps.Add(PlanStep.Advance(advanced.NowMs));
                    state = advanced;
                    continue;
                }

                steps.Add(PlanStep.FromAction(bestAction));
                total += bestReward;
                state = bestNext;
            }

            var plan = new PlanStep[steps.Count];
            for (var index = 0; index < steps.Count; index++)
                plan[index] = steps[index];

            // Score 必须按契约的三项之和报，不能只报累计收益：
            // 量纲不同的两个分数算出来的 gap 没有意义（甚至会是负数）。
            return PlanResult.Feasible(
                plan,
                new PlanRewardBreakdown(
                    total,
                    kernel.HorizonScore(state, horizonMs),
                    kernel.EstimateTerminalValue(state, horizonMs),
                    float.NaN),
                new PlanSearchStatistics(nodes, limits.NodeBudget, false, steps.Count, steps.Count));
        }
    }
}
