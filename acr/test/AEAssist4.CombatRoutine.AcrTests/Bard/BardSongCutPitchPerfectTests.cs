using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 排班强交歌切之前的依赖序：诗心 ≥ 1 恰好赶上切歌时，本槽先兑现完美音调，歌切留到同一 GCD 的下一槽；
/// 换歌会清空 <see cref="PlanGaugeField.Repertoire"/>，而完美音调是它唯一的出口。
/// 全部走真的 <see cref="BardScheduler"/> + <see cref="BardPlanningKernel"/> + <see cref="BardScheduleArbiter"/>：
/// 判据在仲裁层，两条宿主（生产 <c>BardResolver</c> 与训练器 <c>RoutineHost</c>）拿到同一份答案。
/// </summary>
public class BardSongCutPitchPerfectTests
{
    private static readonly uint WanderersMinuetStep = 3_559;
    private static readonly uint MagesBalladStep = 114;
    private static readonly uint ArmysPaeonStep = 116;

    // 歌轴钉在"放浪神 → 贤者"这一刀上：诗心只在放浪神期间打得出去，这一刀是规则唯一生效处；
    // 军神段提前量与出厂一致（9 500），于是反推出 1 500 的让位预算。
    private static readonly SchedulePlan SongAxisPlan = new()
    {
        SongAxis =
        [
            new SongAxisStep(WanderersMinuetStep, 2_000),
            new SongAxisStep(MagesBalladStep, 2_000),
            new SongAxisStep(ArmysPaeonStep, 9_500),
        ],
        BurstHead = [],
    };

