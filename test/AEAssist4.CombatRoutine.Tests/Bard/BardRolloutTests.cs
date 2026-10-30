using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// **P3 的可复制小状态**（`docs/plans/2026-10-24-model-first-refactor.md` §5 的 P3 行）：
/// <see cref="BardRollout"/> 的推进与提交。
///
/// <para>
/// 这里钉的全部是**算术**，不是读数——它是纯值类型，不碰帧、不碰世界。四条最容易被"顺手改一下"
/// 的口径各有一条断言：
/// </para>
/// <list type="number">
/// <item>**DoT 跳落在全局 3 秒时钟上**，相位由 `(ElapsedMs + NowMs) % 3000` 近似；正好在边界到期的
/// 那一跳算数（世界是 `remaining &lt; offset` 才跳过），早于边界到期的不算。</item>
/// <item>**快照倍率只由施加/刷新重拍**，时间推进不动它；每跳按**它自己那条 DoT** 的快照结算。</item>
/// <item>**充能按层恢复**：一段 `Advance` 里能攒几层就攒几层，满层后剩余恒 0；GCD 是共享复唱组。</item>
/// <item>**`Advance` 只向前**：负的 `dtMs` 抛（与世界对负 delta 的态度一致），`0` 是 no-op。</item>
/// </list>
///
/// <para>
/// 已知缺口（本轮故意不做，测试里**不**假装它们存在）：`IsReady` 只回答复唱与充能，不看前提条件
/// （灵魂之声 ≥ 20 / 尾声 ≥ 1 / proc）；灵魂之声与诗心不随 DoT 跳增长；`Damage` 只含 DoT 跳伤与调用方加的量，
/// 不含歌与爆发 buff 的倍率。见 `BardRollout` 的类注释。
/// </para>
/// </summary>
public class BardRolloutTests
{
    // ── 构造 ────────────────────────────────────────────────────────────────

    // `FromViews` 必须照帧上的读数铺：GCD 的共享复唱、oGCD 的充能与"下一层还有多久"各按各的规则。
    [Fact]
    public void FromViewsCopiesRecastsAndChargesFromTheFrame()
    {
        var views = new BardActionView[BardActions.Count];
        // GCD：还剩 2 500 ms 的共享复唱（`ReadAction` 已经把 GCD 剩余取过更保守的那个）。
        views[(int)BardAction.BurstShot] = new BardActionView(
            Ready: false, Potency: 220f, CooldownRemainingMs: 2_500f, Charges: 1, MaxCharges: 1);
        // 三层充能用了两层：**现在就能打**，下一层还有 7 000 ms。
        views[(int)BardAction.HeartbreakShot] = new BardActionView(
            Ready: true, Potency: 180f, CooldownRemainingMs: 7_000f, Charges: 1, MaxCharges: 3);
        // 单层 oGCD 正在复唱：现在不能打。
        views[(int)BardAction.EmpyrealArrow] = new BardActionView(
            Ready: false, Potency: 260f, CooldownRemainingMs: 9_000f, Charges: 0, MaxCharges: 1);

        var roll = BardRollout.FromViews(State(), views);

        Assert.Equal(2_500f, roll.RecastRemainingMs[(int)BardAction.BurstShot], 4);
        Assert.False(roll.IsReady(BardAction.BurstShot));
        Assert.Equal(7_000f, roll.RecastRemainingMs[(int)BardAction.HeartbreakShot], 4);
        Assert.Equal(1, (int)roll.Charges[(int)BardAction.HeartbreakShot]);
        // 有充能 ≠ 满层：三层里还剩一层，照样能用。
        Assert.True(roll.IsReady(BardAction.HeartbreakShot));
        Assert.False(roll.IsReady(BardAction.EmpyrealArrow));

        roll.Advance(2_500);
        Assert.True(roll.IsReady(BardAction.BurstShot));
        Assert.False(roll.IsReady(BardAction.EmpyrealArrow));

        roll.Advance(6_500);
        Assert.True(roll.IsReady(BardAction.EmpyrealArrow));
        Assert.Equal(2, (int)roll.Charges[(int)BardAction.HeartbreakShot]);
        // 那 7 000 ms 在推进到 9 000 ms 时已经跨过，下一层是 15 000 − 2 000 = 13 000 ms。
        Assert.Equal(13_000f, roll.RecastRemainingMs[(int)BardAction.HeartbreakShot], 4);
    }

    // `Start` = 除共享 GCD 外全部转好；`Clone` 之后两张表互不影响（束搜索展开子节点靠它）。
    [Fact]
    public void StartIsFullyReadyAndCloneDoesNotShareTheTables()
    {
        var roll = BardRollout.Start(State(gcdRemainingMs: 1_200));
        Assert.False(roll.IsReady(BardAction.BurstShot));
        Assert.True(roll.IsReady(BardAction.EmpyrealArrow));
        Assert.True(roll.IsReady(BardAction.HeartbreakShot));

        var clone = roll.Clone();
        clone.Advance(1_200);
        Assert.True(clone.IsReady(BardAction.BurstShot));
        // 原对象一个字都没动：GCD 复唱还在 1 200。
        Assert.False(roll.IsReady(BardAction.BurstShot));
        Assert.Equal(1_200f, roll.RecastRemainingMs[(int)BardAction.BurstShot], 4);
    }

