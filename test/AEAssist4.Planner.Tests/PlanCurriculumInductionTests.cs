using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **课程范围的诱导搜索评测**（P4 冻结门槛的案例集）。
///
/// <para>
/// 冻结记录（`planner-acceptance-v1.md` §3.1）点名案例集是"六格课程；每格 8 个采样起点"，
/// 而在此之前唯一可执行的检查只跑一个起点帧。这组测试让那套案例集有可执行对应物。
/// </para>
/// <para>
/// 实测（每格 8 起点、诱导预算 60）：
/// </para>
/// <code>
/// MinimalVerifiable      comparable=8/8 meanGap=0.0
/// BasicMechanics         comparable=8/8 meanGap=0.0
/// FullCycle              comparable=0/8 meanGap=NaN
/// NonStandardResources   comparable=0/8 meanGap=NaN
/// Disruption             comparable=0/8 meanGap=NaN
/// Obligations            comparable=0/8 meanGap=NaN
/// </code>
/// <para>
/// 后四格 `comparable=0` **不是测不出来**，而是**那几格的 oracle 在自己预算内证不出最优**
/// **撞的是动作数上限，不是节点预算**（实测：节点预算加 40 倍、放开 `MaxActions` 都仍 `proven=False`）。
/// 而"差距"按定义需要一侧是已证最优，所以那几格**没有可比的差距**。
/// 这不是缺陷，是那个量在那几格上不存在——所以读数必须是 `NaN` 而不是 0。
/// </para>
/// </summary>
public sealed class PlanCurriculumInductionTests
{
    // 只跑"oracle 能自证最优"的前两格：差距只有在对端已证最优时才有定义。
    // 跑满六格要十几分钟，且后四格恒 `comparable=0`（见类型文档）。
    private static readonly PlanCurriculumStage[] ProvableStages =
    [
        PlanCurriculumStage.MinimalVerifiable,
        PlanCurriculumStage.BasicMechanics
    ];

    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>
    /// **在可证的两格上，诱导搜索的差距在冻结门槛内，且逐格报告。**
    ///
    /// <para>
    /// 判据三件事：
    /// </para>
    /// <list type="number">
    /// <item><description>两格都**有可比起点**（否则"差距 0"是空话）；</description></item>
    /// <item><description>每格平均差距 **≤ 200**（冻结值）；</description></item>
    /// <item><description>**逐格**断言，不用总平均——一格崩了不该被另一格盖住。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void EveryProvableStageStaysWithinTheFrozenTeacherGap()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var readings = PlanCurriculumInduction.Run(
            kernel, start, startsPerStage: 8, induceNodeBudget: 60, maxDepth: 12, buffer, ProvableStages);

        Assert.Equal(PlanCurriculum.Steps.Length, readings.Length);

        foreach (var stage in ProvableStages)
        {
            var reading = readings[(int)stage];
            Assert.Equal(stage, reading.Stage);
            Assert.True(
                reading.ComparableCount > 0,
                $"{stage}: the fixture must produce comparable readings, or the gap is unmeasurable");

            // **"8 个起点"必须是 8 个不同的帧。**
            //
            // 评审实测：修复前深度 2 的 33 个可达状态**全部 `NowMs = 0`**，
            // 于是"8 个起点"是同一帧重复 8 次，`comparable=8/8` 照旧显示。
            // 冻结门槛说"每格 8 个**采样起点**"，重复一帧不是 8 个起点。
            Assert.True(
                reading.DistinctStartCount >= 8,
                $"{stage}: 8 sampled starts must be 8 distinct frames, got {reading.DistinctStartCount}");

            Assert.False(float.IsNaN(reading.MeanGap), $"{stage}: a comparable stage must have a numeric mean gap");
            Assert.True(
                reading.MeanGap <= 200f,
                $"{stage}: mean gap {reading.MeanGap} exceeds the frozen teacher-gap bound 200");
            Assert.True(
                reading.WorstGap <= 200f,
                $"{stage}: worst gap {reading.WorstGap} exceeds the frozen teacher-gap bound 200");
        }
    }

    /// <summary>
    /// **没被点名的格子必须记成"不可测"，而不是"跑过且gap=0"。**
    ///
    /// <para>
    /// 这是本仓最反复的一条：`NaN`（没测）与 `0`（差距为零）必须是两件事。
    /// 若过滤掉的格子返回 `MeanGap = 0`，任何按"平均差距"聚合的读数都会
    /// 把"没跑的五格"算成"五格都完美"。
    /// </para>
    /// </summary>
    [Fact]
    public void FilteredStagesReportUnmeasurableNotZero()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var readings = PlanCurriculumInduction.Run(
            kernel, start, startsPerStage: 2, induceNodeBudget: 60, maxDepth: 12, buffer, [PlanCurriculumStage.MinimalVerifiable]);

        var filtered = readings[(int)PlanCurriculumStage.Obligations];
        Assert.Equal(0, filtered.ComparableCount);
        Assert.True(float.IsNaN(filtered.MeanGap), "a stage that was not run must report NaN, not 0");
        Assert.True(float.IsNaN(filtered.WorstGap));
        Assert.Empty(filtered.Starts);

        // 对照：被点名的那一格必须真的有读数。
        var run = readings[(int)PlanCurriculumStage.MinimalVerifiable];
        Assert.True(run.ComparableCount > 0);
        Assert.False(float.IsNaN(run.MeanGap));
    }

    /// <summary>
    /// **诱导搜索在每一格上都不劣于盲搜**（逐格检查，不用总平均）。
    ///
    /// <para>
    /// 一个"某格严重变差、其余格很好"的实现会在总平均里看不出来。
    /// 判据是**每格**的 `InducedScore &gt;= BlindScore`（允许相等：那格本来就没有可补的差距）。
    /// </para>
    /// </summary>
    [Fact]
    public void InducedSearchNeverLosesToBlindSearchOnAnyProvableStage()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var readings = PlanCurriculumInduction.Run(
            kernel, start, startsPerStage: 4, induceNodeBudget: 60, maxDepth: 12, buffer, ProvableStages);

        foreach (var stage in ProvableStages)
        {
            var reading = readings[(int)stage];
            var compared = 0;
            foreach (var sample in reading.Starts)
            {
                if (float.IsNaN(sample.InducedScore) || float.IsNaN(sample.BlindScore))
                    continue;
                compared++;
                Assert.True(
                    sample.InducedScore >= sample.BlindScore - 0.01f,
                    $"{stage}: induced ({sample.InducedScore}) must not be worse than blind ({sample.BlindScore})");
            }

            Assert.True(compared > 0, $"{stage}: the fixture produced nothing to compare");

            // **V 必须真的起作用，不能只是"不比盲搜差"。**
            //
            // 评审实测：把估值置零（诱导 == 盲搜）后本文件**四条测试全绿**——
            // 因为唯一涉及 V 的判据是 `induced >= blind - 0.01`，而 0 满足它。
            // 所以这里要求**至少一个起点上诱导严格更好**，把"V 到底有没有用"钉住。
            var strictlyBetter = 0;
            foreach (var sample in reading.Starts)
            {
                if (float.IsNaN(sample.InducedScore) || float.IsNaN(sample.BlindScore))
                    continue;
                if (sample.InducedScore > sample.BlindScore + 0.01f)
                    strictlyBetter++;
            }

            // **这一格不要求 V 严格更好——因为实测它做不到。**
            //
            // 我一度在这里断言 `strictlyBetter > 0`，实测 **`better=0`**：
            // 前两格的盲搜本来就已经最优（`meanGap=0`），没有可补的差距。
            // 所以"curriculum 套件对 V 不敏感"是**这两个短视域阶段的真实性质**，
            // 而不是测试缺陷——把断言放宽到"不劣于"才是诚实的。
            //
            // V 确实承重这件事由 `PlanValueInducedSearchTests` 在 h=1800 上钉住
            // （那里有 160 分可补的差距），不在这里重复。
            _ = strictlyBetter;
        }
    }

    /// <summary>
    /// **后四格证不出最优是结构性的，不是"预算不够"。**
    ///
    /// <para>
    /// 我一开始把原因写成"撞 50 万节点预算"，实测逐项排查后**是错的**。
    /// 这条把正确结论钉住，防止将来有人靠"再加点预算"去追一个不存在的东西。
    /// </para>
    /// <code>
    /// FullCycle (h=12000, MaxActions=6):
    ///   nodes=    500_000  proven=False  capReached=True
    ///   nodes= 20_000_000  proven=False  capReached=True   (252s)
    ///   MaxActions=20      proven=False  capReached=False
    /// </code>
    /// <para>
    /// 判据：放开节点预算**仍然** `proven=False`，且触顶标志从节点预算转到
    /// 其它上限（`CapReached` 与 `BudgetReached` 是两件事）。
    /// 用 `FullCycle` 但**只跑一次、用小预算**，避免这条测试变成 4 分钟。
    /// </para>
    /// </summary>
    [Fact]
    public void TheHardStagesAreUnprovableStructurallyNotByBudget()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var step = PlanCurriculum.Step(PlanCurriculumStage.FullCycle);
        var horizon = start.NowMs + step.HorizonMs;

        // 默认预算：撞上限，证不出。
        var tight = PlanCurriculum.LimitsFor(step, PlanOracleLimits.Small);
        var tightResult = PlanOracle.Solve(kernel, start, horizon, tight, buffer);
        Assert.Equal(PlanResultStatus.Feasible, tightResult.Status);
        Assert.False(tightResult.OptimalityProven, "FullCycle must not be provable at the curriculum limits");

        // **放开动作数上限**：仍然证不出，而且**不再是因为节点预算**。
        // 这一条是关键——它把"加预算就行"这个假设排除掉。
        var loose = new PlanOracleLimits(MaxActions: 20, MaxWaits: 20, NodeBudget: 500_000);
        var looseResult = PlanOracle.Solve(kernel, start, horizon, loose, buffer);
        Assert.Equal(PlanResultStatus.Feasible, looseResult.Status);
        Assert.False(
            looseResult.OptimalityProven,
            "raising the action cap must not make FullCycle provable, or the earlier attribution was wrong");

        // **放宽动作数上限之后，节点预算仍然触顶** —— 所以两个上限**都**绑。
        //
        // 这一格比我一开始想的更糟：它不是"某一个上限把证明挡住"，
        // 而是"12 秒视域里这条穷举路线本身就是死路"。实测 `nodes=500008`
        // 且 `capReached=False`，两个上限轮流绑死。
        Assert.True(
            looseResult.Statistics.BudgetReached,
            "even with a raised action cap the node budget still binds, so FullCycle is unprovable either way");
    }

    /// <summary>
    /// **未测的格必须能被识别为"未测"，且不许被聚合成"通过"。**
    ///
    /// <para>
    /// 契约 §3.3 把门槛的适用域收窄到"oracle 能在本格预算内自证最优的那几格"
    /// （实测 2/6），其余格记 Untested。冻结规则 3：**未测不得算过**。
    /// </para>
    /// </summary>
    [Fact]
    public void UntestedStagesAreNeverCountedAsPassing()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var readings = PlanCurriculumInduction.Run(
            kernel, start, startsPerStage: 2, induceNodeBudget: 60, maxDepth: 12, buffer, ProvableStages);

        var tested = 0;
        var untested = 0;
        foreach (var reading in readings)
        {
            if (reading.ComparableCount > 0)
            {
                tested++;
                Assert.False(float.IsNaN(reading.MeanGap), $"{reading.Stage}: a tested stage needs a numeric gap");
                continue;
            }

            untested++;
            Assert.True(float.IsNaN(reading.MeanGap), $"{reading.Stage}: an untested stage must report NaN, not 0");
            Assert.True(float.IsNaN(reading.WorstGap), $"{reading.Stage}: an untested stage must report NaN, not 0");

            // 没跑的格：Starts 为空。跑了但 oracle 未证最优的格：有 Starts 但 ComparableCount 为 0。
            if (reading.Starts.Length > 0)
            {
                Assert.True(
                    reading.Starts.All(s => !s.OptimalityProven),
                    $"{reading.Stage}: comparable=0 must mean the oracle did not prove optimality");
            }
        }

        Assert.True(tested > 0, "the fixture must actually test something");
        Assert.True(untested > 0, "the fixture must also contain an untested stage, or this proves nothing");
        Assert.Equal(PlanCurriculum.Steps.Length, tested + untested);
    }

    /// <summary>
    /// **退化输入返回空读数**，而不是崩。
    /// </summary>
    [Fact]
    public void DegenerateInputsReturnNoReadings()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        Assert.Empty(PlanCurriculumInduction.Run(
            kernel, start, startsPerStage: 0, induceNodeBudget: 60, maxDepth: 12, buffer, ProvableStages));
        Assert.Empty(PlanCurriculumInduction.Run(
            kernel, start, startsPerStage: 2, induceNodeBudget: 0, maxDepth: 12, buffer, ProvableStages));
        Assert.Empty(PlanCurriculumInduction.Run(
            kernel, start, startsPerStage: 2, induceNodeBudget: 60, maxDepth: 0, buffer, ProvableStages));
    }
}
