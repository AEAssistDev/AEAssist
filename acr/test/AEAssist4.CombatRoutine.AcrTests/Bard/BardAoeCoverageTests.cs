using System.Numerics;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;
namespace AEAssist4.CombatRoutine.Tests.Bard;

/// 两层执行面的群体口径：覆盖数什么时候进收益、预拉标志什么时候置上。
/// AoE 按"以某个敌人为圆心能打到几个"的贪心覆盖数定价，投影层折进 `PlanEnemySlot.AoeCoverage`；
/// 这里钉 L1 把那个数乘进收益，以及单人场景下读数逐位不变。
public sealed class BardAoeCoverageTests
{
    /// 覆盖 3 个敌人时收益是覆盖 1 个时的 3 倍，于是压得过 220 的填充 GCD。
    /// 只断言比值与胜负、不钉具体威力：威力档位属于事实表，钉死会让换表时无意义地红。
    [Fact]
    public void TheCoverageMultipliesTheGainOfAnAreaAction()
    {
        var single = CollectActionGain(BardAction.Ladonsbite, targets: 1);
        var crowded = CollectActionGain(BardAction.Ladonsbite, targets: 3);

        Assert.True(single > 0f, "the area action must be a legal candidate even on a single target");
        Assert.Equal(3f, crowded / single, precision: 3);
    }

    /// 敌人挤在一起时群体技能才进得了 GCD 车道，只有一个人时进不了——覆盖数真的改变了选择。
    /// 参照物是单目标下贪心实际会选的那一发（新鲜的 DoT 或填充），不是写死的动作名。
    [Fact]
    public void ClusteredTargetsMakeTheAreaActionWinTheGcd()
    {
        Assert.NotEqual(BardAction.Ladonsbite, ResolveGcdAction(targets: 1));
        Assert.Equal(BardAction.Ladonsbite, ResolveGcdAction(targets: 5));
    }

    /// 预拉窗里的首发带 `PrePull`：倒计时归零前宿主只接受显式标了预拉的意图，
    /// 漏掉这个标志整段预铺就无效。
    [Fact]
    public void TheFirstActionCarriesThePrePullFlagDuringTheCountdown()
    {
        var inCountdown = ResolveGcd(prePullOpenMs: 1_500, countdownRemainingMs: 1_500);
        Assert.True(inCountdown.Intent.PrePull, "an action handed out inside the pre-pull window must carry PrePull");

        var inCombat = ResolveGcd(prePullOpenMs: null, countdownRemainingMs: null);
        Assert.False(inCombat.Intent.PrePull, "outside the countdown nothing may be marked pre-pull");
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    private static float CollectActionGain(BardAction wanted, int targets)
    {
        var resolver = NewResolver();
        var frame = BuildFrame(nowMs: 3_000, targets, prePullOpenMs: null, countdownRemainingMs: null);
        var config = NewConfig();
        resolver.ResolveGcd(frame, context: null, in config);

        var state = resolver.CurrentState;
        var kernel = new BardPlanningKernel(long.MaxValue);
        var buffer = new GreedyCandidate[GreedyCandidates.Capacity];
        var count = GreedyCandidates.Collect(
            kernel, in state, PlanActionKind.Gcd, BardConstraintScope.None, buffer, out _);

        for (var index = 0; index < count; index++)
        {
            if (buffer[index].Catalog == wanted)
                return buffer[index].Gain;
        }

        return 0f;
    }

    private static BardAction ResolveGcdAction(int targets)
    {
        var result = ResolveGcd(prePullOpenMs: null, countdownRemainingMs: null, targets);
        var key = result.Intent.ActionKey.Value;
        foreach (var entry in BardActions.Catalog.Entries)
        {
            if (string.Equals(entry.Key.Value, key, StringComparison.Ordinal)
                && BardActions.TryFindByCanonicalId(entry.CanonicalId, out var action))
            {
                return action;
            }
        }

        throw new Xunit.Sdk.XunitException("the resolver handed out an action that is not in the catalog: " + key);
    }

    private static ResolverResult ResolveGcd(
        long? prePullOpenMs,
        long? countdownRemainingMs,
        int targets = 1)
    {
        var resolver = NewResolver();
        var frame = BuildFrame(3_000, targets, prePullOpenMs, countdownRemainingMs);
        var config = NewConfig();
        return resolver.ResolveGcd(frame, context: null, in config);
    }

    private static BardResolver NewResolver() =>
        new(
            new BardObservation(),
            new BardControl(),
            new BardSessionMemory(),
            new BardRecoveryController(),
            new BardDiagnostics(),
            new PlanConstraintSet());

    private static BardResolverConfig NewConfig() => new()
    {
        Timeline = BardTimeline.Empty,
        IronJawsSafetyMs = 0,
    };

    /// 一格刚转好、<paramref name="targets"/> 个敌对实体挤在主目标周围的帧。
    /// 位置必须给：覆盖数用 `AoeCircle` 圆判定，没有坐标恒为 0，三个敌人与一个敌人会同答案。
    private static ICombatFrame BuildFrame(
        long nowMs,
        int targets,
        long? prePullOpenMs,
        long? countdownRemainingMs)
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = nowMs;
        harness.Gauge = new JobGaugePayload(JobGaugeKind.Bard, 1, new BardGauge(
            BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None));

        harness.ConfigureActions([.. BardActions.Catalog.Entries.Select(entry => new ActionSamplerEntry(
            entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution))]);

        harness.Entities.Clear();
        for (var index = 0; index < targets; index++)
        {
            harness.Entities.Add(new EntitySnapshot(
                (ulong)(7 + index), 1, CombatEntityCategory.Hostile,
                new Vector3(0f, 0f, index * 1f), 0.5f, 0f,
                null, null, null, null,
                IsTargetable: true, IsHostile: true, IsDead: false, InCombat: true,
                CurrentHp: 1_000_000, MaxHp: 1_000_000, CurrentMp: 0, MaxMp: 0, CurrentTargetObjectId: null));
        }

        harness.CurrentTarget = new CurrentTargetSnapshot(7);
        harness.Statuses.Clear();

        ICombatFrame captured = null!;
        Assert.True(harness.Publish(frame =>
        {
            captured = frame with
            {
                Encounter = frame.Encounter with
                {
                    InCombat = countdownRemainingMs is null,
                    CountdownRemainingMs = countdownRemainingMs,
                },
                ExecutionWindow = new ExecutionWindow(
                    GcdCycle: 1,
                    GcdDurationMs: 2_500,
                    GcdRemainingMs: 0,
                    GcdQueueOpenMs: 0,
                    AnimationLockRemainingMs: 0,
                    EstimatedLatencyMs: 0,
                    SafetyMarginMs: 0,
                    WeaveLockBudgetMs: 600,
                    WeavesThatFit: 2,
                    AllowedWeaves: 2,
                    ConfirmedWeaveCount: 0,
                    SubmittedWeaveReservations: 0,
                    SubmittedReservations: 0,
                    RemainingWeaveCapacity: 2,
                    CanSubmitGcd: true,
                    OgcdQueueOpen: true,
                    CanSubmitOgcd: true,
                    SecondHalfOpen: false,
                    ClosedForCycle: false,
                    PrePullOpenMs: prePullOpenMs),
            };
        }));
        return captured;
    }
}