    // ── 复唱与充能 ──────────────────────────────────────────────────────────

    // 单层 oGCD：差 1 ms 不就绪、到点就绪。
    [Fact]
    public void ARecastCountsDownToReadyExactly()
    {
        var roll = BardRollout.Start(State());
        roll.SubmitOgcd(BardAction.EmpyrealArrow);
        Assert.False(roll.IsReady(BardAction.EmpyrealArrow));

        roll.Advance(14_999);
        Assert.False(roll.IsReady(BardAction.EmpyrealArrow));

        roll.Advance(1);
        Assert.True(roll.IsReady(BardAction.EmpyrealArrow));
        Assert.Equal(15_000, roll.NowMs);
    }

    // 三层充能：一次 `Advance` 里能攒几层就攒几层，满层后剩余恒 0。
    [Fact]
    public void ChargesRefillLayerByLayerWithinOneAdvance()
    {
        var roll = BardRollout.Start(State());
        roll.SubmitOgcd(BardAction.HeartbreakShot);
        roll.SubmitOgcd(BardAction.HeartbreakShot);
        Assert.Equal(1, (int)roll.Charges[(int)BardAction.HeartbreakShot]);
        // 还剩一层 ⇒ 现在就能打；`RecastRemainingMs` 记的是"下一层还有多久"。
        Assert.True(roll.IsReady(BardAction.HeartbreakShot));
        Assert.Equal(15_000f, roll.RecastRemainingMs[(int)BardAction.HeartbreakShot], 4);

        // 15 秒后回一层，下一层从那时起重新起算。
        roll.Advance(15_000);
        Assert.Equal(2, (int)roll.Charges[(int)BardAction.HeartbreakShot]);
        Assert.Equal(15_000f, roll.RecastRemainingMs[(int)BardAction.HeartbreakShot], 4);
        Assert.True(roll.IsReady(BardAction.HeartbreakShot));

        // 再等 30 秒：剩下那层一次补齐，满层后剩余 0（不会攒出第四层）。
        roll.Advance(30_000);
        Assert.Equal(3, (int)roll.Charges[(int)BardAction.HeartbreakShot]);
        Assert.Equal(0f, roll.RecastRemainingMs[(int)BardAction.HeartbreakShot], 4);

        // 满层再等多久都还是满层、剩余 0。
        roll.Advance(60_000);
        Assert.Equal(3, (int)roll.Charges[(int)BardAction.HeartbreakShot]);
        Assert.Equal(0f, roll.RecastRemainingMs[(int)BardAction.HeartbreakShot], 4);
    }

    // GCD 是共享复唱组：打出一发之后，别的 GCD 也一起进复唱；一格之后全体就绪。
    [Fact]
    public void GcdSubmitsChargeTheWholeSharedGroup()
    {
        var roll = BardRollout.Start(State());
        roll.SubmitGcd(BardAction.BurstShot);

        Assert.False(roll.IsReady(BardAction.BurstShot));
        Assert.False(roll.IsReady(BardAction.CausticBite));
        Assert.False(roll.IsReady(BardAction.IronJaws));
        Assert.Equal(BardRollout.GcdSlotMs, (long)roll.RecastRemainingMs[(int)BardAction.CausticBite]);

        roll.Advance(BardRollout.GcdSlotMs);
        Assert.True(roll.IsReady(BardAction.BurstShot));
        Assert.True(roll.IsReady(BardAction.CausticBite));
    }

    // 提交到错的 lane 当场抛（束搜索按 lane 分支，写错 lane 是编程错误，不该静默）。
    [Fact]
    public void SubmittingToTheWrongLaneThrows()
    {
        var roll = BardRollout.Start(State());
        Assert.Throws<ArgumentException>(() => roll.SubmitGcd(BardAction.EmpyrealArrow));
        Assert.Throws<ArgumentException>(() => roll.SubmitOgcd(BardAction.BurstShot));
    }

    // ── buff 与歌 ────────────────────────────────────────────────────────────

