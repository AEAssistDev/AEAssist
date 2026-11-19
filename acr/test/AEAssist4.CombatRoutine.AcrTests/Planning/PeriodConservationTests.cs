using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// S2-A 的第一道硬门：周期边界能不能当作同口径比较的截断点。
///
/// <para>
/// 只做「机制层」的证明，不写求解器，也不宣称某条轨迹在周期末守恒：
/// ① 各资源机制的周期是否整除候选 T；② 空转推进 T 后世界是否仍是不动点；
/// ③ 带 DoT 存量的非空起点空转 T 后是否守恒（如实记录，不用平凡不动点冒充门通过）；
/// ④ 推进动作确实走完整 slice（DoT 跳伤被结算），否则 ③ 会是假绿。
/// </para>
/// </summary>
public sealed class PeriodConservationTests
{
    private const long OneCycleMs = 120_000;
    private const long ThreeCyclesMs = 360_000;
    private const long DotDurationMs = GeneratedFacts.DotDurationMs;
    private const uint CausticBiteStatus = 1200u;

    /// <summary>候选 T 与活树机制常量的整除关系：360 s 闭合，120 s 对 DoT 不闭合。</summary>
    [Fact]
    public void TheMechanismPeriodsCloseAtThreeCyclesButNotAtOne()
    {
        Assert.Equal(0L, ThreeCyclesMs % DotDurationMs);
        Assert.Equal(0L, ThreeCyclesMs % GeneratedFacts.SongCycleMs);
        Assert.Equal(0L, ThreeCyclesMs % GeneratedFacts.GcdSlotMs);
        Assert.Equal(0L, ThreeCyclesMs % GeneratedFacts.DotTickMs);

        // R-f 的核心读数：45 s 的 DoT 与 120 s 的歌/团辅复唱不整除（120/45 = 2.67）。
        Assert.NotEqual(0L, OneCycleMs % DotDurationMs);
        Assert.Equal(8L, ThreeCyclesMs / DotDurationMs);
        Assert.Equal(3L, ThreeCyclesMs / GeneratedFacts.SongCycleMs);
    }

    /// <summary>空转推进闭合周期后，世界仍是资源维不动点：没有隐藏事件凭空产生资源。</summary>
    [Fact]
    public void AnEmptyWorldIsAFixedPointAtTheClosedPeriod()
    {
        var kernel = new BardPlanningKernel(ThreeCyclesMs);
        var start = kernel.CreateStart();
        var before = Snapshot(in start);

        var state = start;
        BardMechanics.AdvanceTo(ref state, ThreeCyclesMs);

        Assert.Equal(ThreeCyclesMs, state.NowMs);
        Assert.Equal(before, Snapshot(in state));
    }

    /// <summary>
    /// 非空起点的真实读数：挂着 DoT 时，纯空转推进闭合周期后资源维**不**回到起点。
    /// ⇒ 「state(T) ≡ state(0)」不是机制自动成立的性质，它依赖周期内有一条把存量补回起点的轨迹。
    /// </summary>
    [Fact]
    public void ALoadedWorldDoesNotConserveDoTStockWithoutAction()
    {
        var state = StateWithDot(expirationAtMs: DotDurationMs);
        var before = Snapshot(in state);
        Assert.NotEqual(0, before.FirstDotStatusId);

        BardMechanics.AdvanceTo(ref state, ThreeCyclesMs);
        var after = Snapshot(in state);

        Assert.NotEqual(before, after);
        Assert.Equal(0, after.FirstDotStatusId);
        Assert.Equal(0L, after.FirstDotRemainingMs);
    }

    /// <summary>
    /// 防假绿：推进走的是 <c>BardMechanics.AdvanceTo</c> 的完整 slice，DoT 跳伤确实被结算。
    /// 只比顶层事件边界会把这段跳伤漏掉，于是上面那条守恒断言看起来会「通过」。
    /// </summary>
    [Fact]
    public void AdvancingThroughAFullDotPeriodSettlesItsTicks()
    {
        var state = StateWithDot(expirationAtMs: DotDurationMs);

        var insidePeriod = BardRewardModel.PassiveValueOver(state, 0, DotDurationMs);
        Assert.True(insidePeriod > 0f, $"DoT 段内应有跳伤结算，实际 {insidePeriod}");

        var advanced = state;
        BardMechanics.AdvanceTo(ref advanced, DotDurationMs);
        var afterExpiry = BardRewardModel.PassiveValueOver(advanced, DotDurationMs, DotDurationMs * 2);

        Assert.Equal(0f, afterExpiry, 6);
        Assert.Equal(0, Snapshot(in advanced).FirstDotStatusId);
    }

