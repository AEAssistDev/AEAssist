using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Bard;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// DoT 续期的快照判据门：**只看这一发锁进去的新倍率比手里已锁的旧倍率值钱多少**。
///
/// <para>
/// 判据本体是 <see cref="BardExpectedGain.RefreshSlotGain"/>（每条 DoT 各算各的）与
/// <see cref="BardExpectedGain.DotDelta"/>（两条求和）；"该不该刷"由
/// <see cref="BardExpectedGain.Of"/> 把这一发（直伤 100 + 快照差价）与填充 220 放在同一把尺上比出来。
/// 这里钉四件事：倍率不值得就不刷、值得就刷、两条 DoT 分别判断、剩余跳数按 3 秒取整。
/// </para>
/// <para>
/// `remaining ≤ 3 秒` 的 uptime 地板**不在收益里**：它由
/// <see cref="BardSafetyPolicy.TryGetForcedRefresh"/> 的安全线强制。测试
/// <see cref="ADotAboutToFallIsRefreshedEvenWhenTheSnapshotIsNotWorthIt"/> 同时钉住两层——
/// 经济性自己也会选续期（不刷的那一发要背 DoT 掉光的代价），安全线再无条件兜底。
/// </para>
/// </summary>
public sealed class BardRefreshSnapshotGainTests
{
    private const int BurstShot = 16_495;
    private const int IronJaws = 3_560;
    private const int CausticBiteAction = 7_406;

    // 两条 DoT 各自的单跳威力（与事实表同源，见 BardJobFacts）。
    private const float CausticTick = 20f;
    private const float StormTick = 25f;

    [Fact]
    public void ARenewalThatLowersTheLockedMultiplierLosesToTheFiller()
    {
        // 手里两条 DoT 都锁在 1.15，这一发落地只会锁 1.00（无猛者、无队伍支援窗）。
        var state = TwoDots(causticMilli: 1_150, stormMilli: 1_150, expiresAtMs: 10_000);
        var kernel = new BardPlanningKernel(120_000);
        var target = PlanTarget.EnemyOf(state.Enemies[0].Identity);

        var ij = PlanAction.Of(IronJaws, PlanActionKind.Gcd, target);
        var filler = PlanAction.Of(BurstShot, PlanActionKind.Gcd, target);
        Assert.True(kernel.IsLegal(state, ij, out var why), why);

        var ijGain = BardExpectedGain.Of(kernel, state, ij);
        var fillerGain = BardExpectedGain.Of(kernel, state, filler);

        Assert.False(float.IsNaN(ijGain));
        Assert.False(float.IsNaN(fillerGain));
        // 直伤 100 加负的快照差价，打不过填充 220：这一发不该刷。
        Assert.True(ijGain < fillerGain, $"iron-jaws={ijGain} filler={fillerGain}");
    }

    [Fact]
    public void ARenewalThatRaisesTheLockedMultiplierBeatsTheFiller()
    {
        // 手里两条 DoT 锁在 1.00；猛者（1.15）× 队伍支援窗（1.15）落地就锁 1.3225。
        var state = TwoDots(causticMilli: 1_000, stormMilli: 1_000, expiresAtMs: 46_000, nowMs: 6_000);
        AddSelfStatus(ref state, BardDamageModifiers.RagingStrikes, stacks: 1, expiresAtMs: 26_000);
        var kernel = new BardPlanningKernel(120_000);
        var target = PlanTarget.EnemyOf(state.Enemies[0].Identity);

        var ij = PlanAction.Of(IronJaws, PlanActionKind.Gcd, target);
        var filler = PlanAction.Of(BurstShot, PlanActionKind.Gcd, target);
        Assert.True(kernel.IsLegal(state, ij, out var why), why);

        var after = Applied(kernel, state, ij);
        Assert.True(after.Enemies[0].Statuses[0].DotSnapshot.DamageMultiplierMilli > 1_300, "新快照必须锁在 1.30 以上");
        var dotDelta = BardExpectedGain.DotDelta(in state, in after, 6_000, kernel.PartyProfile);
        var ijGain = BardExpectedGain.Of(kernel, state, ij);
        var fillerGain = BardExpectedGain.Of(kernel, state, filler);

        // 快照差价本身必须是正的，而且大到能补上「伶牙俐齿 100 vs 填充 220」那 120 的缺口。
        Assert.True(dotDelta > 120f, $"dot delta={dotDelta}");
        Assert.True(ijGain > fillerGain, $"iron-jaws={ijGain} filler={fillerGain}");
    }