    // 三个爆发 buff 到点清零；光明神的层数跟着状态一起归零。
    [Fact]
    public void BurstBuffsExpireAtTheirDuration()
    {
        var roll = BardRollout.Start(State(
            ragingMs: 20_000, battleVoiceMs: 20_000, radiantFinaleMs: 20_000, radiantFinaleStacks: 3));

        roll.Advance(19_999);
        Assert.Equal(1, roll.RagingRemainingMs);
        Assert.Equal(1, roll.BattleVoiceRemainingMs);
        Assert.Equal(1, roll.RadiantFinaleRemainingMs);
        Assert.Equal(3, roll.RadiantFinaleStacks);

        roll.Advance(1);
        Assert.Equal(0, roll.RagingRemainingMs);
        Assert.Equal(0, roll.BattleVoiceRemainingMs);
        Assert.Equal(0, roll.RadiantFinaleRemainingMs);
        Assert.Equal(0, roll.RadiantFinaleStacks);
    }

    // 歌到期 = 没歌了 + 诗心归零（世界的 `AdvanceGauge` 同一条）。
    [Fact]
    public void SongExpiryClearsTheSongAndTheRepertoire()
    {
        var roll = BardRollout.Start(State(
            song: BardSong.WanderersMinuet, songRemainingMs: 45_000, repertoire: 3, soulVoice: 50));

        roll.Advance(44_999);
        Assert.Equal(BardSong.WanderersMinuet, roll.Song);
        Assert.Equal(1, roll.SongRemainingMs);
        Assert.Equal(3, roll.Repertoire);

        roll.Advance(1);
        Assert.Equal(BardSong.None, roll.Song);
        Assert.Equal(0, roll.SongRemainingMs);
        Assert.Equal(0, roll.Repertoire);
    }

    // 唱一首歌：45 秒起转、诗心归零、累加一种尾声（封顶 3）。
    [Fact]
    public void SingingStartsTheSongAndAddsOneCoda()
    {
        var roll = BardRollout.Start(State(repertoire: 2, codaCount: 1));
        roll.SubmitOgcd(BardAction.WanderersMinuet);

        Assert.Equal(BardSong.WanderersMinuet, roll.Song);
        Assert.Equal(45_000, roll.SongRemainingMs);
        Assert.Equal(0, roll.Repertoire);
        Assert.Equal(2, roll.CodaCount);

        roll.SubmitOgcd(BardAction.MagesBallad);
        roll.SubmitOgcd(BardAction.ArmysPaeon);
        Assert.Equal(3, roll.CodaCount);
        // 上限 3：第四首不再加。
        roll.SubmitOgcd(BardAction.MagesBallad);
        Assert.Equal(3, roll.CodaCount);
    }

    // 离开军神时按诗心层数发 Army's Muse：4 层 → GCD 复唱 2 200（世界的 `ActionSpeedMultiplier` 0.88）。
    [Fact]
    public void LeavingArmysPaeonGrantsMuseAndShortensTheGcd()
    {
        var roll = BardRollout.Start(State());
        roll.SubmitOgcd(BardAction.ArmysPaeon);
        roll.Repertoire = 4; // 军神期间攒满诗心
        roll.SubmitOgcd(BardAction.MagesBallad); // 离开军神 → Muse

        Assert.Equal(10_000, roll.MuseRemainingMs);
        Assert.Equal(4, roll.MuseStacks);

        roll.SubmitGcd(BardAction.BurstShot);
        Assert.Equal(2_200, roll.RecastRemainingMs[(int)BardAction.BurstShot], 4);

        // Muse 到期后复唱回到 2 500。
        roll.Advance(10_000);
        roll.SubmitGcd(BardAction.BurstShot);
        Assert.Equal(2_500, roll.RecastRemainingMs[(int)BardAction.BurstShot], 4);
    }

    // 光明神把尾声种类数搬成层数并清空尾声；没有尾声时它什么都做不了（世界的发动前提）。
    [Fact]
    public void RadiantFinaleMovesCodasIntoStacks()
    {
        var roll = BardRollout.Start(State(codaCount: 3));
        roll.SubmitOgcd(BardAction.RadiantFinale);

        Assert.Equal(20_000, roll.RadiantFinaleRemainingMs);
        Assert.Equal(3, roll.RadiantFinaleStacks);
        Assert.Equal(0, roll.CodaCount);

        var empty = BardRollout.Start(State());
        empty.SubmitOgcd(BardAction.RadiantFinale);
        Assert.Equal(0, empty.RadiantFinaleRemainingMs);
        Assert.Equal(0, empty.RadiantFinaleStacks);
    }

    // ── DoT 与跳伤 ────────────────────────────────────────────────────────────

    // 相位：决策帧落在整点之后 1 000 ms 时，第一跳在 2 000 ms 后；此后每 3 000 ms 一跳。
    [Fact]
    public void DotTicksLandOnTheGlobalThreeSecondClock()
    {
        var roll = BardRollout.Start(State(elapsedMs: 1_000, causticMs: 45_000));
        Assert.Equal(2_000, roll.MsToNextDotTick());

        roll.Advance(2_000);
        Assert.Equal(1, TickCount(roll));

        roll.Advance(2_999);
        Assert.Equal(1, TickCount(roll));

        roll.Advance(1);
        Assert.Equal(2, TickCount(roll));
    }

