using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 时间轴进内核。
///
/// <para>
/// 这一组钉的是判据本身，不是读数：一条"20 000 ms 后升空 8 000 ms"的声明，
/// 在投影之前对内核完全不存在——`IsLegal` 只看当前帧，于是"这一发会不会落在窗里"
/// 这个问题问不出来。用例分别回答：
/// </para>
/// <list type="number">
/// <item><description>投影把窗口写进了状态，且时刻经过时基换算（不是直接照搬帧时刻）；</description></item>
/// <item><description>时间轴缺席、或没有时间轴时基时，一格都不写——这是"无轴路径逐位不变"的地基；</description></item>
/// <item><description>`IsLegal` 按生效时刻拒绝落在窗里的动作；</description></item>
/// <item><description>等待跨越整个锁行动窗时被拒，而"等到它开"与"等到它关之后"两端都合法。</description></item>
/// </list>
/// </summary>
public sealed class BardTimelineKernelTests
{
    [Fact]
    public void TheProjectionWritesTheWindowAtTheTimelineClockNotTheFrameClock()
    {
        // 时间轴的 t=0 是战斗开始；本帧在战斗开始后 5 000 ms，而帧采样时刻刻意取一个
        // 完全不同的数（123 456），这样"用了哪条时钟"在读数上就能分辨。
        var timeline = new BardTimeline(
            [new TimelineSegment(20_000, 28_000, TimelineWindowFlags.Untargetable)],
            fightEndMs: null,
            targets: [],
            dotBlacklist: []);

        var facts = new BardState
        {
            NowMs = 123_456,
            TimelineElapsedMs = 5_000,
        };

        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = kernel.CreateStart();
        var result = BardTimelineProjection.Project(ref state, timeline, in facts);

        Assert.Equal(1, result.Written);
        Assert.Equal(0, result.Dropped);
        Assert.Equal(1, state.TimelineEventCount);

        var slot = state.TimelineEvents[0];
        Assert.Equal(PlanTimelineEventKind.UntargetableWindow, slot.Kind);
        // 20 000 是时间轴口径 ⇒ 帧口径 = 20 000 + (123 456 - 5 000) = 138 456。
        Assert.Equal(138_456, slot.AtMs);
        Assert.Equal(146_456, slot.EndMs);
        Assert.True(slot.Stamp.IsReliable);
    }

    [Fact]
    public void TheDeclaredFightEndFillsTheScalarAsAnEstimateButADeclarationThatPassedStaysUnknown()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var facts = new BardState { NowMs = 123_456, TimelineElapsedMs = 5_000 };

        // 声明总长 390 000 换算到规划时基：390 000 + (123 456 - 5 000) = 508 456。
        var declared = new BardTimeline(
            [],
            fightEndMs: 390_000,
            targets: [],
            dotBlacklist: []);
        var state = kernel.EmptyUnknown();
        state.NowMs = facts.NowMs;
        var result = BardTimelineProjection.Project(ref state, declared, in facts);

        Assert.Equal(1, result.Written);
        Assert.Equal(508_456, state.CombatEndMs);
        var slot = state.TimelineEvents[0];
        Assert.Equal(PlanTimelineEventKind.CombatEnd, slot.Kind);
        Assert.Equal(508_456, slot.AtMs);
        // 来源必须是推断：轴的总长是**估计**，不是观测到的击杀时刻，硬可行性不认它。
        Assert.Equal(PlanFactStamp.Estimated, slot.Stamp);
        Assert.Equal(PlanFactOrigin.Inferred, slot.Stamp.Origin);
        Assert.False(slot.Stamp.IsReliable);

        // 声明已经过去（重放/实战比轴长）：估计没应验，编码仍是未知，也不写事件。
        var passed = new BardTimeline([], fightEndMs: 4_000, targets: [], dotBlacklist: []);
        var late = kernel.EmptyUnknown();
        late.NowMs = facts.NowMs;
        _ = BardTimelineProjection.Project(ref late, passed, in facts);
        Assert.Equal(PlannerClock.UnknownMs, late.CombatEndMs);
        Assert.Equal(0, late.TimelineEventCount);

        // 没有终点声明（空轴、或轴没写总长）：保持未知——不是把视界写进来。
        var unknown = kernel.EmptyUnknown();
        unknown.NowMs = facts.NowMs;
        _ = BardTimelineProjection.Project(ref unknown, BardTimeline.Empty, in facts);
        Assert.Equal(PlannerClock.UnknownMs, unknown.CombatEndMs);

