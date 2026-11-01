using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 歌为什么不被方案选中：判据是"授予机制在跑、但估值里没有它"。
///
/// <para>
/// 这一组守的是一条**曾经被写错两次**的机制说明。在线搜索的估值在 <c>V</c> 读不到时退回
/// <see cref="BardRewardModel.HorizonScore"/>，而它只结算"已经挂上的 DoT 在剩余区间跳多少"。
/// 于是有人（包括本仓的文档）推断"45 秒视界里根本没有诗心判定边界，所以诗心是 0"。
/// <b>那个推断是错的</b>：判定边界一直在跑（3 秒一次、45 秒里 14 次、灵魂之声 0 → 55）。
/// 真实原因是授予出来的东西是<b>存量资源</b>，只会在后续被花掉时才变成收益，
/// 而"后续怎么花"属于契约点名不许猜的"还没做的决策"。
/// </para>
/// <para>
/// 两条断言合起来才钉住这件事：<b>只钉住"机制在跑"会让人以为是漏接，
/// 只钉住"估值看不见"会让人以为机制坏了</b>。
/// </para>
/// </summary>
public sealed class BardSongValuationTests
{
    private const int WanderersMinuet = 3559;
    private const long HorizonMs = 45_000L;

    [Fact]
    public void TheSongGrantsRepertoireAndSoulVoiceInsideTheHorizon()
    {
        var cold = StartState();
        var sung = Sing(in cold);

        Assert.Equal(BardMechanics.SongWanderersMinuet, BardMechanics.SongOf(in sung));

        var walked = WalkToHorizon(in sung);
        Assert.Equal(HorizonMs, walked.NowMs);
        // 3 000 ms 一次判定、严格早于歌时长 ⇒ 3 000..42 000 共 14 次。
        Assert.Equal(14, BardMechanics.GaugeOf(in walked, PlanGaugeField.GlobalProcTicks));
        Assert.True(
            BardMechanics.GaugeOf(in walked, PlanGaugeField.SoulVoice) > 0,
            "the song granted no soul voice at all — the grant machinery is not running");
    }

    [Fact]
    public void TheGrantsNeverShowUpInTheHeuristicOrTheTerminalValue()
    {
        var cold = StartState();
        var sung = Sing(in cold);

        // 授予机制跑完之后，剩余区间里"已经挂上的 DoT"仍然是 0 跳 ⇒ 两个状态同价。
        //
        // **必须把两个状态都走到同一个时刻再比**：刚唱完那一刻灵魂之声还是 0（判定要 3 秒后才开始），
        // 拿那一刻比等于在比"两个都还是 0"，什么也证明不了。走到 45 000 之后一边攒了 55 点，
        // 若估值把存量算进去，这里的等号就会断。
        var walkedCold = WalkToHorizon(in cold);
        var walkedSung = WalkToHorizon(in sung);
        Assert.Equal(walkedSung.NowMs, walkedCold.NowMs);
        Assert.True(BardMechanics.GaugeOf(in walkedSung, PlanGaugeField.SoulVoice) > 0);
        Assert.Equal(0, BardMechanics.GaugeOf(in walkedCold, PlanGaugeField.SoulVoice));
        var toMs = walkedSung.NowMs + HorizonMs;
        Assert.Equal(
            BardRewardModel.HorizonScore(in walkedCold, toMs),
            BardRewardModel.HorizonScore(in walkedSung, toMs));
        Assert.Equal(
            BardRewardModel.PassiveValueOver(in walkedCold, walkedCold.NowMs, toMs),
            BardRewardModel.PassiveValueOver(in walkedSung, walkedSung.NowMs, toMs));
        // V 依旧读不到（歌不会让"未来"变得可算）。
        Assert.True(float.IsNaN(BardRewardModel.TerminalValue(in sung, HorizonMs)));
        // 歌自身在即时收益上也恒为 0（`potency = 0`、不挂 DoT）。
        var song = PlanAction.Of(WanderersMinuet, PlanActionKind.Ogcd, PlanTarget.Self);
        Assert.Equal(0f, BardRewardModel.TransitionReward(in cold, in song, cold.NowMs, cold.NowMs + 2_500));
    }

    private static PlannerState StartState()
    {
        var bard = new BardPlanningKernel(120_000);
        var state = bard.CreateStart();
        // `CreateStart()` 不建敌人（DoT 与带敌动作全部不在候选域里）——
        // 这一条与歌无关，但不加的话任何"比较两个状态的估值"都退化成 23 个无目标动作。
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    private static PlannerState Sing(in PlannerState start)
    {
        var kernel = new BardPlanningKernel(120_000);
        var song = PlanAction.Of(WanderersMinuet, PlanActionKind.Ogcd, PlanTarget.Self);
        Assert.True(kernel.Apply(in start, in song, out var next, out _), "the song was rejected");
        return next;
    }

    private static PlannerState WalkToHorizon(in PlannerState start)
    {
        var kernel = new BardPlanningKernel(120_000);
        var walk = start;
        var none = PlanRandomOutcome.None;
        for (var atMs = 3_000L; atMs <= HorizonMs; atMs += 3_000)
        {
            var from = walk;
            var step = kernel.AdvanceTo(in from, atMs, in none, null);
            Assert.True(step.IsValid, $"advance to {atMs} was rejected: {step.Reason}");
            walk = step.NextState;
        }

        return walk;
    }
}