    // 满覆盖 45 秒恰好 15 跳，"正好在边界到期"的那一跳算数；到期之后不再跳。
    [Fact]
    public void ADotTicksFifteenTimesInItsFullDurationAndThenStops()
    {
        var roll = BardRollout.Start(State(causticMs: 45_000, causticSnapshot: 1f));

        roll.Advance(45_000);
        Assert.Equal(15, TickCount(roll));
        Assert.Equal(0, roll.CausticRemainingMs);
        // 单跳威力 20（`BardDotValuation.CausticTickPotency`）。
        Assert.Equal(300d, roll.Damage, 4);

        roll.Advance(9_000);
        Assert.Equal(15, TickCount(roll));
    }

    // 早于边界到期的 DoT 不跳：剩 2 000 ms、下一跳在 3 000 ms 后 ⇒ 一次都不结算。
    [Fact]
    public void ADotThatExpiresBeforeTheTickNeverTicks()
    {
        var roll = BardRollout.Start(State(causticMs: 2_000, causticSnapshot: 1f));

        roll.Advance(3_000);
        Assert.Equal(0, TickCount(roll));
        Assert.Equal(0, roll.CausticRemainingMs);
    }

    // 快照：时间推进不动它，每跳按它自己那条 DoT 的快照结算（烈毒咬箭 20、狂风蚀箭 25，各按各的）。
    [Fact]
    public void TheSnapshotMultiplierOnlyChangesWhenTheDotIsReapplied()
    {
        var roll = BardRollout.Start(State(
            causticMs: 20_000, stormMs: 20_000, causticSnapshot: 1.15f, stormSnapshot: 1.5f));

        roll.Advance(9_000);
        Assert.Equal(1.15f, roll.CausticSnapshotMultiplier, 4);
        Assert.Equal(1.5f, roll.StormSnapshotMultiplier, 4);
        // 3 跳：烈毒咬箭 3 × 20 × 1.15 = 69，狂风蚀箭 3 × 25 × 1.5 = 112.5。
        Assert.Equal(69d + 112.5d, roll.Damage, 4);

        // 刷新重拍快照（倍率由调用方给），之后的跳按新快照。
        roll.SubmitGcd(BardAction.CausticBite, 1.2f);
        Assert.Equal(1.2f, roll.CausticSnapshotMultiplier, 4);
        Assert.Equal(1.5f, roll.StormSnapshotMultiplier, 4);
        Assert.Equal(45_000, roll.CausticRemainingMs);

        var before = roll.Damage;
        roll.Advance(3_000);
        Assert.Equal(before + (20d * 1.2d) + (25d * 1.5d), roll.Damage, 4);
    }

    // 伶牙俐齿**只续在场的那条**（世界的 `RefreshOnly`）：不在场的那条不会被铺出来。
    [Fact]
    public void IronJawsOnlyRefreshesTheDotsThatAreAlreadyThere()
    {
        var roll = BardRollout.Start(State(causticMs: 5_000, causticSnapshot: 1f));
        roll.SubmitGcd(BardAction.IronJaws, 1.3f);

        Assert.Equal(45_000, roll.CausticRemainingMs);
        Assert.Equal(1.3f, roll.CausticSnapshotMultiplier, 4);
        Assert.Equal(0, roll.StormRemainingMs);
        Assert.Equal(1f, roll.StormSnapshotMultiplier, 4);

        var both = BardRollout.Start(State(causticMs: 5_000, stormMs: 5_000));
        both.SubmitGcd(BardAction.IronJaws, 1.3f);
        Assert.Equal(45_000, both.CausticRemainingMs);
        Assert.Equal(45_000, both.StormRemainingMs);
        Assert.Equal(1.3f, both.StormSnapshotMultiplier, 4);
    }

    // 烈毒咬箭 / 狂风蚀箭各铺自己那条，互不影响；快照倍率取提交时给的那个。
    [Fact]
    public void TheTwoApplyingDotsAreIndependent()
    {
        var roll = BardRollout.Start(State());
        roll.SubmitGcd(BardAction.Stormbite, 1.1f);

        Assert.Equal(45_000, roll.StormRemainingMs);
        Assert.Equal(1.1f, roll.StormSnapshotMultiplier, 4);
        Assert.Equal(0, roll.CausticRemainingMs);

        roll.SubmitGcd(BardAction.CausticBite, 1.4f);
        Assert.Equal(45_000, roll.CausticRemainingMs);
        Assert.Equal(1.4f, roll.CausticSnapshotMultiplier, 4);
        Assert.Equal(1.1f, roll.StormSnapshotMultiplier, 4);
    }

    // ── 资源写回 ──────────────────────────────────────────────────────────────

