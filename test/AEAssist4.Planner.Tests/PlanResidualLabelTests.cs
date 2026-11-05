using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests.Planning;

/// <summary>
/// 残差标签与叶子查询日志的门禁：口径错一次，后面每一轮训练都在放大它。
/// </summary>
public sealed class PlanResidualLabelTests
{
    [Fact]
    public void TheResidualIsMeasuredMinusClosedFormOverTheOpenLoopScale()
    {
        // 实测 5 200、闭式 1 200、开环尺度 5 000 ⇒ (5200-1200)/5000 = 0.8。
        Assert.Equal(0.8f, PlanResidualLabel.Ratio(5_200f, 1_200f, 5_000f));

        // **方向**：实测比闭式高 ⇒ 正残差（模型该往上改）。把方向接反不报错，
        // 只会让 "学习越来越差" 变成一条无法归因的现象，所以这里钉死符号。
        Assert.True(PlanResidualLabel.Ratio(1_000f, 1_200f, 5_000f) < 0f);
    }

    [Fact]
    public void ARatioIsClippedAtKappaFromBothSides()
    {
        // 截断是**对称**的，且端点保留原值（截断不是缩放）。
        Assert.Equal(PlanResidualLabel.ClipRatio, PlanResidualLabel.Clip(PlanResidualLabel.ClipRatio));
        Assert.Equal(-PlanResidualLabel.ClipRatio, PlanResidualLabel.Clip(-PlanResidualLabel.ClipRatio));

        // 界内原样、界外压到 κ：这两条一起才说明"截断"不是一个整体缩放。
        Assert.Equal(0.2f, PlanResidualLabel.Clip(0.2f));
        Assert.Equal(-0.2f, PlanResidualLabel.Clip(-0.2f));
        Assert.Equal(PlanResidualLabel.ClipRatio, PlanResidualLabel.Clip(50f));
        Assert.Equal(-PlanResidualLabel.ClipRatio, PlanResidualLabel.Clip(-50f));
    }

    [Fact]
    public void AnUnreadableRatioStaysUnreadableInsteadOfBecomingZero()
    {
        // 0 是这条路线里最常见的假信号："这里没算出来" 与 "这里的差额是零" 必须能区分。
        Assert.True(float.IsNaN(PlanResidualLabel.Clip(float.NaN)));
        Assert.True(float.IsNaN(PlanResidualLabel.Ratio(float.NaN, 1_000f, 5_000f)));

        // 零分母不是"巨大的残差"，是"这一格没有可比的尺度"——必须显式判成读不到。
        Assert.True(float.IsNaN(PlanResidualLabel.Ratio(5_200f, 1_200f, 0f)));
        Assert.True(float.IsNaN(PlanResidualLabel.Ratio(5_200f, 1_200f, -1f)));
    }

    [Fact]
    public void ComposeScalesTheClippedRatioBackOntoTheClosedForm()
    {
        // 界内：0.05 × 5 000 = 250（**用 κ 以内的比例**，否则这条测的是截断而不是还原）。
        Assert.Equal(1_450f, PlanResidualLabel.Compose(1_200f, 0.05f, 5_000f));

        // 界外：0.8 被截到 κ = 0.25 ⇒ 1 200 + 0.25 × 5 000 = 2 450。
        // 这一条与上一条一起说明"还原"确实经过了 κ，而不是把模型输出原样加上去。
        Assert.Equal(2_450f, PlanResidualLabel.Compose(1_200f, 0.8f, 5_000f));

        // 超界残差只加 κ·scale：最坏情况是"闭式 ± κ 段开环填充"，这是计划 §P3 的退化保证。
        Assert.Equal(
            1_200f + (PlanResidualLabel.ClipRatio * 5_000f),
            PlanResidualLabel.Compose(1_200f, 50f, 5_000f));
    }

    [Fact]
    public void TheLeafLogDropsUnreadableSamplesAndKeepsEverythingElse()
    {
        var log = new PlanLeafQueryLog();
        var features = new float[PlanFeatures.Count];

        log.Record(new PlanLeafQuery(features, ClosedForm: 1_000f, Scale: 150f, Measured: 1_120f, "ep-a", 0, 45_000));
        log.Record(new PlanLeafQuery(features, ClosedForm: 1_000f, Scale: 500f, Measured: 950f, "ep-a", 2_500, 45_000));

        // 三条读不到的：一条实测 NaN、一条宽度不对、一条尺度为零。都该被丢掉，且原因留档。
        log.Record(new PlanLeafQuery(features, ClosedForm: 1_000f, Scale: 150f, Measured: float.NaN, "ep-a", 5_000, 45_000));
        log.Record(new PlanLeafQuery(new float[3], ClosedForm: 1_000f, Scale: 150f, Measured: 1_100f, "ep-a", 7_500, 45_000));
        log.Record(new PlanLeafQuery(features, ClosedForm: 600f, Scale: 0f, Measured: 1_100f, "ep-a", 10_000, 45_000));

        var examples = log.ToTrainingExamples();

        Assert.Equal(5, log.Count);
        Assert.Equal(2, examples.Length);
        Assert.Equal(3, log.Discarded);
        Assert.NotNull(log.FirstDiscardReason);

        // 保留的两条：**转换时已按 κ 截断**（0.8 → 0.25），符号保留，分组键原样带过去。
        // 截断放在转换而不是采集：日志要留原始读数，否则事后无法判断"模型弱"还是"κ 太小"。
        Assert.Equal(PlanResidualLabel.ClipRatio, examples[0].Target);
        Assert.Equal(-0.1f, examples[1].Target);
        Assert.Equal("ep-a", examples[0].EpisodeKey);
        Assert.Equal(PlanFeatures.Count, examples[0].Features.Length);
    }
}
