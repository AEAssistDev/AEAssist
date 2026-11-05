using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// <see cref="BardPitchPerfectGate"/> 的回归：诗心没攒满、又还来得及在切歌前再攒一层时，完美音调不进候选域。
///
/// <para>
/// 手算预期：完美音调吃全部诗心，威力分档 100 / 220 / 360（1 / 2 / 3 层）。放浪神期 3 层封顶，
/// 判据是"下一拍诗心（相距 <c>SongProcIntervalMs</c> = 3000）是否落在切歌点之前"。
/// </para>
/// </summary>
public sealed class BardPitchPerfectGateTests
{
    private const long HorizonMs = 60_000;
    private const uint TargetObjectId = 7u;
    private const int PitchPerfect = 7_404;
    private const int WanderersMinuet = 3_559;
    private const int MagesBallad = 114;
    private const int ApexArrow = 16_496;
    private const int BurstShot = 16_495;

    [Fact]
    public void TheGateIsAboutTheActionThatConsumesRepertoire()
    {
        // 判据取自事实表形状（对 repertoire 的负向 add），不写死 7404。
        Assert.True(Consumes(Spec(PitchPerfect)));
        Assert.False(Consumes(Spec(ApexArrow)));
        Assert.False(Consumes(Spec(BurstShot)));
    }

    [Fact]
    public void AFullStackIsAlwaysOffered()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Sing(kernel, WanderersMinuet, remainingMs: 40_000, repertoire: 3);

        Assert.True(BardPitchPerfectGate.ShouldOffer(in state, Spec(PitchPerfect)));
    }

    [Fact]
    public void BelowFullStackItWaitsWhileAnotherTickStillFits()
    {
        var kernel = new BardPlanningKernel(HorizonMs);

        // 还剩 40 秒、已唱 5 秒：下一拍在 3 秒后，离切歌点（剩 2 秒）还远得很 ⇒ 等。
        var early = Sing(kernel, WanderersMinuet, remainingMs: 40_000, repertoire: 2);
        Assert.False(BardPitchPerfectGate.ShouldOffer(in early, Spec(PitchPerfect)));

        // 只剩 4 秒（已唱 41 秒，下一拍在 1 秒后），切歌点在 2 秒后 ⇒ 下一拍赶得上，等。
        var borderline = Sing(kernel, WanderersMinuet, remainingMs: 4_000, repertoire: 2);
        Assert.False(BardPitchPerfectGate.ShouldOffer(in borderline, Spec(PitchPerfect)));
    }

    [Fact]
    public void AtTheCutPointItSpendsWhatItHas()
    {
        var kernel = new BardPlanningKernel(HorizonMs);

        // 只剩 2 秒 = 切歌点；这首歌不会再有下一拍 ⇒ 现在交。
        var due = Sing(kernel, WanderersMinuet, remainingMs: 2_000, repertoire: 2);
        Assert.True(BardPitchPerfectGate.ShouldOffer(in due, Spec(PitchPerfect)));

        // 只剩 1.5 秒：已过切歌点。
        var past = Sing(kernel, WanderersMinuet, remainingMs: 1_500, repertoire: 1);
        Assert.True(BardPitchPerfectGate.ShouldOffer(in past, Spec(PitchPerfect)));
    }

    [Fact]
    public void ASongWithoutRepertoireIsNotGated()
    {
        // 贤者不存诗心（上限 0）：这一门对它没有意义，交给 IsLegal。
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Sing(kernel, MagesBallad, remainingMs: 40_000, repertoire: 0);
        Assert.True(BardPitchPerfectGate.ShouldOffer(in state, Spec(PitchPerfect)));
    }

    [Fact]
    public void TheGateNeverSpeaksAboutOtherActions()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = Sing(kernel, WanderersMinuet, remainingMs: 40_000, repertoire: 1);

        Assert.True(BardPitchPerfectGate.ShouldOffer(in state, Spec(BurstShot)));
        Assert.True(BardPitchPerfectGate.ShouldOffer(in state, Spec(ApexArrow)));
    }

    [Fact]
    public void AnUnreadableGaugeDoesNotBlockTheAction()
    {
        var bare = default(PlannerState);
        Assert.False(bare.TryGetGauge(PlanGaugeField.Repertoire, out _));

        Assert.True(BardPitchPerfectGate.ShouldOffer(in bare, Spec(PitchPerfect)));
    }

    [Fact]
    public void TheKernelDropsTheLowStackShotFromTheCandidateDomain()
    {
        var kernel = new BardPlanningKernel(HorizonMs);

        var low = Sing(kernel, WanderersMinuet, remainingMs: 40_000, repertoire: 1);
        Assert.DoesNotContain(Candidates(kernel, low), action => action.ActionId == PitchPerfect);

        var full = Sing(kernel, WanderersMinuet, remainingMs: 40_000, repertoire: 3);
        Assert.Contains(Candidates(kernel, full), action => action.ActionId == PitchPerfect);
    }

    private static bool Consumes(BardActionSpec spec)
    {
        foreach (var effect in spec.GaugeEffects)
        {
            if (string.Equals(effect.Kind, "add", StringComparison.Ordinal)
                && string.Equals(effect.Field, "repertoire", StringComparison.Ordinal)
                && effect.Delta < 0)
                return true;
        }

        return false;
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
        PitchPerfect => BardSong.None,
        _ => BardSong.WanderersMinuet,
    };

    private static BardActionSpec Spec(int actionId)
    {
        var spec = BardActionTable.Find(actionId);
        Assert.NotNull(spec);
        return spec!;
    }

    private static PlannerState Sing(BardPlanningKernel kernel, int song, long remainingMs, int repertoire)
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
        Assert.True(state.SetGauge(PlanGaugeField.Repertoire, repertoire, 0, PlanFactStamp.Applied));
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