    // 绝峰箭清空灵魂之声；返场余音清空层数；辉煌箭吃掉鹰眼与纷乱箭。
    [Fact]
    public void GcdSubmitsWriteBackTheResourcesTheyConsume()
    {
        var roll = BardRollout.Start(State(soulVoice: 100, encoreStacks: 3, hasEncoreReady: true,
            hasBarrage: true, hasHawksEye: true));
        roll.SubmitGcd(BardAction.ApexArrow);
        Assert.Equal(0, roll.SoulVoice);

        roll.SubmitGcd(BardAction.RadiantEncore);
        Assert.Equal(0, roll.EncoreStacks);
        Assert.Equal(0, roll.EncoreReadyRemainingMs);

        var refulgent = BardRollout.Start(State(hasBarrage: true, hasHawksEye: true));
        refulgent.SubmitGcd(BardAction.RefulgentArrow);
        Assert.Equal(0, refulgent.HawksEyeRemainingMs);
        Assert.Equal(0, refulgent.BarrageRemainingMs);
    }

    // 完美音调消耗全部诗心（世界 `AddRepertoire(-4)` 钳到下限）。
    [Fact]
    public void PitchPerfectConsumesAllRepertoire()
    {
        var roll = BardRollout.Start(State(
            song: BardSong.WanderersMinuet, songRemainingMs: 30_000, repertoire: 3));
        roll.SubmitOgcd(BardAction.PitchPerfect);
        Assert.Equal(0, roll.Repertoire);
    }

    // ── proc 计时 ──────────────────────────────────────────────────────────────

    // 2692（爆破箭）**只在灵魂之声 ≥ 80 的绝峰箭之后**出现——`blast-arrow` 能不能打全看这一条。
    [Fact]
    public void BlastReadyOnlyComesFromAnApexAtEightyOrMoreSoulVoice()
    {
        var below = BardRollout.Start(State(soulVoice: 79));
        below.SubmitGcd(BardAction.ApexArrow);
        Assert.Equal(0, below.BlastReadyRemainingMs);
        below.Advance(BardRollout.GcdSlotMs);
        Assert.False(below.CanUse(BardAction.BlastArrow));

        var atThreshold = BardRollout.Start(State(soulVoice: 80));
        atThreshold.SubmitGcd(BardAction.ApexArrow);
        Assert.Equal(10_000, atThreshold.BlastReadyRemainingMs);
        Assert.Equal(0, atThreshold.SoulVoice);
        // 绝峰箭自己占掉这一格，所以下一格才轮得到爆破箭。
        atThreshold.Advance(BardRollout.GcdSlotMs);
        Assert.True(atThreshold.CanUse(BardAction.BlastArrow));

        // 10 秒后到期，之后就不能打了。
        atThreshold.Advance(7_500);
        Assert.Equal(0, atThreshold.BlastReadyRemainingMs);
        Assert.False(atThreshold.CanUse(BardAction.BlastArrow));
    }

    // 3861（鹰眼）30 秒到期；到期之后辉煌箭既不能打、也不在候选里。
    [Fact]
    public void HawksEyeExpiresAfterThirtySeconds()
    {
        var roll = BardRollout.Start(State(hasHawksEye: true));
        Assert.Equal(30_000, roll.HawksEyeRemainingMs);
        Assert.True(roll.CanUse(BardAction.RefulgentArrow));

        roll.Advance(29_999);
        Assert.Equal(1, roll.HawksEyeRemainingMs);
        Assert.True(roll.CanUse(BardAction.RefulgentArrow));

        roll.Advance(1);
        Assert.Equal(0, roll.HawksEyeRemainingMs);
        Assert.False(roll.CanUse(BardAction.RefulgentArrow));
    }

    // rollout 的鹰眼是**规划侧确定性近似**（每第 3 次给一次）**按动作各数各的**。
    // 世界自 R1.2 起按真概率采样（35 % / 重射速射 20 %）——世界侧的那条由
    // `SimulatedCombatWorldTests.HawksEyeProcIsSampledNotScheduledOnEveryThirdUse` 钉住；
    // 这里钉的是推演侧的读数，两边刻意不同，不要互相"对齐"。
    [Fact]
    public void TheEveryThirdWeaponskillGrantsHawksEye()
    {
        var roll = BardRollout.Start(State());
        roll.SubmitGcd(BardAction.BurstShot);
        roll.SubmitGcd(BardAction.BurstShot);
        Assert.Equal(0, roll.HawksEyeRemainingMs);

        roll.SubmitGcd(BardAction.BurstShot);
        Assert.Equal(30_000, roll.HawksEyeRemainingMs);

        // 换一条武器技能是另一个计数器：两发爆发射击 + 一发伶牙俐齿不凑满三发。
        var other = BardRollout.Start(State());
        other.SubmitGcd(BardAction.BurstShot);
        other.SubmitGcd(BardAction.BurstShot);
        other.SubmitGcd(BardAction.IronJaws);
        Assert.Equal(0, other.HawksEyeRemainingMs);
    }

