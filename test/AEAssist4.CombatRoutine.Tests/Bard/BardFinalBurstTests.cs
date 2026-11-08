using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Contracts;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 终局爆发（`BardFinalBurst`）的判据矩阵。
///
/// <para>
/// 用户 2026-11-08 第 4 条：副本快结束时攒着的资源要尽快花，"快结束"大部分情况就是**主要敌对目标
/// 快死了**；而多首领副本里前面几场首领死亡时**不许**进终局爆发，所以 `FinalEncounter` 一旦是
/// `false` 就整条否掉。这里逐条钉住，免得以后把"快死了"改成"血量低于 X"时顺手把多首领的护栏拆了。
/// </para>
/// </summary>
public sealed class BardFinalBurstTests
{
    /// <summary>主目标预计 6 秒后死亡 → 开闸。</summary>
    [Fact]
    public void ATargetAboutToDieOpensTheFinalBurst()
    {
        Assert.True(BardFinalBurst.ShouldEnter(Target(remainingLifeMs: 6_000, hp: 40), finalEncounter: null));
    }

    /// <summary>
    /// 用户 2026-11-08（第二次更正）：终局爆发是**急救**，窗口就是 7 秒；8 秒以上一律按正常循环，
    /// 不提前铺、不提前清资源。这条钉住窗口只许是急救尺度，别再被放宽成"提前开爆发"。
    /// </summary>
    [Fact]
    public void TheWindowIsAnEmergencyDumpNotAPlanningWindow()
    {
        Assert.Equal(7_000, BardFinalBurst.WindowMs);
        Assert.True(BardFinalBurst.ShouldEnter(Target(remainingLifeMs: BardFinalBurst.WindowMs, hp: 40), finalEncounter: null));
        Assert.False(BardFinalBurst.ShouldEnter(Target(remainingLifeMs: BardFinalBurst.WindowMs + 1, hp: 40), finalEncounter: null));
        Assert.False(BardFinalBurst.ShouldEnter(Target(remainingLifeMs: 25_000, hp: 40), finalEncounter: null));
    }

    /// <summary>还剩 60 秒 → 不开闸（窗口不能提前开）。</summary>
    [Fact]
    public void ATargetWithTimeLeftKeepsTheResources()
    {
        Assert.False(BardFinalBurst.ShouldEnter(Target(remainingLifeMs: 60_000, hp: 10), finalEncounter: null));
        Assert.False(BardFinalBurst.ShouldEnter(Target(remainingLifeMs: BardFinalBurst.WindowMs + 1, hp: 10), finalEncounter: null));
    }

    /// <summary>读不到剩余寿命时退回血量判据（阈值按队伍人数缩放：单人 15 %、4 人 6 %、8 人 2 %）。</summary>
    [Fact]
    public void WithoutALifeEstimateTheHealthFallbackDecides()
    {
        var solo = BardFinalBurst.FallbackHpPercentFor(partySize: 1);
        Assert.True(BardFinalBurst.ShouldEnter(Target(remainingLifeMs: null, hp: 4), finalEncounter: null));
        Assert.True(BardFinalBurst.ShouldEnter(
            Target(remainingLifeMs: null, hp: solo), finalEncounter: null, partySize: 1));
        Assert.False(BardFinalBurst.ShouldEnter(
            Target(remainingLifeMs: null, hp: solo + 1), finalEncounter: null, partySize: 1));
    }

    /// <summary>阈值随队伍人数下降：单人 15 % / 4 人 6 % / 8 人 2 %，中间档单调不增。</summary>
    [Fact]
    public void TheHealthFallbackShrinksWithThePartySize()
    {
        Assert.Equal(15, BardFinalBurst.FallbackHpPercentFor(1));
        Assert.Equal(12, BardFinalBurst.FallbackHpPercentFor(2));
        Assert.Equal(9, BardFinalBurst.FallbackHpPercentFor(3));
        Assert.Equal(6, BardFinalBurst.FallbackHpPercentFor(4));
        Assert.Equal(5, BardFinalBurst.FallbackHpPercentFor(5));
        Assert.Equal(4, BardFinalBurst.FallbackHpPercentFor(6));
        Assert.Equal(3, BardFinalBurst.FallbackHpPercentFor(7));
        Assert.Equal(2, BardFinalBurst.FallbackHpPercentFor(8));
        Assert.Equal(2, BardFinalBurst.FallbackHpPercentFor(24));

        // 8 人队 3 % 血不开、2 % 才开；4 人队 7 % 不开、6 % 开。
        Assert.False(BardFinalBurst.ShouldEnter(
            Target(remainingLifeMs: null, hp: 3), finalEncounter: null, partySize: 8));
        Assert.True(BardFinalBurst.ShouldEnter(
            Target(remainingLifeMs: null, hp: 2), finalEncounter: null, partySize: 8));
        Assert.False(BardFinalBurst.ShouldEnter(
            Target(remainingLifeMs: null, hp: 7), finalEncounter: null, partySize: 4));
        Assert.True(BardFinalBurst.ShouldEnter(
            Target(remainingLifeMs: null, hp: 6), finalEncounter: null, partySize: 4));
    }

    /// <summary>明确还有后续首领战 → 一律不进，哪怕这一只只剩 3 秒。</summary>
    [Fact]
    public void AFinalEncounterVetoHoldsForDyingMidBosses()
    {
        Assert.False(BardFinalBurst.ShouldEnter(Target(remainingLifeMs: 3_000, hp: 1), finalEncounter: false));
    }

    /// <summary>没有活动目标（默认值）→ 不进。</summary>
    [Fact]
    public void AnAbsentTargetNeverOpensTheFinalBurst()
    {
        Assert.False(BardFinalBurst.ShouldEnter(default, finalEncounter: null));
        Assert.False(
            BardFinalBurst.ShouldEnter(
                Target(remainingLifeMs: 1_000, hp: 1) with { IsPresent = false },
                finalEncounter: null));
    }

    private static BardTarget Target(long? remainingLifeMs, int? hp) =>
        new(
            Id: "boss",
            ObjectId: 7UL,
            DataId: 3_000U,
            Role: TimelineTargetRole.Focus,
            SpawnMs: 0,
            DespawnMs: null,
            HpPercent: hp,
            IsPresent: true,
            IsTargetable: true,
            IsDotBlacklisted: false,
            EstimatedRemainingLifeMs: remainingLifeMs,
            TargetableRemainingMs: null,
            CausticRemainingMs: 0,
            StormRemainingMs: 0,
            CausticSnapshotMultiplier: 1f,
            StormSnapshotMultiplier: 1f);
}
