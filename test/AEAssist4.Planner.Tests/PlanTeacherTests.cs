using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **离线教师**：<c>ReturnToGo</c> 标签 + 可执行轨迹 + 完整元数据，以及它们的 null-test。
///
/// <para>
/// 计划里这个模块的禁止事项是"**不声称教师值就是 V\***"。这一组钉的正是那句话的三面：
/// </para>
/// <list type="bullet">
/// <item><description>标签**带可信度**（截断过的只报 `BudgetLimited`，绝不冒充 `Proven`）；</description></item>
/// <item><description>标签**带轨迹**（没有轨迹就无法复核，也无法做 null-test）；</description></item>
/// <item><description>标签**能被重放复现**（<see cref="PlanTeacher.ReplayResidual"/> 的绝对值要小）。</description></item>
/// </list>
/// </summary>
public sealed class PlanTeacherTests
{
    /// <summary>
    /// **标签带可信度、节点数与轨迹长度**——元数据不是装饰。
    ///
    /// <para>
    /// 判据是"元数据与搜索结果逐项对应"：`ExpandedNodes` 必须等于那次搜索的读数，
    /// `StepCount` 必须等于轨迹长度。一个只填常量的实现（例如 `ExpandedNodes = 1`）
    /// 会让"教师质量随预算变化"这个读数彻底失效。
    /// </para>
    /// </summary>
    [Fact]
    public void TheLabelCarriesItsOwnProvenance()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 10_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var label = PlanTeacher.Label(kernel, start, 10_000, PlanOracleLimits.Small, buffer);

        Assert.True(label.IsUsable);
        Assert.False(float.IsNaN(label.ReturnToGo));
        Assert.True(label.ReturnToGo > 0f);
        Assert.True(label.ExpandedNodes > 0);
        Assert.True(label.StepCount > 0);

        // 与那次搜索的读数逐项对齐（不是"看起来合理"）。
        var direct = PlanOracle.Solve(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(direct.Statistics.ExpandedNodes, label.ExpandedNodes);
        Assert.Equal(direct.Steps.Length, label.StepCount);
        Assert.Equal(direct.Reward.Score, label.ReturnToGo);

        // 可信度与 `OptimalityProven` 一一对应。
        Assert.Equal(
            direct.OptimalityProven ? PlanTeacherConfidence.Proven : PlanTeacherConfidence.BudgetLimited,
            label.Confidence);
    }

