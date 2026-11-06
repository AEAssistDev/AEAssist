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
/// **防御类零威力 oGCD 的硬性规则**：不训练，两条来源各钉一遍（血量阈值 / 时间轴命令）。
///
/// <para>
/// 为什么必须有这组测试：这五件动作威力为 0，<see cref="BardExpectedGain"/> 给不出正数，
/// <see cref="GreedyExecutor"/> 在 oGCD 车道上又要求收益大于 0——没有硬性规则时它们**永远**不出手
/// （影子对照里"五件防御动作全灭"就是这条）。于是"规则真的生效"与"规则不许硬来"都必须钉住。
/// </para>
/// <para>
/// 每条都成对：该交时必须交得出，不该交时必须交不出来。只测前一半的话，一个永远交内丹的实现也能通过。
/// </para>
/// </summary>
public sealed class TwoLayerDefensiveTests
{
    private const int HostileObjectId = 7;

    [Fact]
    public void TheHpThresholdFiresSecondWindWhenThePlayerIsLow()
    {
        // 阈值 30、自身 25：交内丹。
        var (resolver, control) = NewResolver(ReleaseEverything);

        var result = Resolve(resolver, control, Frame(playerHpPercent: 25), defensiveHpPercent: 30);

        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.True(resolver.HasOgcd);
        Assert.Equal(BardAction.SecondWind, resolver.LastOgcd);
        Assert.Equal(1, resolver.DefensiveOverrides);
    }

    [Fact]
    public void TheHpThresholdStaysOutOfTheWayWhenThePlayerIsHealthy()
    {
        // 同一阈值、自身 90：规则不命中，走正常的收益选择，不交内丹。
        var (resolver, control) = NewResolver(ReleaseEverything);

        Resolve(resolver, control, Frame(playerHpPercent: 90), defensiveHpPercent: 30);

        Assert.False(resolver.HasOgcd && resolver.LastOgcd == BardAction.SecondWind);
        Assert.Equal(0, resolver.DefensiveOverrides);
    }

    [Fact]
    public void SwitchingTheThresholdOffDisablesTheRule()
    {
        // 0 = 玩家把这条规则关掉：同样 10% 血也不交内丹。
        var (resolver, control) = NewResolver(ReleaseEverything);

        Resolve(resolver, control, Frame(playerHpPercent: 10), defensiveHpPercent: 0);

        Assert.False(resolver.HasOgcd && resolver.LastOgcd == BardAction.SecondWind);
        Assert.Equal(0, resolver.DefensiveOverrides);
    }

    [Fact]
    public void ATimelineRequestIsHonoredEvenAtFullHealth()
    {
        // 时间轴请求只看"有人要求下一格交这件"，与血线无关：满血也得交行吟。
        var (resolver, control) = NewResolver(ReleaseEverything);
        control.Advance(3_000);
        control.RequestDefensive(BardAction.Troubadour, 3_000, 3_000);

        var result = Resolve(resolver, control, Frame(playerHpPercent: 100), defensiveHpPercent: 30);

        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.Equal(BardAction.Troubadour, resolver.LastOgcd);
        Assert.Equal(1, resolver.DefensiveOverrides);
    }

    [Fact]
    public void AnExpiredTimelineRequestIsNotHonored()
    {
        // 请求窗口只有三秒：过了有效期就不该再影响决策。
        var (resolver, control) = NewResolver(ReleaseEverything);
        control.Advance(3_000);
        control.RequestDefensive(BardAction.Troubadour, 3_000, 3_000);

        Resolve(resolver, control, Frame(nowMs: 6_500, playerHpPercent: 100), defensiveHpPercent: 30);

        Assert.False(resolver.HasOgcd && resolver.LastOgcd == BardAction.Troubadour);
        Assert.Equal(0, resolver.DefensiveOverrides);
    }

    [Fact]
    public void TheRequestWinsOverTheHpThreshold()
    {
        // 两条来源同时命中：外部意图（时间轴写的时刻）优先于血线规则。
        var (resolver, control) = NewResolver(ReleaseEverything);
        control.Advance(3_000);
        control.RequestDefensive(BardAction.Troubadour, 3_000, 3_000);

        Resolve(resolver, control, Frame(playerHpPercent: 10), defensiveHpPercent: 30);

        Assert.Equal(BardAction.Troubadour, resolver.LastOgcd);
    }

    [Fact]
    public void TheRuleNeverFiresWhileTheActionIsBanned()
    {
        // 内丹被玩家列进禁用名单：候选域里没有它，规则不许硬来——这一格交别的动作。
        var (resolver, control) = NewResolver(ReleaseEverything);
        control.ApplySettings(
            burstDisabled: false,
            dotDisabled: false,
            banned: 1UL << (int)BardAction.SecondWind);

        Resolve(resolver, control, Frame(playerHpPercent: 10), defensiveHpPercent: 30);

        Assert.False(resolver.HasOgcd && resolver.LastOgcd == BardAction.SecondWind);
        Assert.Equal(0, resolver.DefensiveOverrides);
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    // 全部 Fire 组关、全部 Release 组开：L1 只在释放组里按 Gain 选（等于"纯贪心"）。
    // 本组测试只关心防御规则有没有抢到这一格，位图故意保持最朴素的那一份。
    private static BardDirectiveSource ReleaseEverything =>
        static (in PlannerState _, PlanActionKind _) => BardDirective.ReleaseEverything;

    private static (BardTwoLayerResolver Resolver, BardControl Control) NewResolver(BardDirectiveSource directive)
    {
        var control = new BardControl();
        var constraints = new PlanConstraintSet();
        control.Constraints = constraints;

        BardTwoLayerResolver resolver = new(
            new BardObservation(),
            control,
            new BardSessionMemory(),
            new BardRecoveryController(),
            new BardDiagnostics(),
            constraints,
            net: null,
            directiveSource: directive);

        return (resolver, control);
    }

    private static ResolverResult Resolve(
        BardTwoLayerResolver resolver,
        BardControl control,
        ICombatFrame frame,
        int defensiveHpPercent)
    {
        _ = control;
        var config = new BardTwoLayerConfig
        {
            Timeline = BardTimeline.Empty,
            IronJawsSafetyMs = 0,
            DefensiveHpPercent = defensiveHpPercent,
        };

        return resolver.ResolveOgcd(frame, context: null, in config);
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