    // 纷乱箭同时给 128（10 秒）与 3862（30 秒）：10 秒后纷乱箭没了，共鸣箭还能打。
    [Fact]
    public void BarrageGrantsBothBarrageAndResonantReady()
    {
        var roll = BardRollout.Start(State());
        roll.SubmitOgcd(BardAction.Barrage);
        Assert.Equal(10_000, roll.BarrageRemainingMs);
        Assert.Equal(30_000, roll.ResonantReadyRemainingMs);

        roll.Advance(10_000);
        Assert.Equal(0, roll.BarrageRemainingMs);
        Assert.Equal(20_000, roll.ResonantReadyRemainingMs);
        Assert.True(roll.CanUse(BardAction.ResonantArrow));

        roll.SubmitGcd(BardAction.ResonantArrow);
        Assert.Equal(0, roll.ResonantReadyRemainingMs);
        Assert.False(roll.CanUse(BardAction.ResonantArrow));
    }

    // ── 量谱节拍（灵魂之声 / 诗心随 DoT 跳） ─────────────────────────────────────────

    // 4/5 节拍：5 跳里只给 4 次；诗心到当前歌的上限就不给（连灵魂之声也不加）。
    [Fact]
    public void RepertoireGrowthFollowsTheFourOfFiveCadenceAndStopsAtTheCap()
    {
        var roll = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 45_000));

        // 5 跳（3 000..15 000）。军神诗心上限 4：前 4 跳各 +1 层 +5 灵魂之声，第 5 跳不给。
        roll.Advance(15_000);
        Assert.Equal(4, roll.Repertoire);
        Assert.Equal(20, roll.SoulVoice);

        // 再 5 跳：满层之后 `gained <= 0`，灵魂之声也不再涨。
        roll.Advance(15_000);
        Assert.Equal(4, roll.Repertoire);
        Assert.Equal(20, roll.SoulVoice);
    }

    // 贤者的叙事谣不给诗心层，但"获得诗心"照样给 +5 灵魂之声——灵魂之声封顶 100。
    [Fact]
    public void SoulVoiceGrowsOnGrantedTicksAndStopsAtTheCap()
    {
        var roll = BardRollout.Start(State(
            song: BardSong.MagesBallad, songRemainingMs: 45_000, soulVoice: 90));

        roll.Advance(3_000);
        Assert.Equal(95, roll.SoulVoice);
        Assert.Equal(0, roll.Repertoire);

        roll.Advance(3_000);
        Assert.Equal(100, roll.SoulVoice);

        roll.Advance(3_000);
        Assert.Equal(100, roll.SoulVoice);
    }

    // 没在唱歌时不给诗心也不给灵魂之声（歌自己的 `JudgeRepertoire` 第一句就是"没歌就返回"）。
    [Fact]
    public void NoSongMeansNoGaugeTick()
    {
        var roll = BardRollout.Start(State(songRemainingMs: 0));
        roll.Advance(15_000);
        Assert.Equal(0, roll.Repertoire);
        Assert.Equal(0, roll.SoulVoice);
    }

    // 满层 / 满灵魂之声的那一跳**记负分**：那一层真的丢了（世界既不进灵魂之声、也不给层）。
    // 放浪神满层丢「完美音调 2→3 层」的 140 + 5 点灵魂之声的 35；军神的层唱不了完美音调，只丢灵魂之声。
    [Fact]
    public void OverflowingTheGaugeChargesForTheLostStack()
    {
        var minuet = BardRollout.Start(State(
            song: BardSong.WanderersMinuet, songRemainingMs: 45_000, repertoire: 3, soulVoice: 50));
        minuet.Advance(3_000);
        Assert.Equal(-(BardRollout.RepertoireOverflowPotency + BardRollout.SoulVoiceOverflowPotency),
            minuet.Damage, 4);
        Assert.Equal(3, minuet.Repertoire);
        Assert.Equal(50, minuet.SoulVoice);

        var paeon = BardRollout.Start(State(
            song: BardSong.ArmysPaeon, songRemainingMs: 45_000, repertoire: 4, soulVoice: 50));
        paeon.Advance(3_000);
        Assert.Equal(-BardRollout.SoulVoiceOverflowPotency, paeon.Damage, 4);

        // 灵魂之声满 100：贤者没有层，只剩那 5 点灵魂之声的 35。
        var mages = BardRollout.Start(State(
            song: BardSong.MagesBallad, songRemainingMs: 45_000, soulVoice: 100));
        mages.Advance(3_000);
        Assert.Equal(-BardRollout.SoulVoiceOverflowPotency, mages.Damage, 4);
        Assert.Equal(100, mages.SoulVoice);

        // 两个溢出价是**收益参数**（`BardTuning.SoulVoiceOverflowPrice` / `RepertoireOverflowPrice`）：
        // `Start` 落先验，`Decide` 用当次参数集覆盖根 rollout；这里直接改字段验证结算读的是字段。
        var priced = BardRollout.Start(State(
            song: BardSong.WanderersMinuet, songRemainingMs: 45_000, repertoire: 3, soulVoice: 50));
        priced.SoulVoiceOverflowPrice = 10f;
        priced.RepertoireOverflowPrice = 20f;
        priced.Advance(3_000);
        Assert.Equal(-30d, priced.Damage, 4);
    }

    // 诗心没满时不计这笔：+1 层 +5 灵魂之声照旧。
    [Fact]
    public void AHealthyGaugeTickIsNotCharged()
    {
        var roll = BardRollout.Start(State(
            song: BardSong.WanderersMinuet, songRemainingMs: 45_000, repertoire: 1, soulVoice: 20));
        roll.Advance(3_000);
        Assert.Equal(0d, roll.Damage, 4);
        Assert.Equal(2, roll.Repertoire);
        Assert.Equal(25, roll.SoulVoice);
    }

    // ── ToState 桥 ────────────────────────────────────────────────────────────

    // 投影回 `BardState` 之后，伤害模型对同一批动作给出**逐位相同**的定价（倍率、窗内增量、歌的机会
    // 成本都靠这条投影一致）；时间推进之后资源也照实跟着走。
    [Fact]
    public void ToStateRoundTripsIntoTheDamageModel()
    {
        var frame = State(
            elapsedMs: 30_000, soulVoice: 40, repertoire: 2, codaCount: 1,
            song: BardSong.WanderersMinuet, songRemainingMs: 20_000,
            causticMs: 20_000, stormMs: 10_000, causticSnapshot: 1.1f, stormSnapshot: 1.2f,
            ragingMs: 10_000, radiantFinaleMs: 5_000, radiantFinaleStacks: 2);
        var roll = BardRollout.Start(frame);
        var projected = roll.ToState(frame);

        var actions = new[]
        {
            BardAction.BurstShot, BardAction.CausticBite, BardAction.Stormbite, BardAction.IronJaws,
            BardAction.ApexArrow, BardAction.EmpyrealArrow, BardAction.PitchPerfect,
            BardAction.RagingStrikes, BardAction.WanderersMinuet,
        };
        foreach (var action in actions)
        {
            Assert.Equal(
                BardDamageModel.ExpectedDamage(frame, action),
                BardDamageModel.ExpectedDamage(projected, action),
                4);
        }

        Assert.Equal(0L, projected.GcdRemainingMs);
        Assert.Equal(frame.ElapsedMs, projected.ElapsedMs);
        Assert.False(projected.PartyBuffActive);

        // 一跳之后：放浪神诗心 +1（上限 3）、灵魂之声 +5；时间偏移落在 `NowMs` / `ElapsedMs` 上。
        roll.Advance(3_000);
        var later = roll.ToState(frame);
        Assert.Equal(3, later.Repertoire);
        Assert.Equal(45, later.SoulVoice);
        Assert.Equal(frame.NowMs + 3_000, later.NowMs);
        Assert.Equal(frame.ElapsedMs + 3_000, later.ElapsedMs);
    }

    // ── 时间 ────────────────────────────────────────────────────────────────

    // `Advance` 只增：0 是 no-op，负的抛，累加等于各段之和。
    [Fact]
    public void NowMsOnlyMovesForward()
    {
        var roll = BardRollout.Start(State());

        roll.Advance(1_000);
        roll.Advance(2_500);
        Assert.Equal(3_500, roll.NowMs);

        roll.Advance(0);
        Assert.Equal(3_500, roll.NowMs);

        Assert.Throws<ArgumentOutOfRangeException>(() => roll.Advance(-1));
        Assert.Equal(3_500, roll.NowMs);
    }

    // ── B3：rollout 的诗心网格必须与世界一致 ──────────────────────────────

    [Fact]
    public void SongJudgementsUseTheSongsOwnThreeSecondGrid()
    {
        var natural = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 45_000));
        natural.Advance(45_000);
        Assert.Equal(14, natural.SongProcCount);

        var cutAt43 = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 45_000));
        cutAt43.Advance(43_000);
        Assert.Equal(14, cutAt43.SongProcCount);

        var armyAt34 = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 45_000));
        armyAt34.Advance(34_000);
        Assert.Equal(11, armyAt34.SongProcCount);

        var midSong = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 30_000));
        Assert.Equal(5, midSong.SongProcCount); // 已过 15 s：seed 的是历史判定数
    }

    [Fact]
    public void SongJudgementsAreIndependentOfDotTicks()
    {
        var roll = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 45_000));
        roll.Advance(2_900);
        roll.SubmitGcd(BardAction.CausticBite);

        roll.Advance(100); // 3.0 s：DoT 跳 + 歌判定同刻；歌判定只算一次
        Assert.Equal(1, roll.SongProcCount);
        Assert.True(roll.Damage > 0d);

        roll.Advance(3_000); // 6.0 s：DoT 又跳，但歌判定也到 2
        Assert.Equal(2, roll.SongProcCount);
    }

    [Fact]
    public void NoSongMeansNoSongJudgements()
    {
        var roll = BardRollout.Start(State(causticMs: 45_000));
        roll.Advance(9_000);

        Assert.Equal(0, roll.SongProcCount);
        Assert.Equal(0, roll.Repertoire);
        Assert.True(roll.Damage > 0d); // DoT 仍在跳，只是不给诗心
    }

    [Fact]
    public void SwitchingSongsResetsTheJudgementPhase()
    {
        var roll = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 45_000));
        roll.Advance(10_000);
        Assert.Equal(3, roll.SongProcCount);

        roll.SubmitOgcd(BardAction.WanderersMinuet);
        Assert.Equal(0, roll.SongProcCount);
        roll.Advance(2_999);
        Assert.Equal(0, roll.SongProcCount);
        roll.Advance(1);
        Assert.Equal(1, roll.SongProcCount);
    }

    [Fact]
    public void DotTicksAndSongJudgementsOffsetByOneHundredMilliseconds()
    {
        var roll = BardRollout.Start(State(elapsedMs: 100, song: BardSong.ArmysPaeon, songRemainingMs: 45_000, causticMs: 45_000));

        roll.Advance(2_900); // 2.9 s：DoT 跳，歌还没判
        Assert.Equal(1, TickCount(roll));
        Assert.Equal(0, roll.SongProcCount);

        roll.Advance(100); // 3.0 s：歌判定
        Assert.Equal(1, roll.SongProcCount);

        roll.Advance(2_900); // 5.9 s：DoT 再跳，歌还没判
        Assert.Equal(2, TickCount(roll));
        Assert.Equal(1, roll.SongProcCount);

        roll.Advance(100); // 6.0 s：歌再判
        Assert.Equal(2, roll.SongProcCount);
    }

    [Fact]
    public void MidSongStartUsesTheRemainingPhase()
    {
        var mid = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 42_100));
        Assert.Equal(100, mid.MsToNextSongTick()); // 已过 2.9 s，下一次在 3.0 s

        var cutAt43 = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 42_100));
        cutAt43.Advance(40_100); // 歌总共 43 s（已过 2.9 s）
        Assert.Equal(14, cutAt43.SongProcCount);

        var armyAt34 = BardRollout.Start(State(song: BardSong.ArmysPaeon, songRemainingMs: 42_100));
        armyAt34.Advance(31_100); // 歌总共 34 s
        Assert.Equal(11, armyAt34.SongProcCount);
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    // 一跳 20 点伤害（烈毒咬箭）→ 跳数 = Damage / 20。
    private static int TickCount(in BardRollout roll) => (int)Math.Round(roll.Damage / 20d);

    private static BardState State(
        long elapsedMs = 0,
        long gcdRemainingMs = 0,
        int soulVoice = 0,
        int repertoire = 0,
        int codaCount = 0,
        BardSong song = BardSong.None,
        long songRemainingMs = 0,
        long causticMs = 0,
        long stormMs = 0,
        float causticSnapshot = 1f,
        float stormSnapshot = 1f,
        long ragingMs = 0,
        long battleVoiceMs = 0,
        long radiantFinaleMs = 0,
        int radiantFinaleStacks = 0,
        bool hasBarrage = false,
        bool hasHawksEye = false,
        bool hasBlastReady = false,
        bool hasResonantReady = false,
        bool hasEncoreReady = false,
        int encoreStacks = 0) =>
        new BardState(
            NowMs: elapsedMs,
            ElapsedMs: elapsedMs,
            Song: song,
            SongRemainingMs: songRemainingMs,
            Repertoire: repertoire,
            SoulVoice: soulVoice,
            CodaCount: codaCount,
            CausticRemainingMs: causticMs,
            StormRemainingMs: stormMs,
            RagingRemainingMs: ragingMs,
            BattleVoiceRemainingMs: battleVoiceMs,
            RadiantFinaleRemainingMs: radiantFinaleMs,
            RadiantFinaleStacks: radiantFinaleStacks,
            HasHawksEye: hasHawksEye,
            HasBarrage: hasBarrage,
            HasBlastReady: hasBlastReady,
            HasResonantReady: hasResonantReady,
            HasEncoreReady: hasEncoreReady,
            EncoreStacks: encoreStacks,
            HostileCount: 1,
            Threat: 0f,
            PlayerHpPercent: 100,
            PartyMinHpPercent: 100,
            GcdRemainingMs: gcdRemainingMs,
            RemainingWeaveCapacity: 2,
            InCombat: true)
        {
            CausticSnapshotMultiplier = causticSnapshot,
            StormSnapshotMultiplier = stormSnapshot,
        };
}
