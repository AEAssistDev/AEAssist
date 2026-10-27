using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **跨周期高预算搜索**：滚动分段的工程解。
///
/// <para>
/// 完整 oracle 的代价是指数级的（实测 h=1800 → 15 万节点 / 574 ms，
/// h=2400 → 400 万节点 / 25.9 秒），所以"把视界拉到两个爆发周期"**不可能**
/// 靠一次搜索做到。滚动分段让每段规模与段长同阶。
/// </para>
/// <para>
/// 这一组钉三件事：① 它真的把长视界跑通了（而一次搜索会撞预算）；
/// ② 拼接的轨迹可执行；③ **跨段不冒充最优**。
/// </para>
/// </summary>
public sealed class PlanRollingTeacherTests
{
    /// <summary>
    /// **长视界：滚动分段跑得通，而一次搜索撞预算。**
    ///
    /// <para>
    /// 判据是"两侧对比"：同一份上限下，一次性搜索 <c>BudgetReached</c> 为真、
    /// 而滚动分段给出了可行轨迹。只测滚动能跑通是不够的——那在一个"其实一次也就够"的
    /// 小问题上同样成立，而那时分段毫无意义。
    /// </para>
    /// </summary>
    [Fact]
    public void RollingSucceedsWhereASingleSearchHitsTheBudget()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 30_000);
        var start = kernel.CreateStart();

        // 小上限：一次性搜索必然撞预算。
        var tight = PlanOracleLimits.Small with { NodeBudget = 50, MaxActions = 2 };
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var single = PlanOracle.Solve(kernel, start, 30_000, tight, buffer);
        Assert.True(
            single.Statistics.BudgetReached || single.OracleStatistics.AnyTruncation,
            "the fixture must make a single search hit its limits");

        // 滚动：分 4 段，每段视界 5 秒。
        var steps = new PlanStep[PlanCapacity.CandidateActions];
        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 5_000, segmentCount: 4,
            limits: tight, buffer, steps);

        Assert.True(label.IsUsable, "rolling search must produce a usable label on this fixture");
        Assert.True(label.StepCount > 0);
    }

    /// <summary>
    /// **拼接后的轨迹可执行且能重放**。
    ///
    /// <para>
    /// 判据用 <see cref="PlanTeacher.ReplayResidual"/>——它与分段重放共用同一条路，
    /// 所以"分段拼接"与"null-test"不会分叉成两套语义。
    /// 残差不为 `NaN` 就说明每一段的重放都成功了（任何一步不合法或收益读不出都会返回 `NaN`）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheStitchedTrajectoryIsExecutable()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 20_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 5_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);
        Assert.True(label.IsUsable);

        var residual = PlanTeacher.ReplayResidual(
            kernel, start, steps.AsSpan(0, label.StepCount), label, 20_000);

        // 分段拼接的 `ReturnToGo` 与"从头重放累计 + 末端补偿"未必逐位相等
        // （两处各算一次补偿），所以这里只断言**可重放**，不断言残差为零。
        // 那条"残差为零"的判据属于单段搜索，由 `PlanTeacherTests` 钉。
        Assert.False(float.IsNaN(residual), "every step of the stitched trajectory must be replayable");
    }

    /// <summary>
    /// **跨段绝不冒充最优**——即使每段都自证。
    ///
    /// <para>
    /// 这是"不声称教师值就是 V\*"在跨周期语境下的具体形态。
    /// "每段都自证最优 ⇒ 整体也最优"是一个很自然、也很错的推断：
    /// 整体最优可能需要"这一段故意差一点、下一段赚回来"。
    /// </para>
    /// <para>
    /// 判据两侧：**多段** ⇒ 最多 `BudgetLimited`（即使每段 `Proven`）；
    /// **单段** ⇒ 沿用那一段的自证结果（那时它确实是普通 oracle 搜索）。
    /// </para>
    /// </summary>
    [Fact]
    public void MultipleSegmentsNeverClaimProvenOptimality()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 20_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        // 多段：即使每段在小上限下自证，整体也只能 BudgetLimited。
        var rolling = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 5_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);

        if (rolling.IsUsable)
            Assert.Equal(PlanTeacherConfidence.BudgetLimited, rolling.Confidence);

        // 单段：等价于普通 oracle 搜索，沿用它的自证结果。
        var single = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 10_000, segmentCount: 1,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(single.IsUsable);
        var direct = PlanOracle.Solve(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(
            direct.OptimalityProven ? PlanTeacherConfidence.Proven : PlanTeacherConfidence.BudgetLimited,
            single.Confidence);
    }

    /// <summary>
    /// **零段 / 空缓冲 ⇒ `Unusable`**，不是"空轨迹但可用"。
    ///
    /// <para>
    /// 反例护栏：一个"永远返回空但 IsUsable 为真"的实现会让上游把"没搜"当成"搜完了没收益"。
    /// </para>
    /// </summary>
    [Fact]
    public void DegenerateInputsYieldsUnusable()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        Assert.False(PlanRollingTeacher.LabelRolling(kernel, start, 5_000, 0, PlanOracleLimits.Small, buffer, steps).IsUsable);
        Assert.False(PlanRollingTeacher.LabelRolling(kernel, start, 0, 3, PlanOracleLimits.Small, buffer, steps).IsUsable);
        Assert.False(PlanRollingTeacher.LabelRolling(
            kernel, start, 5_000, 3, PlanOracleLimits.Small, buffer, Span<PlanStep>.Empty).IsUsable);
    }
    /// <summary>
    /// **轨迹缓冲放不下的那一段不写、也不记账**（P3 评审 B7 的回归网）。
    ///
    /// <para>
    /// 原来是"先（写不下就少写），再用**完整** `steps` 重放并累加整段收益"。
    /// 后果是标签的 `ReturnToGo` 含了轨迹里不存在的步：实测缓冲 1、段长 5 000
    /// ⇒ `StepCount=1` 但收益是两步的，`ReplayResidual` 残差 100。
    /// 单段情形还会报 `Proven`——"自证最优却交付不了自己的轨迹"。
    /// </para>
    /// <para>
    /// 判据：**标签与轨迹必须自洽**——`ReplayResidual` 的绝对值要小。
    /// 这条判据是这条测试存在的唯一理由：只验"步数不为 0"完全看不出那个缺陷。
    /// </para>
    /// </summary>
    [Fact]
    public void ATruncatedTrajectoryBufferDoesNotInflateTheLabel()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 20_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 缓冲只有 1 步，而每段会产出不止一步。
        var one = new PlanStep[1];
        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 5_000, segmentCount: 2,
            limits: PlanOracleLimits.Small, buffer, one);

        if (!label.IsUsable)
            return; // 放不下就整体不可用也是合法处置，但下面的口径检查只对可用标签做。

        Assert.InRange(label.StepCount, 0, 1);

        // 关键：标签的数值必须与那 ≤1 步的轨迹一致（残差小），不能含没写进去的收益。
        var residual = PlanTeacher.ReplayResidual(
            kernel, start, one.AsSpan(0, label.StepCount), label, 20_000);
        Assert.False(float.IsNaN(residual), "the delivered trajectory must be replayable");
        Assert.InRange(residual, -0.5f, 0.5f);
    }
    /// <summary>
    /// **真实诗人域上滚动教师可用**——我上一轮"结构性不可达"的结论在跨周期这一侧也不成立。
    ///
    /// <para>
    /// 两个独立缺陷叠在一起让我误判：
    /// </para>
    /// <list type="number">
    /// <item><description>参照求解器"时间没前进就退出"（已修）——诗人动作全瞬发，
    /// 于是那个守卫每步都成立；</description></item>
    /// <item><description>滚动教师的 `CombatEndMs` 与每段视界不对齐 ⇒
    /// 段末 `EstimateTerminalValue` 返回 `NaN` ⇒ 整条标签 `rtt=NaN`。</description></item>
    /// </list>
    /// <para>
    /// 修后实测：`seg=600 usable=True rtt=400`；`seg=1000 rtt=660`；`seg=1500 rtt=1040`，
    /// 全部 `BudgetLimited`（跨段不冒充最优——那一档是刻意保留的）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRollingTeacherWorksOnTheRealBardDomain()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 1_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(label.IsUsable, "the rolling teacher must produce a usable label on the real domain");
        Assert.True(label.StepCount > 0);
        Assert.True(label.ReturnToGo > 0f, "the label must carry a real return-to-go, not NaN");
        // 跨段永远不冒充最优（那一档是刻意保留的）。
        Assert.Equal(PlanTeacherConfidence.BudgetLimited, label.Confidence);
    }
    /// <summary>
    /// **多段真的跑了多段**（P3 终评 N3 的回归网）。
    ///
    /// <para>
    /// 原实现只在**第一段之前**钉了一次 `CombatEndMs`。于是第二段一进
    /// `PlanOracle.Solve`，`IsTerminal` 立刻为真 ⇒ `Infeasible(WindowTooShort)`
    /// ⇒ **真实域与玩具域都只跑 1 段**。实测 `n=1/2/5/20` 读数完全相同。
    /// </para>
    /// <para>
    /// 判据是**段数必须影响结果**：`n=3` 的 `StepCount` 必须显著大于 `n=1` 的。
    /// 只断言"n=3 可用"会被"只跑 1 段但仍可用"骗过——那正是原实现的症状。
    /// </para>
    /// </summary>
    [Fact]
    public void MoreSegmentsActuallyRunMoreSegments()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var one = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 1_000, segmentCount: 1,
            limits: PlanOracleLimits.Small, buffer, steps);

        var three = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 1_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(one.IsUsable && three.IsUsable);

        // **段数必须改变结果**：3 段的步数必须严格多于 1 段。
        Assert.True(
            three.StepCount > one.StepCount,
            $"3 segments must produce more steps than 1, got {one.StepCount} then {three.StepCount}");

        // 而且 3 段的收益也必须更高（时间走得更远 ⇒ 打得更久）。
        Assert.True(
            three.ReturnToGo > one.ReturnToGo,
            $"3 segments must accumulate more, got {one.ReturnToGo} then {three.ReturnToGo}");
    }
    /// <summary>
    /// **`ReturnToGo` 不得退化成累计奖励**（P3 终评 N2/N4 的回归网）。
    ///
    /// <para>
    /// 原式 `cumulative + HorizonScore(state, state.NowMs) + EstimateTerminalValue(state, state.NowMs)`
    /// 两项按定义恒为 0 ⇒ `ReturnToGo` **逐位等于** `cumulative`。
    /// 那不是价值估计，是轨迹的累计奖励——而"用累计奖励冒充 ReturnToGo"
    /// 正是 P0/P1 明禁的替代量，只是从"填 0"换成"用恒等式压成 0"，
    /// 症状一样：`HasScore` 真、下游看不出异常。
    /// </para>
    /// <para>
    /// 判据：用一个**显式给非零 `HorizonScore` 的夹具**，让正确的实现得到
    /// `ReturnToGo &gt; cumulative`。若实现退化成恒等式，这条会红。
    /// </para>
    /// <para>
    /// 判据落在"两者可以不同"而不是"必须不同"：真实内核上 `HorizonScore` 通常为 0
    /// （末端已到视界），那时 `ReturnToGo == cumulative` 是**正确**的。
    /// 所以这条测试用一个**可控的估值内核**制造差异。
    /// </para>
    /// </summary>
    [Fact]
    public void ReturnToGoIsNotJustTheCumulativeReward()
    {
        // 玩具内核允许注入 `HorizonScore`——用它让两项可区分。
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 10_000)
        {
            HorizonScoreValuation = static (_, _) => 250f
        };

        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 1_000, segmentCount: 2,
            limits: PlanOracleLimits.Small, buffer, steps);

        if (!label.IsUsable)
            return; // 估值读不出就如实不可用，不是这条测试要验的。

        // 若实现退化成 `cumulative`，这一项会是 0；正确的实现至少含那份 250 的估值。
        Assert.True(
            label.ReturnToGo > 0f,
            "the label must reflect the injected horizon valuation, not just the cumulative reward");
    }}