    [Fact]
    public void ADotAboutToFallIsRefreshedEvenWhenTheSnapshotIsNotWorthIt()
    {
        // 只剩 2 秒、倍率还会往下走：快照差价是 0，但这一发不刷就要掉 DoT。
        var state = TwoDots(causticMilli: 1_300, stormMilli: 1_300, expiresAtMs: 2_000);
        var kernel = new BardPlanningKernel(120_000);
        var target = PlanTarget.EnemyOf(state.Enemies[0].Identity);

        var ij = PlanAction.Of(IronJaws, PlanActionKind.Gcd, target);
        var filler = PlanAction.Of(BurstShot, PlanActionKind.Gcd, target);

        var ijGain = BardExpectedGain.Of(kernel, state, ij);
        var fillerGain = BardExpectedGain.Of(kernel, state, filler);

        // 第一层：经济性自己就选续期——不刷的那一发要背「两条 DoT 掉光」的代价。
        Assert.False(float.IsNaN(ijGain));
        Assert.True(ijGain > fillerGain, $"iron-jaws={ijGain} filler={fillerGain}");

        // 第二层：安全线无条件强制，与倍率无关。
        Assert.True(
            BardSafetyPolicy.TryGetForcedRefresh(CaughtState(2_000, 1_300), safetyMs: 2_000, out var forced),
            "remaining <= 3s 必须触发强制续期");
        Assert.True(forced is BardAction.IronJaws or BardAction.CausticBite or BardAction.Stormbite);
    }

    [Fact]
    public void EachDotIsJudgedOnItsOwnSnapshot()
    {
        // 烈毒咬箭锁在 1.00（换新倍率值得），风暴箭锁在 1.48（换新倍率是亏的）。
        var state = TwoDots(causticMilli: 1_000, stormMilli: 1_480, expiresAtMs: 46_000, nowMs: 6_000);
        AddSelfStatus(ref state, BardDamageModifiers.RagingStrikes, stacks: 1, expiresAtMs: 26_000);
        var kernel = new BardPlanningKernel(120_000);
        var target = PlanTarget.EnemyOf(state.Enemies[0].Identity);

        var ij = PlanAction.Of(IronJaws, PlanActionKind.Gcd, target);
        var caustic = PlanAction.Of(CausticBiteAction, PlanActionKind.Gcd, target);
        var filler = PlanAction.Of(BurstShot, PlanActionKind.Gcd, target);
        Assert.True(kernel.IsLegal(state, ij, out var why), why);
        Assert.True(kernel.IsLegal(state, caustic, out why), why);

        // 两条各自算：一条正、一条负，不是"合计为正就刷两条"。
        var afterIj = Applied(kernel, state, ij);
        var causticGain = BardExpectedGain.RefreshSlotGain(
            in state,
            state.Enemies[0].Statuses[0],
            afterIj.Enemies[0].Statuses[0],
            6_000,
            long.MaxValue,
            kernel.PartyProfile);
        var stormGain = BardExpectedGain.RefreshSlotGain(
            in state,
            state.Enemies[0].Statuses[1],
            afterIj.Enemies[0].Statuses[1],
            6_000,
            long.MaxValue,
            kernel.PartyProfile);
        Assert.True(causticGain > 0f, $"caustic={causticGain}");
        Assert.True(stormGain < 0f, $"storm={stormGain}");

        // 于是只续有价值的那条：单挂烈毒咬箭赢过填充，而伶牙俐齿（两条一起换）输给填充。
        var ijGain = BardExpectedGain.Of(kernel, state, ij);
        var causticOnly = BardExpectedGain.Of(kernel, state, caustic);
        var fillerGain = BardExpectedGain.Of(kernel, state, filler);
        Assert.True(causticOnly > fillerGain, $"caustic={causticOnly} filler={fillerGain}");
        Assert.True(ijGain < fillerGain, $"iron-jaws={ijGain} filler={fillerGain}");
    }

    [Fact]
    public void RemainingTicksRoundDownToWholeThreeSecondTicks()
    {
        // 剩 8 秒 = 2 跳（不是 45 秒的 15 跳）；目标寿命剪在到期点，延长项为 0。
        var state = default(PlannerState);
        var eightSeconds = BardExpectedGain.RefreshSlotGain(
            in state,
            LockedDot(BardStatusIds.Stormbite, 850, expiresAtMs: 8_000),
            LockedDot(BardStatusIds.Stormbite, 1_000, expiresAtMs: 45_000),
            effectiveAtMs: 0,
            lifeEndMs: 8_000,
            partyProfile: null);
        var nineSeconds = BardExpectedGain.RefreshSlotGain(
            in state,
            LockedDot(BardStatusIds.Stormbite, 850, expiresAtMs: 9_000),
            LockedDot(BardStatusIds.Stormbite, 1_000, expiresAtMs: 45_000),
            effectiveAtMs: 0,
            lifeEndMs: 9_000,
            partyProfile: null);

        Assert.Equal(StormTick * 2 * 0.15f, eightSeconds, 3);
        Assert.Equal(StormTick * 3 * 0.15f, nineSeconds, 3);
        // 差一跳正好一个 3 秒跳的量，而不是"按比例摊"。
        Assert.Equal(StormTick * 0.15f, nineSeconds - eightSeconds, 3);
        Assert.NotEqual(StormTick * 15 * 0.15f, eightSeconds, 3);
    }