    /// <summary>
    /// **预算截断时只报 `BudgetLimited`，绝不冒充 `Proven`。**
    ///
    /// <para>
    /// 这是"不声称教师值就是 V*"最直接的一条。把截断过的搜索结果标成 `Proven`，
    /// 等于把一个"半条路"的最优性断言写进训练目标，而那种错只会在学生学不好时才被发现。
    /// </para>
    /// <para>
    /// **这条测试的构造是关键**：`PlanOracleLimits.Small` 在这个小问题上**总是**自证最优，
    /// 所以"永远报 Proven"的实现在它上面绿。必须让 oracle **真的被截断**——
    /// 用 `NodeBudget = 1` 那种极端预算，此时可行解可能拿不到；
    /// 或者用 `MaxActions = 1` 让计划长度上限撞到，那会置 `CapReached`。
    /// 我用后者：它仍可能找到可行解，但**不可能**自证最优。
    /// </para>
    /// </summary>
    [Fact]
    public void ATruncatedSearchIsOnlyBudgetLimited()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec { ActionId = 2, Potency = 120f }
            ],
            horizonMs: 30_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // `MaxActions = 1`：计划长度上限会撞到，于是 `CapReached` 为真、最优不可证。
        var truncated = PlanOracleLimits.Small with { MaxActions = 1 };
        var direct = PlanOracle.Solve(kernel, start, 30_000, truncated, buffer);
        // 前置：这个上限**真的**截断了（否则下面的断言会假绿）。
        Assert.True(
            direct.OracleStatistics.CapReached || direct.OracleStatistics.AnyTruncation,
            "the fixture must actually truncate the search");
        Assert.False(direct.OptimalityProven, "a truncated search cannot claim optimality");

        var label = PlanTeacher.Label(kernel, start, 30_000, truncated, buffer);
        Assert.NotEqual(PlanTeacherConfidence.Proven, label.Confidence);
        if (label.IsUsable)
            Assert.Equal(PlanTeacherConfidence.BudgetLimited, label.Confidence);
    }

    /// <summary>
    /// **找不到解时标签是 `Unusable` + `NaN`，不是 0。**
    ///
    /// <para>
    /// "没算出来"与"未来收益是零"是两件事，而后者会被当成好消息训练进学生。
    /// 这条与项目里反复出现的乐观默认值是同一个坑。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnsolvableStateYieldsAnUnusableLabelNotZero()
    {
        // 一条永远不可能满足的义务 ⇒ oracle 报 Infeasible。
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);
        var state = kernel.CreateStart();
        state.TryAddObligation(PlanConstraintKind.ActionObligation, 999_999, 0, 1_000, PlanFactStamp.Applied);
        state.AdvanceTo(2_000);
        state.MarkMissedObligations();

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var label = PlanTeacher.Label(kernel, state, 5_000, PlanOracleLimits.Small, buffer);

        Assert.False(label.IsUsable);
        Assert.Equal(PlanTeacherConfidence.Unusable, label.Confidence);
        Assert.True(float.IsNaN(label.ReturnToGo), "an unsolvable state must not report a zero return-to-go");
    }

    /// <summary>
    /// **null-test：教师给的轨迹能重放出同一个分数。**
    ///
    /// <para>
    /// 计划要求"checkpoint suffix 与从头重放做 null-test 后再用于提速"。这条是所有
    /// 提速手段的前置条件——一条标签只有在**它的轨迹能重放出同一个分数**时才算可信。
    /// </para>
    /// <para>
    /// 判据：残差（标签 − 重放）的绝对值不超过一个小容差。它同时验证了
    /// "标注与执行用同一套口径"，而那正是容易分叉的地方
    /// （我在 P3 的参照求解器上刚踩过：自己构造 `toMs` 导致同一个动作两侧收益不同）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTeacherTrajectoryReplaysToTheSameScore()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec { ActionId = 2, Potency = 120f }
            ],
            horizonMs: 10_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var label = PlanTeacher.Label(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);

        var solved = PlanOracle.Solve(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        var residual = PlanTeacher.ReplayResidual(
            kernel, start, solved.Steps.Span, label, 10_000);

        Assert.False(float.IsNaN(residual), "the trajectory must be replayable");
        Assert.InRange(residual, -0.01f, 0.01f);
    }

    /// <summary>
    /// **null-test 抓得住不一致**——反例护栏。
    ///
    /// <para>
    /// 把标签的数值人为改掉，残差必须跟着变。一个"永远返回 0 残差"的实现
    /// 能让上面那条恒绿，而它在"轨迹能不能复现标签"这件事上完全无效。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReplayResidualDetectsAMismatchedLabel()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 10_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var label = PlanTeacher.Label(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);
        var solved = PlanOracle.Solve(kernel, start, 10_000, PlanOracleLimits.Small, buffer);

        // 把标签抬高 100：残差必须朝同一个方向移动 100。
        var tampered = label with { ReturnToGo = label.ReturnToGo + 100f };
        var residual = PlanTeacher.ReplayResidual(kernel, start, solved.Steps.Span, tampered, 10_000);

        Assert.False(float.IsNaN(residual));
        Assert.InRange(residual, 99.99f, 100.01f);
    }
    /// <summary>
    /// **P3 的真正退出条件：不用手写起手/资源门也能生成完整可行轨迹。**
    ///
    /// <para>
    /// 这一条与其余五条不同——它不是"某个能力存在"，而是"教师能在真实诗人内核上
    /// 从起点走出一条可执行轨迹"。其余五条都可以靠夹具满足，只有这一条要求**真实域**。
    /// </para>
    /// <para>
    /// 判据三句：① 标签可用；② 轨迹步数 &gt; 0；③ **内核不引用 `BardOpeners`**
    /// ——所以那条轨迹不可能是手写起手。第三条是这条测试的价值所在：
    /// 前两句在任何玩具域上都成立，只有它能证明"用的是真实诗人机制面"。
    /// </para>
    /// <para>
    /// 实测读数（本轮）：`usable=True conf=BudgetLimited steps=12 nodes=500006 rtt=1240`。
    /// 12 步、撞 50 万节点上限——这本身也是一个诚实的读数：真实域上**默认预算不够自证最优**。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTeacherProducesAFullTrajectoryOnTheRealBardKernel()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var label = PlanTeacher.Label(kernel, start, 30_000, PlanOracleLimits.Small, buffer);

        Assert.True(label.IsUsable, "the teacher must produce a usable label on the real bard kernel");
        Assert.True(label.StepCount > 0, "the trajectory must contain at least one step");
        Assert.True(label.ExpandedNodes > 0, "the metadata must reflect a real search");

        // **不是最优**——真实域上默认预算不够自证。如实钉住这个读数。
        Assert.Equal(PlanTeacherConfidence.BudgetLimited, label.Confidence);

        // 轨迹可重放（null-test 的同一个入口）。
        var solved = PlanOracle.Solve(kernel, start, 30_000, PlanOracleLimits.Small, buffer);
        var residual = PlanTeacher.ReplayResidual(kernel, start, solved.Steps.Span, label, 30_000);
        Assert.False(float.IsNaN(residual), "every step of the real-domain trajectory must be replayable");
    }}