    // 本 GCD 还剩两格（先交诗心、后交歌切）才让位；两发都落在同一个 GCD 里，歌轴一格都不后移。
    [Fact]
    public void TwoRemainingWeaveSlotsYieldToPitchPerfect()
    {
        var scheduler = Open(weaveSlots: 2, out var state, out var kernel);

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out var catalog, out var weave, out var step));

        // 这一帧交出去的是诗心，不是歌；织入时点照旧 Asap（宿主只收这个）。
        Assert.Equal(BardAction.PitchPerfect, catalog);
        Assert.Equal(BardActions.Of(BardAction.PitchPerfect).CanonicalId, step.ActionId);
        Assert.Equal(WeaveTiming.Asap, weave);

        // 两条宿主都按 `NoteSubmitted(step)` 记账：歌轴那边不该留下"这一刀已交"的痕迹，也不该多记一段搁置。
        scheduler.NoteSubmitted(in step);
        Assert.True(scheduler.SongCutDeferred(in state));
        Assert.Equal(0, scheduler.SongBlockCount);

        // 让位要记账：这一刀吃掉 600 毫秒余量（= PP 的动画锁），且不会超过表的歌轴余量。
        Assert.Equal(BardScheduler.SongCutDeferCostMs, scheduler.SongCutDeferralSpentMs);
        Assert.True(scheduler.SongCutDeferralSpentMs <= scheduler.SongCycleSlackMs);
    }

    // 同一 GCD 内两发：诗心先（第一格），歌切后（第二格）。动画锁期间 oGCD 车道关闭，第二发落在 600ms 后。
    [Fact]
    public void PitchPerfectThenTheCutShareOneGcd()
    {
        var scheduler = Open(weaveSlots: 2, out var state, out var kernel);

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out var catalog, out _, out var step));
        Assert.Equal(BardAction.PitchPerfect, catalog);
        scheduler.NoteSubmitted(in step);

        // 600ms 之后：动画锁放开车道，这一格只剩一格，GCD 还剩 400ms。
        state.NowMs = 10_600;
        state.WeaveSlotsAvailable = 1;
        state.GcdRemainingMs = 400;

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out catalog, out _, out step));
        Assert.Equal(BardAction.MagesBallad, catalog);
        Assert.Equal(MagesBalladStep, step.ActionId);

        // 顺序与"同一个 GCD"都由时刻定死：10 000 起拍、10 600 收尾，都在 2 500ms 的格子里。
        Assert.InRange(state.NowMs, 10_000L, 10_000L + state.GcdDurationMs);
    }

    // 只剩一格时交给切歌：歌切是硬时限，给诗心会让歌轴后移一个织入槽且没有余量兜住。
    [Fact]
    public void TheLastWeaveSlotCutsTheSongAsBefore()
    {
        var scheduler = Open(weaveSlots: 1, out var state, out var kernel);

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out var catalog, out _, out var step));

        Assert.Equal(BardAction.MagesBallad, catalog);
        Assert.Equal(MagesBalladStep, step.ActionId);
        Assert.False(scheduler.SongCutDeferred(in state));
        Assert.Equal(0, scheduler.SongBlockCount);
    }

    [Fact]
    public void NoWeaveSlotLeftCutsTheSongAsBefore()
    {
        // 槽满：内核连歌都判成"本帧没有织入槽"，这一帧什么都不交，也别记让位。
        var scheduler = Open(weaveSlots: 0, out var state, out var kernel);

        Assert.False(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out _, out _, out _));

        Assert.False(scheduler.SongCutDeferred(in state));
    }

    [Fact]
    public void NoWeaveCapacityReadingCutsTheSongAsBefore()
    {
        // 宿主没报容量（夹具、教师、离线标签）时不许据此让位；两格本是可以让位的形状，所以测的是读数缺失本身。
        var scheduler = Open(weaveSlots: 2, out var state, out var kernel, capacityKnown: false);

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out var catalog, out _, out _));

        Assert.Equal(BardAction.MagesBallad, catalog);
    }

    [Fact]
    public void AnUntargetableTargetCutsTheSongAsBefore()
    {
        // 诗心是伤害：目标不可选中时兑现等于白交，换歌优先（歌不能等）。
        var scheduler = Open(weaveSlots: 2, out var state, out var kernel, actionable: false);

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out var catalog, out _, out _));

        Assert.Equal(BardAction.MagesBallad, catalog);
    }

    [Fact]
    public void TheCutIsNotDeferredWhenTheSongWouldLapseFirst()
    {
        // 歌只剩 1.5 秒、本 GCD 还剩 2 秒：让位会把切歌推到歌没了之后，所以不让。
        var scheduler = Open(weaveSlots: 2, out var state, out var kernel);

        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, 1_500, 0, PlanFactStamp.Observed));
        state.GcdRemainingMs = 2_000;

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out var catalog, out _, out _));

        Assert.Equal(BardAction.MagesBallad, catalog);
    }

    [Fact]
    public void EverySongGetsOneDeferralAtMost()
    {
        var scheduler = Open(weaveSlots: 2, out var state, out var kernel);

        // 第一首（放浪神）让一次。
        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out var catalog, out _, out var step));
        Assert.Equal(BardAction.PitchPerfect, catalog);
        scheduler.NoteSubmitted(in step);

        // 同一首第二次到点：直接切（上界 = 一首一次）。
        state.NowMs = 10_100;
        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out catalog, out _, out step));
        Assert.Equal(BardAction.MagesBallad, catalog);

        // 这一刀真的切出去了：歌换了 ⇒ 让位机会复位。
        scheduler.NoteSubmitted(in step);
        Assert.True(state.SetGauge(PlanGaugeField.ActiveSong, (int)BardSong.MagesBallad, 0, PlanFactStamp.Observed));
        state.NowMs = 10_200;
        scheduler.Observe(in state);
        Assert.False(scheduler.SongCutDeferred(in state));

        // 轴转回放浪神：新的一首又拿到一次让位机会（诗心仍在、本格仍是两格）。
        Assert.True(state.SetGauge(PlanGaugeField.ActiveSong, (int)BardSong.WanderersMinuet, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.Repertoire, 1, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, 2_373, 0, PlanFactStamp.Observed));
        state.NowMs = 10_300;
        state.WeaveSlotsAvailable = 2;
        scheduler.Observe(in state);

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out catalog, out _, out _));
        Assert.Equal(BardAction.PitchPerfect, catalog);
    }

    // 毫秒上界：每让一刀后移一个动画锁（600ms），余量 1 500 只付得起两刀，第三刀必须被拒。
    // 这里用"预算已花 1 200、本首还没让过"的形状直接定位到预算这一条。
    [Fact]
    public void TheThirdDeferralInACycleIsRefused()
    {
        // 轴首曲换成军神：这样"回到放浪神"不是新的一圈，预算不会被复位。
        var plan = new SchedulePlan
        {
            SongAxis =
            [
                new SongAxisStep(ArmysPaeonStep, 9_500),
                new SongAxisStep(WanderersMinuetStep, 2_000),
                new SongAxisStep(MagesBalladStep, 2_000),
            ],
            BurstHead = [],
        };
        var scheduler = Open(weaveSlots: 2, out var state, out var kernel, plan: plan);
        Assert.Equal(1_500, scheduler.SongCycleSlackMs);
        Assert.Equal(600, BardScheduler.SongCutDeferCostMs);

        // 本圈前两首各让过一次（共 1 200），本首（放浪神）自己还没让过。
        scheduler.NoteSongCutDeferred(in state);

        state.NowMs = 10_100;
        SingAndArm(ref state, BardMechanics.SongMagesBallad, repertoire: 1, songRemainingMs: 2_373);
        scheduler.Observe(in state);
        scheduler.NoteSongCutDeferred(in state);
        Assert.Equal(1_200, scheduler.SongCutDeferralSpentMs);

        state.NowMs = 10_200;
        SingAndArm(ref state, BardMechanics.SongWanderersMinuet, repertoire: 1, songRemainingMs: 2_373);
        state.WeaveSlotsAvailable = 2;
        scheduler.Observe(in state);

        // 本首没让过、本格两格、目标可打、歌也不先断档——唯一不成立的就是预算。
        Assert.False(scheduler.SongCutDeferred(in state));
        Assert.False(scheduler.CanDeferSongCut(BardScheduler.SongCutDeferCostMs));

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out var catalog, out _, out var step));
        Assert.Equal(BardAction.MagesBallad, catalog);
        Assert.Equal(MagesBalladStep, step.ActionId);

        // 被拒的这一次不记账：花掉的不变、也没有把这一刀算成搁置。
        Assert.Equal(1_200, scheduler.SongCutDeferralSpentMs);
        Assert.Equal(0, scheduler.SongBlockCount);
        Assert.True(scheduler.SongCutDeferralSpentMs <= scheduler.SongCycleSlackMs);
    }

    // 余量 0 的排班一律不让：没有余量就没有位移空间。
    [Fact]
    public void AZeroSlackTableNeverDefers()
    {
        var legacy = new SchedulePlan
        {
            SongAxis =
            [
                new SongAxisStep(WanderersMinuetStep, 2_000),
                new SongAxisStep(MagesBalladStep, 2_000),
                new SongAxisStep(ArmysPaeonStep, 11_000),
            ],
            BurstHead = [],
        };
        var scheduler = Open(weaveSlots: 2, out var state, out var kernel, plan: legacy);

        Assert.Equal(0, scheduler.SongCycleSlackMs);
        Assert.False(scheduler.CanDeferSongCut(BardScheduler.SongCutDeferCostMs));

        Assert.True(BardScheduleArbiter.TryForce(
            scheduler, kernel, in state, out var catalog, out _, out var step));

        Assert.Equal(BardAction.MagesBallad, catalog);
        Assert.Equal(MagesBalladStep, step.ActionId);
        Assert.False(scheduler.SongCutDeferred(in state));
        Assert.Equal(0, scheduler.SongCutDeferralSpentMs);
    }

    // 起始状态：唱放浪神、诗心 1 层、本首剩 2 373 毫秒（提前量 2000 + 织入余量 800），目标可打。
    private static BardScheduler Open(
        int weaveSlots,
        out PlannerState state,
        out BardPlanningKernel kernel,
        bool capacityKnown = true,
        bool actionable = true,
        SchedulePlan? plan = null)
    {
        kernel = new BardPlanningKernel(120_000);
        state = kernel.CreateStart();
        state.NowMs = 10_000;
        state.GcdDurationMs = 2_500;
        state.GcdRemainingMs = 1_000;
        state.WeaveCapacityKnown = capacityKnown;
        state.WeaveSlotsAvailable = weaveSlots;

        // 唱歌会清诗心与歌计时，所以顺序不能反：先唱，再写诗心与剩余。
        SingAndArm(ref state, BardMechanics.SongWanderersMinuet, repertoire: 1, songRemainingMs: 2_373);

        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(400UL, 1),
            IsTargetable = actionable,
            IsInvulnerable = false,
            HasKnownHp = true,
            Hp = 1_000_000,
            MaxHp = 1_000_000,
            Stamp = PlanFactStamp.Observed,
        };
        state.EnemyCount = 1;

        var scheduler = new BardScheduler(plan ?? SongAxisPlan, BardPolicyParameters.Default);
        scheduler.Observe(in state);
        return scheduler;
    }

    private static void SingAndArm(ref PlannerState state, int song, int repertoire, int songRemainingMs)
    {
        BardMechanics.SingSong(ref state, song, 0);
        Assert.True(state.SetGauge(PlanGaugeField.SongRemainingMs, songRemainingMs, 0, PlanFactStamp.Observed));
        Assert.True(state.SetGauge(PlanGaugeField.Repertoire, repertoire, 0, PlanFactStamp.Observed));
    }
}
