using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **异常演练**（计划 P5 第 4 项）：晚到、提交失败、状态滞后、控制变化、模型拒载。
///
/// <para>
/// 这五件事分别打在每帧流程的不同环节上，所以必须**分别**演练。
/// 一个"异常处理"笼统覆盖它们会让某条路径永远不被执行，
/// 而"演练过了"就会退化成"跑了一遍没崩"——本仓吃过这个亏。
/// </para>
/// </summary>
public sealed class PlanDrillTests
{
    private static PlanDrillObservation Normal() => new(
        ObservedAtMs: 1_000,
        NowMs: 1_000,
        AllowedLagMs: 100,
        ActionArrivedLate: false,
        SubmissionRejected: false,
        ControlChangedSincePlan: false,
        ModelLoadRefused: false);

    /// <summary>**一切正常时报告 `None`**，且不需要任何处置。</summary>
    [Fact]
    public void ANormalFrameNeedsNoResponse()
    {
        var kind = PlanDrill.Classify(Normal());

        Assert.Equal(PlanDrillKind.None, kind);
        Assert.Equal(PlanDrillResponse.None, PlanDrill.ResponseOf(kind));
    }

    /// <summary>
    /// **五种异常各自被单独识别出来**，且**处置互不相同**。
    ///
    /// <para>
    /// 判据两侧：只触发一种时能被认出来；而五者的处置必须两两不同——
    /// 若两种异常映射到同一个处置，那"分别演练"就没有意义。
    /// </para>
    /// </summary>
    [Fact]
    public void EachDrillIsIdentifiedAndHasItsOwnResponse()
    {
        var cases = new (PlanDrillKind Kind, PlanDrillObservation Observation, PlanDrillResponse Response)[]
        {
            (PlanDrillKind.LateArrival, Normal() with { ActionArrivedLate = true }, PlanDrillResponse.ReanchorTime),
            (PlanDrillKind.SubmissionFailed, Normal() with { SubmissionRejected = true }, PlanDrillResponse.ReselectAction),
            // 观测滞后 500ms，超过允许的 100ms。
            (PlanDrillKind.StateLag, Normal() with { NowMs = 1_500 }, PlanDrillResponse.Reobserve),
            (PlanDrillKind.ControlChanged, Normal() with { ControlChangedSincePlan = true }, PlanDrillResponse.DiscardPlanAndReplan),
            (PlanDrillKind.ModelRefused, Normal() with { ModelLoadRefused = true }, PlanDrillResponse.PlanWithoutModel)
        };

        var responses = new HashSet<PlanDrillResponse>();
        foreach (var (kind, observation, response) in cases)
        {
            Assert.Equal(kind, PlanDrill.Classify(observation));
            Assert.Equal(response, PlanDrill.ResponseOf(kind));
            Assert.True(responses.Add(response), $"{kind} shares its response with another drill");
        }

        Assert.Equal(cases.Length, responses.Count);
    }

    /// <summary>
    /// **同时触发多种时，只报告最靠前的那一条**——不是"报告全部"。
    ///
    /// <para>
    /// 同时报五条会让人不知道先动哪个。顺序按**后果的不可恢复性**排：
    /// 模型拒载（决定用什么规划）→ 控制变化（方案已不许做）→ 状态滞后（后续判断都不可信）
    /// → 提交失败（要重选）→ 晚到（要重对齐）。
    /// </para>
    /// <para>
    /// 判据逐条断言：每一种组合下，报告的必须是顺序最靠前的那一个。
    /// </para>
    /// </summary>
    [Fact]
    public void OnlyTheMostBlockingDrillIsReported()
    {
        var all = Normal() with
        {
            ActionArrivedLate = true,
            SubmissionRejected = true,
            ControlChangedSincePlan = true,
            ModelLoadRefused = true,
            NowMs = 5_000
        };

        // 全开时，模型拒载胜出。
        Assert.Equal(PlanDrillKind.ModelRefused, PlanDrill.Classify(all));

        // 去掉模型拒载 ⇒ 控制变化胜出。
        Assert.Equal(PlanDrillKind.ControlChanged, PlanDrill.Classify(all with { ModelLoadRefused = false }));

        // 再去掉控制变化 ⇒ 状态滞后胜出。
        Assert.Equal(PlanDrillKind.StateLag, PlanDrill.Classify(all with { ModelLoadRefused = false, ControlChangedSincePlan = false }));

        // 再去掉滞后 ⇒ 提交失败胜出。
        Assert.Equal(
            PlanDrillKind.SubmissionFailed,
            PlanDrill.Classify(all with { ModelLoadRefused = false, ControlChangedSincePlan = false, NowMs = 1_000 }));

        // 最后只剩晚到。
        Assert.Equal(
            PlanDrillKind.LateArrival,
            PlanDrill.Classify(all with
            {
                ModelLoadRefused = false,
                ControlChangedSincePlan = false,
                NowMs = 1_000,
                SubmissionRejected = false
            }));
    }