    /// <summary>资源维快照：只取相对量与状态，不取绝对时间，也不取时钟戳。</summary>
    private readonly record struct ResourceSnapshot(
        int ActiveSong,
        int SongRemainingMs,
        int Repertoire,
        int SoulVoice,
        int MuseStacks,
        int MuseRemainingMs,
        int EthosStacks,
        int EthosRemainingMs,
        int CodaMage,
        int CodaArmy,
        int CodaWanderer,
        int GlobalProcTicks,
        int RecastChargeSum,
        int SelfStatusCount,
        int EnemyCount,
        int FirstDotStatusId,
        long FirstDotRemainingMs,
        bool BurstWindowOpen);

    private static ResourceSnapshot Snapshot(in PlannerState state)
    {
        var chargeSum = 0;
        for (var index = 0; index < state.RecastGroupCount; index++)
            chargeSum += state.RecastGroups[index].Charges;

        var firstDotStatusId = 0;
        long firstDotRemainingMs = 0;
        if (state.EnemyCount > 0)
        {
            var statuses = state.Enemies[0].Statuses;
            for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
            {
                if (statuses[index].StatusId == 0)
                    continue;
                firstDotStatusId = (int)statuses[index].StatusId;
                firstDotRemainingMs = statuses[index].RemainingAtMs(state.NowMs);
                break;
            }
        }

        return new ResourceSnapshot(
            BardMechanics.GaugeOf(state, PlanGaugeField.ActiveSong),
            BardMechanics.GaugeOf(state, PlanGaugeField.SongRemainingMs),
            BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire),
            BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice),
            BardMechanics.GaugeOf(state, PlanGaugeField.MuseStacks),
            BardMechanics.GaugeOf(state, PlanGaugeField.MuseRemainingMs),
            BardMechanics.GaugeOf(state, PlanGaugeField.EthosStacks),
            BardMechanics.GaugeOf(state, PlanGaugeField.EthosRemainingMs),
            BardMechanics.GaugeOf(state, PlanGaugeField.CodaMage),
            BardMechanics.GaugeOf(state, PlanGaugeField.CodaArmy),
            BardMechanics.GaugeOf(state, PlanGaugeField.CodaWanderer),
            BardMechanics.GaugeOf(state, PlanGaugeField.GlobalProcTicks),
            chargeSum,
            state.SelfStatusCount,
            state.EnemyCount,
            firstDotStatusId,
            firstDotRemainingMs,
            BardBurstWindow.IsOpen(in state));
    }

    /// <summary>挂一条 1200（烈毒咬）的起点；倍率 1.0，到期时刻由调用方给。</summary>
    private static PlannerState StateWithDot(long expirationAtMs)
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = GeneratedFacts.GcdSlotMs;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = ThreeCyclesMs;

        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(400u, 1),
            Hp = 500_000,
            MaxHp = 500_000,
            HasKnownHp = true,
            IsTargetable = true,
            Stamp = PlanFactStamp.Observed
        };

        var dot = new PlanStatusSlot
        {
            StatusId = CausticBiteStatus,
            Stacks = 1,
            SourceObjectId = 0,
            Stamp = PlanFactStamp.Applied
        };
        dot.RefreshDotUntil(
            expirationAtMs: expirationAtMs,
            stacks: 1,
            stamp: PlanFactStamp.Applied,
            lockedAtMs: 0,
            damageMultiplierMilli: 1_000,
            criticalHitRateMilli: 0,
            criticalHitMultiplierMilli: 1_600,
            directHitRateMilli: 0,
            directHitMultiplierMilli: 1_250);

        state.Enemies[0].Statuses[0] = dot;
        state.EnemyCount = 1;
        return state;
    }
}
