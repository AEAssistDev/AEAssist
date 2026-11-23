using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 诗人防御命令只选择当前可用的职业动作。
///
/// <para>
/// 为什么必须有这组测试：这五件动作威力为 0，<see cref="BardExpectedGain"/> 给不出正数，
/// <see cref="GreedyPolicy"/> 在 oGCD 车道上又要求收益大于 0——没有硬性规则时它们永远不出手
/// （影子对照里"五件防御动作全灭"就是这条）。于是"规则真的生效"与"规则不许硬来"都必须钉住。
/// </para>
/// <para>
/// 每条都成对：该交时必须交得出，不该交时必须交不出来。只测前一半的话，一个永远交内丹的实现也能通过。
/// </para>
/// </summary>
public sealed class BardDefensiveRuleTests
{
    private const int HostileObjectId = 7;

    [Fact]
    public void ATimelineRequestIsHonoredEvenAtFullHealth()
    {
        // 时间轴请求只看"有人要求下一格交这件"，与血线无关：满血也得交行吟。
        var (resolver, control) = NewResolver();
        control.Advance(3_000);
        control.RequestDefensive(BardAction.Troubadour, 3_000, 3_000);

        var result = resolver.ResolveOgcd(Frame(playerHpPercent: 100), null, new BardResolverConfig());

        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.Equal(BardAction.Troubadour, resolver.LastOgcd);
        Assert.Equal(1, resolver.DefensiveOverrides);
    }

    [Fact]
    public void AnExpiredTimelineRequestIsNotHonored()
    {
        // 请求窗口只有三秒：过了有效期就不该再影响决策。
        var (resolver, control) = NewResolver();
        control.Advance(3_000);
        control.RequestDefensive(BardAction.Troubadour, 3_000, 3_000);

        resolver.ResolveOgcd(Frame(nowMs: 6_500, playerHpPercent: 100), null, new BardResolverConfig());

        Assert.False(resolver.HasOgcd && resolver.LastOgcd == BardAction.Troubadour);
        Assert.Equal(0, resolver.DefensiveOverrides);
    }

    [Fact]
    public void TheRoutineDoesNotCastFrameworkOwnedSecondWind()
    {
        var (resolver, control) = NewResolver();
        control.Advance(3_000);
        control.RequestDefensive(BardAction.SecondWind, 3_000, 3_000);

        resolver.ResolveOgcd(Frame(playerHpPercent: 10), null, new BardResolverConfig());

        Assert.False(resolver.HasOgcd && resolver.LastOgcd == BardAction.SecondWind);
        Assert.Equal(0, resolver.DefensiveOverrides);
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    private static (BardResolver Resolver, BardControl Control) NewResolver()
    {
        var control = new BardControl();
        var constraints = new PlanConstraintSet();
        control.Constraints = constraints;

        BardResolver resolver = new(
            new BardObservation(),
            control,
            new BardSessionMemory(),
            new BardRecoveryController(),
            new BardDiagnostics(),
            constraints);

        return (resolver, control);
    }

    /// <summary>一格刚转好、两个织入槽都在、目标可攻击的帧；只改玩家血量。</summary>
    private static ICombatFrame Frame(int playerHpPercent, long nowMs = 3_000)
    {
        var harness = new HeadlessCombatHarness { NowMs = nowMs };
        harness.Player = harness.Player!.Value with
        {
            CurrentHp = (uint)(playerHpPercent * 1_000),
            MaxHp = 100_000,
        };

        // 动作状态表必须喂进去：空表会让所有动作以"no charge left in the recast group"被拒。
        harness.ConfigureActions([.. BardActions.Catalog.Entries.Select(entry => new ActionSamplerEntry(
            entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution))]);

        // 目标要显式声明敌对且存活：`FrameQuery.HasAttackableTarget` 要求 `IsHostile == true`。
        harness.Entities.Clear();
        harness.Entities.Add(new EntitySnapshot(
            HostileObjectId, 1, CombatEntityCategory.Hostile, default, 1, 0, null, null, null, null,
            IsTargetable: true, IsHostile: true, IsDead: false, InCombat: true,
            CurrentHp: 1_000_000, MaxHp: 1_000_000, CurrentMp: 0, MaxMp: 0, CurrentTargetObjectId: null));
        harness.CurrentTarget = new CurrentTargetSnapshot(HostileObjectId);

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

