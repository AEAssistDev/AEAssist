using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 策略接缝的验收网：换一个 <see cref="IPolicyProvider"/> 实现，候选域与约束集不动，只有选中项变。
///
/// <para>
/// 这条测试钉的是"选择规则不在架构里"这个结构事实：两组 resolver 用同一帧、同一份约束集、同一次
/// <c>GreedyCandidates.Collect</c>，唯一差别是注入的策略实例。如果哪天有人把裁决顺序写回解析器，
/// 两组读数就会一起变，这里立刻红。
/// </para>
/// </summary>
public sealed class BardPolicySeamTests
{
    /// <summary>
    /// 同一帧下：两个策略看到**同一个**候选域，却交出不同的动作。
    ///
    /// <para>
    /// 前半句证明候选生成不认识策略（`LastCandidateCount` 相等）；后半句证明策略真的在裁决
    /// （默认贪心取最大 Gain，反向策略取最小 Gain，两者在域里都非空时必须不同）。
    /// </para>
    /// </summary>
    [Fact]
    public void SwappingThePolicyChangesTheChoiceAndLeavesTheCandidateDomainAlone()
    {
        var frame = BuildFrame(nowMs: 3_000);
        var greedy = NewResolver(new GreedyPolicy());
        var reversed = NewResolver(new SmallestGainPolicy());

        Resolve(greedy, frame);
        Resolve(reversed, frame);

        // 候选域是同一个：同一个内核、同一份状态、同一个车道。
        Assert.True(greedy.LastCandidateCount > 1, "the fixture must offer more than one GCD candidate");
        Assert.Equal(greedy.LastCandidateCount, reversed.LastCandidateCount);

        // 裁决不同：最大 Gain 与最小 Gain 在多于一个候选时必须落在不同的动作上。
        Assert.True(greedy.HasGcd);
        Assert.True(reversed.HasGcd);
        Assert.NotEqual(greedy.LastGcd, reversed.LastGcd);
    }

    /// <summary>反向选择规则：取最小 Gain（并列取目录序号大者）。只服务上面那条接缝测试。</summary>
    private sealed class SmallestGainPolicy : IPolicyProvider
    {
        /// <inheritdoc/>
        public bool TrySelect(
            in PlannerState state,
            ReadOnlySpan<GreedyCandidate> candidates,
            PlanActionKind lane,
            in WeaveCapacityFact weave,
            out GreedyCandidate choice)
        {
            choice = default;
            if (candidates.Length == 0)
                return false;

            var selected = candidates[0];
            for (var index = 1; index < candidates.Length; index++)
            {
                var candidate = candidates[index];
                if (candidate.Gain < selected.Gain
                    || (candidate.Gain == selected.Gain && candidate.Ordinal > selected.Ordinal))
                {
                    selected = candidate;
                }
            }

            choice = selected;
            return true;
        }
    }

    private static BardResolver NewResolver(IPolicyProvider policy) =>
        new(
            new BardObservation(),
            new BardControl(),
            new BardSessionMemory(),
            new BardRecoveryController(),
            new BardDiagnostics(),
            new PlanConstraintSet(),
            policy: policy);

    private static void Resolve(BardResolver resolver, ICombatFrame frame)
    {
        var config = new BardResolverConfig { Timeline = BardTimeline.Empty };
        resolver.ResolveGcd(frame, context: null, in config);
    }

    /// <summary>一格刚转好、单体目标在场、没有任何 DoT 的帧（GCD 候选多于一条）。</summary>
    private static ICombatFrame BuildFrame(long nowMs)
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = nowMs;
        harness.Gauge = new JobGaugePayload(JobGaugeKind.Bard, 1, new BardGauge(
            BardSong.None,
            0,
            0,
            0,
            BardCoda.None,
            BardCoda.None,
            BardCoda.None));

        harness.ConfigureActions([.. BardActions.Catalog.Entries.Select(entry => new ActionSamplerEntry(
            entry.Key,
            entry.CanonicalId,
            (byte)entry.Kind,
            (byte)entry.TargetCompatibility,
            entry.RequiresReplacementResolution))]);

        harness.Entities.Clear();
        harness.Entities.Add(new EntitySnapshot(
            7, 1, CombatEntityCategory.Hostile, default, 1, 0, null, null, null, null,
            IsTargetable: true, IsHostile: true, IsDead: false, InCombat: true,
            CurrentHp: 1_000_000, MaxHp: 1_000_000, CurrentMp: 0, MaxMp: 0, CurrentTargetObjectId: null));

        harness.Statuses.Clear();

        ICombatFrame captured = null!;
        Assert.True(harness.Publish(frame =>
        {
            captured = frame with
            {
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
                    ClosedForCycle: false),
            };
        }));
        return captured;
    }
}