    [Fact]
    public void OnlyTheRemainingPartOfALongerDotIsRepriced()
    {
        // 剩 45 秒整（15 跳）时，「剩余跳」一栏就是 15 跳，不许再按时长多乘一遍。
        var state = default(PlannerState);
        var gain = BardExpectedGain.RefreshSlotGain(
            in state,
            LockedDot(BardStatusIds.CausticBite, 1_000, expiresAtMs: 45_000),
            LockedDot(BardStatusIds.CausticBite, 1_300, expiresAtMs: 45_000),
            effectiveAtMs: 0,
            lifeEndMs: 45_000,
            partyProfile: null);

        Assert.Equal(CausticTick * 15 * 0.3f, gain, 3);
    }

    // ---- 夹具 ----

    private static PlannerState TwoDots(int causticMilli, int stormMilli, long expiresAtMs, long nowMs = 0)
    {
        var state = RewardLedgerTests.StateWithDot(multiplierMilli: causticMilli, expiresAtMs: expiresAtMs);
        state.NowMs = nowMs;
        state.CombatEndMs = 180_000;
        state.Enemies[0].Statuses[1] = LockedDot(BardStatusIds.Stormbite, stormMilli, expiresAtMs);
        return state;
    }

    private static PlanStatusSlot LockedDot(uint statusId, int multiplierMilli, long expiresAtMs)
    {
        var slot = new PlanStatusSlot
        {
            StatusId = statusId,
            Stacks = 1,
            SourceObjectId = 0,
            Stamp = PlanFactStamp.Applied
        };
        slot.RefreshDotUntil(
            expirationAtMs: expiresAtMs,
            stacks: 1,
            stamp: PlanFactStamp.Applied,
            lockedAtMs: 0,
            damageMultiplierMilli: multiplierMilli,
            criticalHitRateMilli: 0,
            criticalHitMultiplierMilli: 1_600,
            directHitRateMilli: 0,
            directHitMultiplierMilli: 1_250);
        return slot;
    }

    private static void AddSelfStatus(ref PlannerState state, uint statusId, byte stacks, long expiresAtMs)
    {
        var slot = new PlanStatusSlot
        {
            StatusId = statusId,
            Stacks = stacks,
            SourceObjectId = 0,
            Stamp = PlanFactStamp.Applied
        };
        slot.RefreshUntil(expiresAtMs, stacks, PlanFactStamp.Applied);
        state.SelfStatuses[state.SelfStatusCount] = slot;
        state.SelfStatusCount++;
    }

    private static PlannerState Applied(BardPlanningKernel kernel, in PlannerState state, in PlanAction action)
    {
        Assert.True(kernel.Apply(state, action, out var after, out _), "kernel.Apply 必须成功");
        return after;
    }

    private static BardState CaughtState(long causticRemainingMs, long stormRemainingMs) =>
        new(
            NowMs: 10_000,
            ElapsedMs: 10_000,
            Song: BardSong.WanderersMinuet,
            SongRemainingMs: 30_000,
            Repertoire: 0,
            SoulVoice: 0,
            CodaCount: 0,
            CausticRemainingMs: causticRemainingMs,
            StormRemainingMs: stormRemainingMs,
            RagingRemainingMs: 0,
            BattleVoiceRemainingMs: 0,
            RadiantFinaleRemainingMs: 0,
            RadiantFinaleStacks: 0,
            HasHawksEye: false,
            HasBarrage: false,
            HasBlastReady: false,
            HasResonantReady: false,
            HasEncoreReady: false,
            EncoreStacks: 0,
            HostileCount: 1,
            Threat: 0,
            PlayerHpPercent: 100,
            PartyMinHpPercent: 100,
            GcdRemainingMs: 0,
            RemainingWeaveCapacity: 2,
            InCombat: true,
            PartyBuffActive: false,
            NextPartyBuffMs: 0);
}