        var noLength = new BardTimeline(
            [new TimelineSegment(20_000, 28_000, TimelineWindowFlags.Untargetable)],
            fightEndMs: null,
            targets: [],
            dotBlacklist: []);
        var noEnd = kernel.EmptyUnknown();
        noEnd.NowMs = facts.NowMs;
        _ = BardTimelineProjection.Project(ref noEnd, noLength, in facts);
        Assert.Equal(PlannerClock.UnknownMs, noEnd.CombatEndMs);
    }

    [Fact]
    public void AnEmptyTimelineWritesNothingSoTheNoTimelinePathIsUnchanged()
    {
        var facts = new BardState { NowMs = 7_000, TimelineElapsedMs = 7_000 };
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = kernel.CreateStart();

        var result = BardTimelineProjection.Project(ref state, BardTimeline.Empty, in facts);

        Assert.Equal(0, result.Written);
        Assert.Equal(0, state.TimelineEventCount);
        Assert.False(result.HasMilestone);
    }

    [Fact]
    public void WithoutATimelineClockNothingIsProjectedBecauseAGuessedOffsetMovesTheWindow()
    {
        var timeline = new BardTimeline(
            [new TimelineSegment(20_000, 28_000, TimelineWindowFlags.Untargetable)],
            fightEndMs: null,
            targets: [],
            dotBlacklist: []);

        // `TimelineElapsedMs` 缺失：宁可一格不写，也不拿 `ElapsedMs` 猜一个偏移。
        var facts = new BardState { NowMs = 7_000, TimelineElapsedMs = null };
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = kernel.CreateStart();

        var result = BardTimelineProjection.Project(ref state, timeline, in facts);

        Assert.Equal(0, result.Written);
        Assert.Equal(0, state.TimelineEventCount);
    }

    [Fact]
    public void TheKernelRejectsTheActionAtItsEffectiveInstantNotAtTheFrameInstant()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = ReadyToAct(in kernel, nowMs: 138_000);

        // 窗口从 138 400 起。当前时刻还在窗外。
        state.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.UntargetableWindow,
            AtMs = 138_400,
            EndMs = 146_400,
            Subject = PlanTargetId.None,
            Stamp = PlanFactStamp.Observed,
        };
        state.TimelineEventCount = 1;

        // 烈毒咬箭（7406）是带目标 DoT 的 GCD，`RequiresHostileTarget` 为真，
        // 才会走到那条按目标判的不可选中门。纯伤害的 BurstShot 不带 `side=target` 的状态，
        // 内核会先以"不接受敌对目标"拒掉，测不到这一层。
        const int CausticBite = 7406;

        // 瞬发动作：生效时刻 == 当前时刻，落在窗外 ⇒ 合法。
        Assert.True(
            kernel.IsLegal(state, PlanAction.Of(CausticBite, PlanActionKind.Gcd, EnemyTarget()), out var quickReason),
            quickReason);

        // 把当前时刻推到窗口内：同一条动作现在应当被拒。
        state.NowMs = 139_000;
        Assert.False(kernel.IsLegal(state, PlanAction.Of(CausticBite, PlanActionKind.Gcd, EnemyTarget()), out var reason));
        Assert.Contains("untargetable window", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void WaitingAcrossAnActionLockIsRejectedButStoppingAtItsEdgeIsFine()
    {
        var kernel = new BardPlanningKernel(long.MaxValue);
        var state = ReadyToAct(in kernel, nowMs: 10_000);

        state.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.ActionLockWindow,
            AtMs = 12_000,
            EndMs = 20_000,
            Subject = PlanTargetId.None,
            Stamp = PlanFactStamp.Observed,
        };
        state.TimelineEventCount = 1;

        // 等到锁开始那一刻：合法（两段相接不相交）。
        Assert.True(kernel.IsLegal(state, PlanAction.Wait(12_000), out var edgeReason), edgeReason);

        // 等到锁中间：不合法。
        Assert.False(kernel.IsLegal(state, PlanAction.Wait(15_000), out var midReason));
        Assert.Contains("action-lock window", midReason, StringComparison.Ordinal);

        // 等到锁结束之后：仍然跨过了整段锁，不合法。
        //
        // 这条容易写反——"等到它解了再打"听起来是在躲避锁，但代价是整段锁都要空等，
        // 而锁期间本来就不能出手，所以这段等待没有任何信息价值。真正的"不跨界"只有两种：
        // 停在锁开始，或者从锁之后才开始等。
        Assert.False(kernel.IsLegal(state, PlanAction.Wait(20_500), out var acrossReason));
        Assert.Contains("action-lock window", acrossReason, StringComparison.Ordinal);

        // 锁已经过去之后再等：起点在锁之后，不相交 ⇒ 合法。
        state.NowMs = 20_100;
        Assert.True(kernel.IsLegal(state, PlanAction.Wait(21_000), out var lateReason), lateReason);
    }

    private static PlanTarget EnemyTarget() => PlanTarget.EnemyOf(7UL, 1);

    /// <summary>一份"GCD 就绪、动画锁已过、面前有一个可打敌人"的状态。</summary>
    private static PlannerState ReadyToAct(in BardPlanningKernel kernel, long nowMs)
    {
        var state = kernel.CreateStart();
        state.NowMs = nowMs;
        state.GcdRemainingMs = 0;
        state.GcdDurationMs = 2_500;
        state.AnimationLockRemainingMs = 0;
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(7UL, 1),
            Hp = 1_000_000,
            MaxHp = 1_000_000,
            HasKnownHp = true,
            IsTargetable = true,
            HitboxRadiusMilliYalms = 0,
            DistanceMilliYalms = 0,
            EstimatedRemainingLifeMs = PlanEnemySlot.UnknownRemainingLifeMs,
            Stamp = PlanFactStamp.Applied,
        };
        state.EnemyCount = 1;
        return state;
    }
}

