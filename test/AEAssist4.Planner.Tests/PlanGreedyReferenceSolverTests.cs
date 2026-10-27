using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **生产级参照求解器**：`PlanOracle.Compare` 的 gap 分母第一次在 `src/` 里有实现。
///
/// <para>
/// P2 结束时，全仓的 <see cref="IPlanReferenceSolver"/> 实现**只在测试里**
/// （`SingleActionReferenceSolver` / `GreedyReferenceSolver` / `SingleActionSolver` /
/// `GreedyPairSolver`）。于是 `PlanOracle.Compare` 这条对账在生产上从未跑过——
/// 而契约恰恰要求"只说 oracle 找到最优没有信息，必须有一个实际会被部署的求解器与它对比"。
/// </para>
/// <para>
/// 这一组钉三件事：① 它能跑出可行解；② 它**永不报 `Infeasible`**（三态纪律）；
/// ③ 与 oracle 对比能得到一个**可读的 gap**（不是 NaN）。
/// </para>
/// </summary>
public sealed class PlanGreedyReferenceSolverTests
{
    /// <summary>
    /// **能在一个真问题上给出可行解，且三态自洽。**
    ///
    /// <para>
    /// 判据用 <see cref="PlanResult.Validate"/>：它检查三态互斥与字段齐备，
    /// 是契约里唯一的三态自检入口。只看 `Status == Feasible` 不够——
    /// 一个 `Feasible` 但 reward 是 `NaN` 的结果同样不可用。
    /// </para>
    /// </summary>
    [Fact]
    public void ItFindsAFeasiblePlanWithSelfConsistentTriState()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 10_000);
        var start = kernel.CreateStart();

        var result = PlanGreedyReferenceSolver.Instance.Solve(
            kernel, start, 10_000, PlanOracleLimits.Small);

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.True(result.Reward.HasScore);
        Assert.True(result.Reward.Score > 0f);
        Assert.NotEmpty(result.Steps.ToArray());
        // 三态自检：契约里唯一的入口。
        Assert.Null(result.Validate());
        // 参照求解器**从不**自称最优。
        Assert.False(result.OptimalityProven);
    }

    /// <summary>
    /// **预算耗尽时返回 `BudgetExhaustedWithoutFeasible`，绝不返回 `Infeasible`。**
    ///
    /// <para>
    /// 这是三态纪律里最容易写错的一条：`IPlanReferenceSolver` 的文档明写
    /// "找不到解时返回 `BudgetExhaustedWithoutFeasible`，不许报 `Infeasible`
    /// ——那是 oracle 才有的资格"。一个"搜累了就说不可行"的实现会让 gap 分母变成零，
    /// 而读数上看起来只是"参照点很差"。
    /// </para>
    /// <para>
    /// 构造：把节点预算压到极小（1），任何多动作问题都会撞上限。
    /// </para>
    /// </summary>
    [Fact]
    public void ItNeverClaimsInfeasibilityWhenItRunsOutOfBudget()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 10_000);
        var start = kernel.CreateStart();

        // 预算 1 个节点：第一轮枚举就会超。
        var tiny = PlanOracleLimits.Small with { NodeBudget = 1 };
        var result = PlanGreedyReferenceSolver.Instance.Solve(kernel, start, 10_000, tiny);

        Assert.NotEqual(PlanResultStatus.Infeasible, result.Status);
        // 而且它必须**如实**说自己触顶了（否则 gap 会拿一个"没搜完"的结果当分母）。
        Assert.True(result.Statistics.BudgetReached);
        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, result.Status);
    }

    /// <summary>
    /// **与 oracle 对比能得到可读的 gap**——这是 P3 第 2 项（短时域对账）的最小闭环。
    ///
    /// <para>
    /// 判据：gap 是**有限数**且 **≥ 0**。前者说明两侧都可比（oracle 自证最优、
    /// 参照侧可行且没触顶），后者说明参照求解器没有"比最优还好"——
    /// 那只会发生在口径不一致（例如两边用了不同的奖励区间）时，
    /// 而那种 bug 在读数上看起来像"我们的搜索超越了理论最优"。
    /// </para>
    /// <para>
    /// 用带时间窗的问题：贪心看不见未来 ⇒ gap 应该**大于 0**，那正好验证
    /// "参照点确实更弱"。若 gap 恒为 0，说明参照求解器偷偷用了 oracle 的信息。
    /// </para>
    /// </summary>
    [Fact]
    public void TheGapAgainstTheOracleIsReadableAndNonNegative()
    {
        // 动作 2 在 [2500, 5000) 有 3 倍窗口：贪心只看当期收益，会挑错。
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec
                {
                    ActionId = 2,
                    Potency = 100f,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 7_500);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var report = PlanOracle.Compare(
            kernel,
            kernel.CreateStart(),
            7_500,
            PlanOracleLimits.Small,
            buffer,
            PlanGreedyReferenceSolver.Instance);

        Assert.False(float.IsNaN(report.Gap), "the gap must be comparable: both sides need a proven-optimal, non-truncated result");
        Assert.True(report.Gap >= 0f, $"the reference solver must never beat the proven optimum, got {report.Gap}");
    }
    /// <summary>
    /// **参照求解器必须真的走多步**（P3 评审的 blocker #1 的回归网）。
    ///
    /// <para>
    /// 循环守卫原来写的是 `bestToMs <= bestFromMs`，而 `bestToMs = effectiveAtMs`——
    /// 瞬发动作下它**等于** `state.NowMs` ⇒ 守卫第一步之后永远成立，贪心只走一步就退出。
    /// 实测 `steps=1 score=100`，而 oracle `steps=7 score=600`。
    /// </para>
    /// <para>
    /// **后果不是"参照点弱一点"**：P3 引用的每一个 gap 都量错了对象——
    /// 我以为是"贪心看不见窗口"，实际是"贪心只走了一步"。
    /// </para>
    /// <para>
    /// 判据用**步数 > 1 且收益低于 oracle**：只断言步数会被"走很多等待"的实现骗过，
    /// 只断言收益会被"碰巧算对"骗过。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReferenceSolverWalksMoreThanOneStep()
    {
        // **带时间窗的域**：动作 2 在 [2500, 5000) 有 3 倍加成。贪心只看当期收益，
        // 会先把三发填充打掉、错过窗口——那是它"确实更弱"的唯一可观测形态。
        // 单动作域里贪心本来就能达到最优（它别无选择），用它验"更弱"是错的断言。
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec
                {
                    ActionId = 2,
                    Potency = 100f,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 20_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var reference = PlanGreedyReferenceSolver.Instance.Solve(
            kernel, start, 20_000, PlanOracleLimits.Small);
        var oracle = PlanOracle.Solve(kernel, start, 20_000, PlanOracleLimits.Small, buffer);

        Assert.Equal(PlanResultStatus.Feasible, reference.Status);
        Assert.Equal(PlanResultStatus.Feasible, oracle.Status);

        // **核心判据只有一句：贪心必须走过第一步。**
        //
        // 我一开始还想断言"贪心更弱"，但那个断言在小域上**本来就该是假的**：
        // 动作少的域里贪心别无选择，它会达到最优。用"更弱"当判据是错的——
        // 它要么在某个夹具上假红，要么逼我去造一个刻意让贪心输的夹具（那才是自欺）。
        // "贪心会不会更弱"由 `TheGapAgainstTheOracleIsReadableAndNonNegative` 与
        // `PlanReconcilerTests` 的分布来回答，不在这里。
        Assert.True(
            reference.Steps.Length > 1,
            $"the greedy reference must walk past its first step, got {reference.Steps.Length} step(s)");
        Assert.True(
            reference.Reward.Score <= oracle.Reward.Score,
            $"the reference must never beat the proven optimum, got {reference.Reward.Score} vs {oracle.Reward.Score}");
    }

    /// <summary>
    /// **参照解不得越过视界**（P3 评审 blocker #3 的回归网）。
    ///
    /// <para>
    /// oracle 有 `if (nextState.NowMs > _horizonMs) continue;`，参照求解器原来**没有**。
    /// 于是它能在视界之外多打一发 ⇒ 分数超过自证最优 ⇒ **负 gap**，
    /// 而负 gap 在读数上看起来像"我们的搜索超越了理论最优"。
    /// </para>
    /// <para>
    /// 夹具刻意做成"下一步必然越界"：起点 24 500、视界 25 000、GCD 2 500。
    /// 判据两侧：参照解的每一步都落在视界内，且 `ReferenceBeatsOracle` 为 0。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReferenceSolverNeverStepsPastTheHorizon()
    {
        const long horizonMs = 25_000;
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: horizonMs);
        var start = kernel.CreateStart();
        start.AdvanceTo(24_500);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var reference = PlanGreedyReferenceSolver.Instance.Solve(
            kernel, start, horizonMs, PlanOracleLimits.Small);

        if (reference.Status == PlanResultStatus.Feasible)
        {
            // 重放它，检查末端时刻没有越过视界。
            var state = start;
            foreach (var step in reference.Steps.ToArray())
            {
                if (step.IsAdvance)
                {
                    state.AdvanceTo(step.AdvancedToMs);
                    continue;
                }

                Assert.True(
                    kernel.Apply(state, step.Action, out var next, out _),
                    "every step of a feasible reference plan must apply");
                state = next;
            }

            Assert.True(
                state.NowMs <= horizonMs,
                $"the reference plan ended at {state.NowMs}, past the horizon {horizonMs}");
        }

        // 而对比结果里参照解不得超过自证最优。
        var report = PlanOracle.Compare(
            kernel, start, horizonMs, PlanOracleLimits.Small, buffer, PlanGreedyReferenceSolver.Instance);
        Assert.False(report.Gap < 0f, $"the reference must never beat the proven optimum, got gap {report.Gap}");
    }
    /// <summary>
    /// **真实域上不得返回"自己都不认"的结果**（P3 评审 must-fix D 的回归网）。
    ///
    /// <para>
    /// 诗人在非末端状态上 `HorizonScore`/`EstimateTerminalValue` 返回 `NaN`
    /// （精确 V 要解整个 MDP，那是既定立场）。我原来不检查就报 `Feasible`，
    /// 于是 `PlanResult.Validate()` 拒收它——"feasible without a readable score"。
    /// 而 `Compare` 会把这个当成"参照侧没分数"判 gap 不可比，
    /// 读数上表现为"量不了"而不是"实现坏了"。
    /// </para>
    /// <para>
    /// 判据：真实域上的结果必须**通过 `Validate()`**。这一条是整个
    /// `IPlanReferenceSolver` 契约的硬要求（文档原文"实现必须自己保证三态的一致性
    /// （用 `PlanResult.Validate()` 自检）"），而在此之前 3 条测试全用玩具域，
    /// 所以它一次都没被验过。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRealDomainResultPassesValidation()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);
        var start = kernel.CreateStart();

        var result = PlanGreedyReferenceSolver.Instance.Solve(
            kernel, start, 30_000, PlanOracleLimits.Small);

        // 无论哪一档，它都必须自洽。
        Assert.Null(result.Validate());

        // 而"读不出分数"不许冒充 Feasible。
        if (result.Status == PlanResultStatus.Feasible)
            Assert.True(result.Reward.HasScore, "a feasible result must carry a readable score");
    }
    /// <summary>
    /// **起点的战斗终点与本次调用视界对齐**（P3 阶段评审"真实域对账恒 NaN"的根因修复）。
    ///
    /// <para>
    /// `CreateStart` 把 `CombatEndMs` 设成**构造内核时**的视界（例如 30 000），
    /// 而 `Solve` 接受的是**每次调用**的视界（例如 600）。于是末端
    /// <c>NowMs = 600 &lt; CombatEndMs = 30 000</c> ⇒ `TerminalValue` 判"未来还没结束"
    /// ⇒ 返回 `NaN` ⇒ **每一个末端都读不出分数**（实测 `unscored=55`）⇒ 搜索拿不到结论。
    /// </para>
    /// <para>
    /// 判据：同一个内核（视界 30 000）在**更短的调用视界**下也必须给出可行解。
    /// 修前 h=600 是 `BudgetExhaustedWithoutFeasible`，修后是 `Feasible`。
    /// </para>
    /// <para>
    /// 而"更短的视界"正是对账要用的那些：真实域上长视界会撞预算，短视界才是可对账的区间。
    /// 所以这条修复是 P3 第 2 条（对账）能跑通的前提。
    /// </para>
    /// </summary>
    [Fact]
    public void TheCallHorizonOverridesTheKernelsConstructionHorizon()
    {
        // 内核按 30 秒构造，但用 600 ms 调用。
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var shortHorizon = PlanOracle.Solve(kernel, start, 600, PlanOracleLimits.Small, buffer);

        Assert.Equal(PlanResultStatus.Feasible, shortHorizon.Status);
        // 末端分数必须读得出——这正是修前缺失的那一格。
        Assert.True(shortHorizon.Reward.HasScore, "every terminal needs a readable score");
        Assert.Equal(0, shortHorizon.OracleStatistics.UnscoredTerminals);
        Assert.True(shortHorizon.OptimalityProven, "a 600 ms horizon on this fixture must enumerate fully");
    }
    /// <summary>
    /// **真实诗人域上对账跑得通**——我上一轮"结构性不可达"的结论是错的。
    ///
    /// <para>
    /// 上一轮我断言：诗人动作全瞬发 ⇒ `Apply` 后 `NowMs` 不变 ⇒ `IsTerminal` 永假
    /// ⇒ 参照求解器永远读不出分数 ⇒ **结构上不适用于诗人域**。
    /// </para>
    /// <para>
    /// **那个结论是错的。** 缺陷在"时间没前进就退出"这个守卫，而不在模型：
    /// 正确处置是**推进到下一个事件再继续**——那正是 oracle 在同一步之后做的事
    /// （先枚举动作，再总展开一条推进边）。换掉之后参照点仍然是贪心：
    /// 它在动作之间不做任何前瞻，只是让时间继续走。
    /// </para>
    /// <para>
    /// 实测（修前 → 修后，真实诗人域）：
    /// <c>h=600 BudgetExhausted/NaN</c> → <c>Feasible/2 步/gap=0</c>；
    /// <c>h=1000 gap=260</c>；<c>h=1500 gap=640</c>。
    /// </para>
    /// <para>
    /// 判据三句都要：参照侧可行、`gap` 可读、且**gap 非负**
    /// （负 gap 意味着参照解超过了自证最优，那是口径不一致的信号）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRealDomainGapIsMeasurableAfterAdvancingInsteadOfStopping()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 短视界是"可对账"的区间（长视界会撞预算，那是另一件事）。
        const long horizon = 1_000;
        var report = PlanOracle.Compare(
            kernel, start, horizon, PlanOracleLimits.Small, buffer, PlanGreedyReferenceSolver.Instance);

        Assert.True(report.IsComparable, "the real bard domain must be reconcilable at a short horizon");
        Assert.Equal(PlanResultStatus.Feasible, report.ReferenceResult.Status);
        Assert.True(report.ReferenceResult.Reward.HasScore);
        // 参照解必须走过第一步（那正是我上一轮坏掉的地方）。
        Assert.True(report.ReferenceResult.Steps.Length > 1, "the reference must walk past its first step");
        // 且不得超过自证最优。
        Assert.True(report.Gap >= 0f, $"the reference must never beat the proven optimum, got {report.Gap}");
    }
    /// <summary>
    /// **参照解在真实域上必须真的打多于一发**（P3 终评 blocker N1 的回归网）。
    ///
    /// <para>
    /// 原来的判据是 `Steps.Length > 1`——**那骗过了所有人**：`1 动作 + 1 推进` 就是 2 步，
    /// 于是"永远只打一发然后瞬移到视界"的实现照样通过。P3 终评的变异 E（诚实推进）
    /// 全绿就是证明。
    /// </para>
    /// <para>
    /// 真正要看的是**动作步数**（`!IsAdvance`）随视界增长。实测修前 13 档视界全是
    /// `actions=1 nodes=33`；修后 `h=800/1000/1200 actions=2 nodes=65`、
    /// `h=1500/1800 actions=3 nodes=96`。
    /// </para>
    /// <para>
    /// 判据两条：**动作数随视界严格增长**，且**节点数不是常量**（常量意味着
    /// 参照解没在探索，只是在同一个地方打一转）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReferenceSolverTakesMoreActionsAsTheHorizonGrows()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        static int ActionCount(PlanResult result)
        {
            var count = 0;
            foreach (var step in result.Steps.ToArray())
            {
                if (!step.IsAdvance)
                    count++;
            }

            return count;
        }

        var short_ = PlanGreedyReferenceSolver.Instance.Solve(kernel, start, 800, PlanOracleLimits.Small);
        var long_ = PlanGreedyReferenceSolver.Instance.Solve(kernel, start, 1_500, PlanOracleLimits.Small);

        Assert.Equal(PlanResultStatus.Feasible, short_.Status);
        Assert.Equal(PlanResultStatus.Feasible, long_.Status);

        // ① 两个视界下都打了不止一发。
        Assert.True(ActionCount(short_) >= 2, $"h=800 must take >=2 actions, took {ActionCount(short_)}");
        Assert.True(ActionCount(long_) >= 3, $"h=1500 must take >=3 actions, took {ActionCount(long_)}");

        // ② 动作数随视界**严格增长**（这是"不是永远打一发"的直接判据）。
        Assert.True(
            ActionCount(long_) > ActionCount(short_),
            $"more horizon must mean more actions, got {ActionCount(short_)} then {ActionCount(long_)}");

        // ③ 节点数不能是常量（常量说明参照解没在探索）。
        Assert.True(
            long_.Statistics.ExpandedNodes != short_.Statistics.ExpandedNodes,
            $"the reference must explore more as the horizon grows, both expanded {short_.Statistics.ExpandedNodes}");
    }}
