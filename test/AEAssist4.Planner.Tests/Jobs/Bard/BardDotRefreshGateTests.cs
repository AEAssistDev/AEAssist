using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// DoT 续期门的判据。三条分支各钉一次：该续的必须还在，不该续的必须不在，
/// 而且"新挂"与"续期"必须分得开——把它们压成一个布尔，早起的开场双 DoT 会消失。
/// </summary>
public sealed class BardDotRefreshGateTests
{
    private const int CausticBite = 7_406;
    private const int Stormbite = 7_407;
    private const int IronJaws = 3_560;
    private const long HorizonMs = 60_000;

    /// <summary>
    /// **快照涨了、但离到期还远 ⇒ 不进候选域。**
    ///
    /// 手算：DoT 还剩 27 500 ms，窗口 8 000，倍率 1.15 / 1.0 = 1.15 &lt; 1.216 ⇒ 两条都不满足。
    /// 反方向确认（倍率 1.5 时又回来了）是必须的：只断言"不在"分不清
    /// "判据生效"与"这一发压根不在候选域里"。
    /// </summary>
    [Fact]
    public void AnEarlyRefreshWithNoSnapshotGainIsNotOffered()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = WithCausticBite(kernel, multiplierMilli: 1_000, remainingMs: 27_500, ragingMs: 0);
        Assert.False(Offers(kernel, state, CausticBite));

        // 同一状态，只是身上多一条能换到 1.15 倍快照的增益：仍然不到 1.216 的门槛。
        var weak = WithCausticBite(kernel, multiplierMilli: 1_000, remainingMs: 27_500, ragingMs: 20_000);
        Assert.False(Offers(kernel, weak, CausticBite));

