using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// <see cref="BardSongCutGate"/> 的回归：歌没到该切的时刻、或者切的不是周期里的下一首时，换歌不进候选域。
///
/// <para>
/// 手算预期：放浪神/贤者让出 2 秒（45 − 43），军神由周期推（120 − 43 − 43 = 34，让出 11 秒）。
/// 所以贤者唱到剩 2000 毫秒时才允许切军神，剩 2001 毫秒时不行。
/// </para>
/// </summary>
public sealed class BardSongCutGateTests
{
    private const long HorizonMs = 60_000;
    private const uint TargetObjectId = 7u;
    private const int MagesBallad = 114;
    private const int ArmysPaeon = 116;
    private const int WanderersMinuet = 3_559;
    private const int BurstShot = 16_495;

    [Fact]
    public void TheCutLeadsAreTheOnesOnTheCycle()
    {
        // 43 / 43 / 34 与它们的余量 2 / 2 / 11 秒，全部由周期常量推出。
        Assert.Equal(43_000, BardSongCycle.WanderersCutMs);
        Assert.Equal(43_000, BardSongCycle.MagesCutMs);
        Assert.Equal(34_000, BardSongCycle.ArmysCutMs);
        Assert.Equal(2_000, BardSongCycle.CutLeadMs(BardSong.WanderersMinuet));
        Assert.Equal(2_000, BardSongCycle.CutLeadMs(BardSong.MagesBallad));
        Assert.Equal(11_000, BardSongCycle.CutLeadMs(BardSong.ArmysPaeon));
    }

    [Fact]
    public void TheNextSongIsOnlyOfferedFromTheCutPointOn()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var next = Spec(ArmysPaeon);

        var full = Sing(kernel, MagesBallad, remainingMs: 45_000);
        Assert.False(BardSongCutGate.ShouldOffer(in full, in next));

        // 差一毫秒都不给：2001 还在 43 秒那首的中间。
        var justBefore = Sing(kernel, MagesBallad, remainingMs: 2_001);
        Assert.False(BardSongCutGate.ShouldOffer(in justBefore, in next));

        var due = Sing(kernel, MagesBallad, remainingMs: 2_000);
        Assert.True(BardSongCutGate.ShouldOffer(in due, in next));

        var overdue = Sing(kernel, MagesBallad, remainingMs: 500);
        Assert.True(BardSongCutGate.ShouldOffer(in overdue, in next));
    }

    [Fact]
    public void SkippingASongInTheCycleIsNotOffered()
    {
        // 贤者后面是军神，不是放浪神。跨着切会让整条轴相位错位。
        var kernel = new BardPlanningKernel(HorizonMs);
        var skipped = Spec(WanderersMinuet);

        var due = Sing(kernel, MagesBallad, remainingMs: 1_000);
        Assert.False(BardSongCutGate.ShouldOffer(in due, in skipped));
    }

    [Fact]
    public void StartingASongFromNoSongIsAlwaysOffered()
    {
        // 起唱不该被门挡住：没在唱歌时切歌门不参与。
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Bare(kernel);
        Assert.Equal(0, BardMechanics.SongOf(in state));

        // 主动填一个剩余值：缺这一槽时门本来就会放行，那样测不出"无歌"这条。
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, 45_000, 0, PlanFactStamp.Applied));
        Assert.True(BardSongCutGate.ShouldOffer(in state, Spec(MagesBallad)));
        Assert.True(BardSongCutGate.ShouldOffer(in state, Spec(ArmysPaeon)));
        Assert.True(BardSongCutGate.ShouldOffer(in state, Spec(WanderersMinuet)));
    }

    [Fact]
    public void TheGateNeverSpeaksAboutOtherActions()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var full = Sing(kernel, MagesBallad, remainingMs: 45_000);

        Assert.True(BardSongCutGate.ShouldOffer(in full, Spec(BurstShot)));
    }

    [Fact]
    public void AnUnreadableGaugeDoesNotBlockTheAction()
    {
        // 离线夹具未必填歌的剩余；"读不到"必须等于"不判"，否则那些路径会失去全部换歌。
        var bare = default(PlannerState);
        Assert.False(bare.TryGetGauge(PlanGaugeField.SongRemainingMs, out _));

        Assert.True(BardSongCutGate.ShouldOffer(in bare, Spec(ArmysPaeon)));
        Assert.True(BardSongCutGate.ShouldOffer(in bare, Spec(WanderersMinuet)));
    }

    [Fact]
    public void TheKernelDropsTheEarlyCutFromTheCandidateDomain()
    {
        // 端到端的那一条：候选域里没有军神，只有到点之后才出现。
        var kernel = new BardPlanningKernel(HorizonMs);
        var early = Sing(kernel, MagesBallad, remainingMs: 20_000);
        Assert.DoesNotContain(Candidates(kernel, early), action => action.ActionId == ArmysPaeon);

        var due = Sing(kernel, MagesBallad, remainingMs: 1_000);
        Assert.Contains(Candidates(kernel, due), action => action.ActionId == ArmysPaeon);
    }

    private static List<PlanAction> Candidates(BardPlanningKernel kernel, PlannerState state)
    {
        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(in state, buffer, out _);
        var list = new List<PlanAction>(count);
        for (var index = 0; index < count; index++)
            list.Add(buffer[index]);
        return list;
    }

    private static BardSong SongOf(int actionId) => actionId switch
    {
        MagesBallad => BardSong.MagesBallad,
        ArmysPaeon => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };

    private static BardActionSpec Spec(int actionId)
    {
        var spec = BardActionTable.Find(actionId);
        Assert.NotNull(spec);
        return spec!;
    }

    private static PlannerState Bare(BardPlanningKernel kernel)
    {
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(TargetObjectId, 1));
        return state;
    }

    private static PlannerState Sing(BardPlanningKernel kernel, int song, long remainingMs)
    {
        var state = Engaged(kernel);
        // 已经在唱同一首时不能再提交一次（复唱 120 秒），只改剩余。
        if (BardMechanics.SongOf(in state) != (int)SongOf(song))
        {
            state = Apply(kernel, state, song);

            // 换歌那一下自己也带动画锁：不推过去的话后面读到的每一发都是"锁还在跑"。
            var cleared = kernel.AdvanceTo(state, state.NowMs + 3_000, source: null, events: null);
            Assert.True(cleared.IsValid);
            state = cleared.NextState;
        }
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, (int)remainingMs, 0, PlanFactStamp.Applied));
        return state;
    }

    private static PlannerState Engaged(BardPlanningKernel kernel)
    {
        // 与绝峰门那套同一个起点：铺贤者、打一发、推进到 GCD 就绪。
        // 不这么做的话候选域里只剩"等待"——所有动作都还没到可提交的时机。
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(TargetObjectId, 1));
        state = Apply(kernel, state, 114);
        state = Apply(kernel, state, 7_406);
        var advanced = kernel.AdvanceTo(state, 9_000, source: null, events: null);
        Assert.True(advanced.IsValid);
        return advanced.NextState;
    }

    private static PlannerState Apply(BardPlanningKernel kernel, PlannerState state, int actionId)
    {
        var spec = Spec(actionId);
        var target = spec.IsGcd ? PlanTarget.EnemyOf(TargetObjectId, 1) : PlanTarget.Self;
        var action = PlanAction.Of(actionId, spec.Kind, target);
        Assert.True(kernel.Apply(state, action, source: null, out var next, out _));
        return next;
    }
}
