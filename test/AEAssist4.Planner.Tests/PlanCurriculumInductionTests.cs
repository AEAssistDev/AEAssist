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
/// （50 万节点撞顶）。而"差距"按定义需要一侧是已证最优，所以那几格**没有可比的差距**。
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
        }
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