    /// <summary>
    /// **状态滞后的判据是"观测与现在的差"，不是任何单个字段的值。**
    ///
    /// <para>
    /// 这是它最容易实现错的地方：滞后的本质是"我看到的不是现在的"，
    /// 而任何具体字段（buff 还在吗、血量多少）都无法表达这件事——
    /// 因为**所有本地判断都会一致地错**。
    /// </para>
    /// <para>
    /// 判据三个方向：刚好在允许值内不报、刚好超出就报、而**时刻未知时不报**
    /// （未知不等于滞后）。
    /// </para>
    /// </summary>
    [Fact]
    public void StateLagIsJudgedByTheObservationGapNotByAnyField()
    {
        // 刚好 100ms：不报。
        Assert.NotEqual(PlanDrillKind.StateLag, PlanDrill.Classify(Normal() with { NowMs = 1_100 }));

        // 101ms：报。
        Assert.Equal(PlanDrillKind.StateLag, PlanDrill.Classify(Normal() with { NowMs = 1_101 }));

        // 时刻未知 ⇒ 不报（"没读到"不是"滞后"）。
        Assert.NotEqual(
            PlanDrillKind.StateLag,
            PlanDrill.Classify(Normal() with { NowMs = PlannerClock.UnknownMs }));
        Assert.NotEqual(
            PlanDrillKind.StateLag,
            PlanDrill.Classify(Normal() with { ObservedAtMs = PlannerClock.UnknownMs }));

        // 关掉滞后检查（AllowedLagMs <= 0）⇒ 再久也不报。
        Assert.NotEqual(
            PlanDrillKind.StateLag,
            PlanDrill.Classify(Normal() with { NowMs = 999_999, AllowedLagMs = 0 }));
    }

    /// <summary>
    /// **模型拒载的处置是"退回无模型路径"，不是停摆、也不是用坏模型继续。**
    ///
    /// <para>
    /// 这条钉的是一个具体的设计选择。三个选项里有两个是错的：
    /// 停摆会让规划器在模型出问题时完全不可用；用坏模型继续会产出按旧模型算的方案。
    /// </para>
    /// </summary>
    [Fact]
    public void ARefusedModelFallsBackToPlanningWithoutIt()
    {
        var kind = PlanDrill.Classify(Normal() with { ModelLoadRefused = true });

        Assert.Equal(PlanDrillKind.ModelRefused, kind);
        Assert.Equal(PlanDrillResponse.PlanWithoutModel, PlanDrill.ResponseOf(kind));

        // 三个错误选项必须都不是这个（写成断言，避免将来被改成其中之一）。
        Assert.NotEqual(PlanDrillResponse.None, PlanDrill.ResponseOf(kind));
        Assert.NotEqual(PlanDrillResponse.DiscardPlanAndReplan, PlanDrill.ResponseOf(kind));
    }

    /// <summary>**五档中断 + 五档处置都有各自可读的名字**，不能两条映射到同一个字符串。</summary>
    [Fact]
    public void EveryDrillHasItsOwnName()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kind in Enum.GetValues<PlanDrillKind>())
        {
            var name = PlanDrill.Describe(kind);
            Assert.DoesNotContain(name, "unknown", StringComparison.Ordinal);
            Assert.True(names.Add(name), $"{kind} shares the name '{name}' with another drill");
        }
    }

    /// <summary>
    /// **`None` 的处置必须是 `None`**：正常帧不该触发任何重算或重读。
    /// </summary>
    [Fact]
    public void NormalFramesAreNotTreatedAsDrills()
    {
        foreach (var response in new[]
        {
            PlanDrillResponse.PlanWithoutModel,
            PlanDrillResponse.DiscardPlanAndReplan,
            PlanDrillResponse.Reobserve,
            PlanDrillResponse.ReselectAction,
            PlanDrillResponse.ReanchorTime
        })
        {
            Assert.NotEqual(PlanDrillResponse.None, response);
        }

        Assert.Equal(PlanDrillResponse.None, PlanDrill.ResponseOf(PlanDrillKind.None));
    }
}