        // 倍率 1.15 → 想超过 1.216 × 1.0 还不够。把旧快照压到 0.8 之后 1.15 / 0.8 = 1.44 > 1.216 ⇒ 该续。
        var gain = WithCausticBite(kernel, multiplierMilli: 800, remainingMs: 7_000, ragingMs: 20_000);
        Assert.True(Offers(kernel, gain, CausticBite), "a 1.44x snapshot inside the window must be offered");
    }

    /// <summary>
    /// **快断了 ⇒ 必须还在。** 剩余 2 500 ms（含一个动画锁的提前量）已经在
    /// <see cref="BardDotRefreshGate.RefreshDeadlineMs"/> 之内，不续就掉。
    /// </summary>
    [Fact]
    public void AnExpiringDotIsAlwaysOfferedEvenWithNoSnapshotGain()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = WithCausticBite(kernel, multiplierMilli: 1_000, remainingMs: 2_500, ragingMs: 0);
        Assert.True(Offers(kernel, state, CausticBite));
    }

    /// <summary>
    /// **新挂的不是续期 ⇒ 一律放行。** 目标身上没有那条 DoT 时，
    /// 烈毒咬箭 / 狂风蚀箭是在补缺口，挡掉它会让 DoT 真的掉光。
    ///
    /// 这条同时钉住"只续期"与"动作名"无关：伶牙俐齿只续期，但烈毒咬箭在
    /// 目标身上已有烈毒时**也是**续期——第一版按动作名判，搜索就改用烈毒去续，
    /// clip 一模一样（实测伶牙 21 → 4、烈毒 2 → 17，clip 只从 190 降到 133）。
    /// </summary>
    [Fact]
    public void ApplyingAMissingDotIsAlwaysOfferedButRefreshingAnExistingOneIsNot()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var bare = WithTarget(kernel);
        Assert.True(Offers(kernel, bare, CausticBite), "seeding a missing DoT is not a refresh");

        var applied = WithCausticBite(kernel, multiplierMilli: 1_000, remainingMs: 27_500, ragingMs: 0);
        Assert.False(Offers(kernel, applied, CausticBite), "re-applying the same DoT early is a refresh");

        // 另一条 DoT 仍然没有 ⇒ 它照样该进候选域（两条 DoT 各自独立）。
        Assert.True(Offers(kernel, applied, Stormbite));
    }

    /// <summary>
    /// 伶牙俐齿一次续两条：只要有一条能换到更高快照，这一发就该在。
    ///
    /// 判据是"任一条值得"，不是"全部值得"：两条 DoT 的剩余时常各走各的，
    /// 要求同时满足会让"烈毒快断了、狂风还早"这个最常见的交接点被挡掉。
    /// </summary>
    [Fact]
    public void IronJawsIsOfferedWhenEitherDotIsWorthRefreshing()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = WithBothDots(kernel, causticRemainingMs: 2_500, stormRemainingMs: 27_500);
        Assert.True(Offers(kernel, state, IronJaws));

        var both = WithBothDots(kernel, causticRemainingMs: 27_500, stormRemainingMs: 27_500);
        Assert.False(Offers(kernel, both, IronJaws));
    }


    /// <summary>
    /// **开场的第二发烈毒咬箭必须被挡住。** 实测（2026-11-05）`trace` 里
    /// `2600ms caustic-bite` 之后 `5100ms` 又打了一发烈毒咬箭，剩余 42.5 秒——
    /// 那是整场最大的一笔 clip，也是唯一一处"没有换到任何快照"的浪费。
    /// </summary>
    [Fact]
    public void TheOpenerDoubleApplyIsNotOffered()
    {
        var kernel = new BardPlanningKernel(HorizonMs);
        var state = WithTarget(kernel);
        Apply(kernel, ref state, Stormbite);
        Advance(kernel, ref state, 2_500);
        Apply(kernel, ref state, CausticBite);
        Advance(kernel, ref state, 5_000);
        Assert.False(Offers(kernel, state, CausticBite));
    }

    private static void Advance(BardPlanningKernel kernel, ref PlannerState state, long toMs)
    {
        var advanced = kernel.AdvanceTo(state, toMs, source: null, events: null);
        Assert.True(advanced.IsValid, $"advancing to {toMs} must succeed");
        state = advanced.NextState;
    }

    private static void Apply(BardPlanningKernel kernel, ref PlannerState state, int actionId)
    {
        var action = PlanAction.Of(actionId, PlanActionKind.Gcd, PlanTarget.EnemyOf(7u, 1));
        Assert.True(kernel.Apply(state, action, out var next, out _), $"applying {actionId} must succeed");
        state = next;
    }

    private static bool Offers(BardPlanningKernel kernel, PlannerState state, int actionId)
    {
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, buffer, out _);
        for (var index = 0; index < count; index++)
        {
            if (buffer[index].ActionId == actionId)
                return true;
        }

        return false;
    }

    /// <summary>只有一个可打目标、自己身上没有任何增益的起点。</summary>
    private static PlannerState WithTarget(BardPlanningKernel kernel)
    {
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7u, 1));
        return state;
    }

    /// <summary>
    /// 目标身上挂着一条剩 <paramref name="remainingMs"/> 的烈毒咬箭，快照锁在
    /// <paramref name="multiplierMilli"/>；<paramref name="ragingMs"/> &gt; 0 时自己身上再挂一条猛者强击
    /// （倍率 1.15），用来造"新快照比旧快照高"的情形。
    /// </summary>
    private static PlannerState WithCausticBite(
        BardPlanningKernel kernel, int multiplierMilli, long remainingMs, long ragingMs)
    {
        var state = WithTarget(kernel);
        if (ragingMs > 0)
            BardMechanics.TryApplyStatus(
                ref state,
                new GeneratedFactAppliedStatus(125u, ragingMs, 1, false, 0f, 0L, 0, "self", "none", false, "none", null),
                state.NowMs,
                PlanTargetId.None,
                BardMechanics.PlanStatusBonus.At(in state, state.NowMs));
        ApplyDot(ref state, 1_200u, multiplierMilli, remainingMs);
        return state;
    }

    private static PlannerState WithBothDots(
        BardPlanningKernel kernel, long causticRemainingMs, long stormRemainingMs)
    {
        var state = WithTarget(kernel);
        ApplyDot(ref state, 1_200u, 1_000, causticRemainingMs);
        ApplyDot(ref state, 1_201u, 1_000, stormRemainingMs);
        return state;
    }

    private static void ApplyDot(ref PlannerState state, uint statusId, int multiplierMilli, long remainingMs)
    {
        var enemyIndex = state.IndexOfEnemy(PlanTargetId.For(7u, 1));
        var slotIndex = -1;
        for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
        {
            if (!state.Enemies[enemyIndex].Statuses[index].IsUsed)
            {
                slotIndex = index;
                break;
            }
        }

        Assert.True(slotIndex >= 0, "the fixture needs a free enemy status slot");
        var expiresAtMs = state.NowMs + remainingMs;
        state.Enemies[enemyIndex].Statuses[slotIndex].StatusId = statusId;
        state.Enemies[enemyIndex].Statuses[slotIndex].Stamp = PlanFactStamp.Applied;
        state.Enemies[enemyIndex].Statuses[slotIndex].RefreshDotUntil(
            expiresAtMs,
            stacks: 1,
            PlanFactStamp.Applied,
            state.NowMs,
            multiplierMilli,
            criticalHitRateMilli: 0,
            criticalHitMultiplierMilli: 1_600,
            directHitRateMilli: 0,
            directHitMultiplierMilli: 1_250);
    }
}
