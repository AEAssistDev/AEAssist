using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// S1 的口径门：证明「结算层缺口 G1」不能靠在 <c>TransitionReward</c> 里加存量项来补。
///
/// <para>
/// 世界收益口径是**分段结算**：动作改变的存量由后续区间的被动累积与后续动作的直伤兑现。
/// 把同一份存量差再折进动作那一步，在覆盖到兑现点的视界下就是双算；在短视界下
/// 则等于拿估值补视界外那段，而契约要求短视界用 <c>IsTruncated</c> 如实报下界。
/// </para>
/// </summary>
public sealed class RewardStockDeltaTests
{
    private const int HeavyShot = 97;

    [Fact]
    public void ACompletedHorizonAlreadySettlesTheRefreshDelta()
    {
        // 旧快照只剩 5 跳；刷新后重置成 15 跳，倍率都锁在 1.0。
        var before = RewardLedgerTests.StateWithDot(multiplierMilli: 1_000, expiresAtMs: 15_000);
        var after = before.Clone();
        after.Enemies[0].Statuses[0].RefreshDotUntil(
            expirationAtMs: 45_000,
            stacks: 1,
            stamp: PlanFactStamp.Applied,
            lockedAtMs: 0,
            damageMultiplierMilli: 1_000,
            criticalHitRateMilli: 0,
            criticalHitMultiplierMilli: 1_600,
            directHitRateMilli: 0,
            directHitMultiplierMilli: 1_250);

        var settledByTheWorld = BardRewardModel.PassiveValueOver(after, 0, 60_000)
                                - BardRewardModel.PassiveValueOver(before, 0, 60_000);
        var foldedDelta = BardDotValuation.RefreshDamageDelta(
            ticks: 5,
            tickPotency: BardDotValuation.CausticTickPotency,
            mNow: 1f,
            mOld: 1f,
            maxTicks: BardDotValuation.DotFullTicks);

        Assert.False(float.IsNaN(settledByTheWorld));
        Assert.False(float.IsNaN(foldedDelta));
        Assert.Equal(foldedDelta, settledByTheWorld, 3);
        // 两者是同一个量：后续区间的 passive 已经把它结算过一次。
        // 再把 Delta 折进 TransferReward，就是在同一条轨迹上收两次。
    }

    [Fact]
    public void RewardOfTransitionDoesNotReadTheAfterState()
    {
        var kernel = new BardPlanningKernel(120_000);
        var before = kernel.CreateStart();
        var action = PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(kernel.IsLegal(before, action, out var why), why);
        Assert.True(kernel.Apply(before, action, out var after, out var landedAtMs));

        var world = kernel.RewardOfTransition(before, action, after, before.NowMs, landedAtMs);
        var legacy = BardRewardModel.TransitionReward(before, action, before.NowMs, landedAtMs);

        Assert.Equal(legacy, world, 6);
    }
}
