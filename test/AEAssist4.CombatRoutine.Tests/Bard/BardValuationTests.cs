using System.Numerics;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// P1a：8 个手写估值标量交给训练。`BardValuation` 是它们**唯一的解释器**——基准、公式、夹取、
/// floor/cap 校正都只在这里；调用点不再夹第二次。
/// <para>
/// 前半段钉映射表与边界；后半段用真实观测链（`BardObservation`）钉"倍率只乘开关价"：
/// 那是 `BurstSwitchScale` 最容易写错的地方（乘到窗内保底价上就变成"爆发窗里反而怂"）。
/// </para>
/// </summary>
public class BardValuationTests
{
    // 旧 388 布局只给 `BardValuation.FromWeights` 的解码测试用；生产基因组是 10 维 BardTuning。
    private const int LegacyTotal = 388;
    private const int LegacyValuation = 380;

    // 先验 0 必须逐位等于 2026-10-26 之前的硬编码常数，否则旧布局先验的零回退保证不成立。
    [Fact]
    public void PriorEqualsTodaysHardcodedConstants()
    {
        var prior = BardValuation.Prior;
        Assert.Equal(8_000L, prior.DotRefreshWindowMs);
        Assert.Equal(45_000L, prior.SongOpportunityDivisorMs);
        Assert.Equal(60f, prior.SameSongReprice);
        Assert.Equal(7f, prior.ApexSlope);
        Assert.Equal(140f, prior.ApexFloor);
        Assert.Equal(700f, prior.ApexCap);
        Assert.Equal(1f, prior.BurstSwitchScale);
        Assert.Equal(30_000L, prior.PartyBuffLookaheadMs);

        // `default` span 与"长度 388、估值段全 0"必须是同一份口径。
        Assert.Equal(prior, BardValuation.FromWeights(default));
        Assert.Equal(prior, BardValuation.FromWeights(new float[LegacyTotal]));
    }

    // 映射表：`base × (1 + w)`；`BurstSwitchScale` 是 `1 + w`（不乘基准）。抽几个中间值。
    [Fact]
    public void EachScalarFollowsItsContractFormula()
    {
        Assert.Equal(10_000L, With(0, 0.25f).DotRefreshWindowMs);      // 8 000 × 1.25
        Assert.Equal(67_500L, With(1, 0.5f).SongOpportunityDivisorMs); // 45 000 × 1.5
        Assert.Equal(90f, With(2, 0.5f).SameSongReprice);              // 60 × 1.5
        Assert.Equal(10.5f, With(3, 0.5f).ApexSlope);                  // 7 × 1.5
        Assert.Equal(210f, With(4, 0.5f).ApexFloor);                   // 140 × 1.5
        Assert.Equal(525f, With(5, -0.25f).ApexCap);                  // 700 × 0.75
        Assert.Equal(1.5f, With(6, 0.5f).BurstSwitchScale);            // 1 + 0.5
        Assert.Equal(45_000L, With(7, 0.5f).PartyBuffLookaheadMs);     // 30 000 × 1.5
    }

    // 每个维贴住上下界：先算再夹，夹出来的就是契约里的边界值。
    [Fact]
    public void EachScalarIsClampedAtItsContractBounds()
    {
        Assert.Equal(3_000L, With(0, -10f).DotRefreshWindowMs);
        Assert.Equal(15_000L, With(0, 10f).DotRefreshWindowMs);
        Assert.Equal(20_000L, With(1, -10f).SongOpportunityDivisorMs);
        Assert.Equal(90_000L, With(1, 10f).SongOpportunityDivisorMs);
        Assert.Equal(0f, With(2, -10f).SameSongReprice);
        Assert.Equal(200f, With(2, 10f).SameSongReprice);
        Assert.Equal(2f, With(3, -10f).ApexSlope);
        Assert.Equal(15f, With(3, 10f).ApexSlope);
        Assert.Equal(100f, With(4, -10f).ApexFloor);
        Assert.Equal(220f, With(4, 10f).ApexFloor);
        Assert.Equal(400f, With(5, -10f).ApexCap);
        Assert.Equal(800f, With(5, 10f).ApexCap);
        Assert.Equal(0.4f, With(6, -10f).BurstSwitchScale);
        Assert.Equal(2.5f, With(6, 10f).BurstSwitchScale);
        Assert.Equal(10_000L, With(7, -10f).PartyBuffLookaheadMs);
        Assert.Equal(60_000L, With(7, 10f).PartyBuffLookaheadMs);
    }

    // floor/cap 的相互校正：契约要求夹取后 `ApexFloor <= ApexCap - 100`。
    // **按今天的边界（floor ≤ 220、cap ≥ 400）`FromWeights` 永远到不了那条分支**——所以拿真实
    // 权重去断言"floor ≤ cap − 100"是删掉校正也照样绿的假网。这里拆成两条：纯函数喂极端值，
    // 外加一条"今天这组边界下必然成立"的健全性检查。
    [Fact]
    public void FloorWithinCapKeepsTheApexSlopeAlive()
    {
        // 380 会顶到 400 的 cap，校正把它压到 300：斜率至少还有 100 的行程。
        Assert.Equal(300f, BardValuation.FloorWithinCap(380f, 400f));
        Assert.Equal(140f, BardValuation.FloorWithinCap(140f, 700f));
        Assert.Equal(220f, BardValuation.FloorWithinCap(220f, 320f));

        // 今天这组边界下永远不会触发：floor ≤ 220、cap ≥ 400，差值至少 180。
        float[] weights = [-10f, -1f, -0.5f, 0f, 0.5f, 1f, 10f];
        foreach (var floorWeight in weights)
        {
            foreach (var capWeight in weights)
            {
                var valuation = With(4, floorWeight, 5, capWeight);
                Assert.True(valuation.ApexFloor <= valuation.ApexCap - 100f,
                    $"floor={valuation.ApexFloor} cap={valuation.ApexCap} w=({floorWeight},{capWeight})");
            }
        }
    }

    // `BurstSwitchScale` 只乘"现在交值多少"的开关价；"已经在窗内"的廉价价（猛者 120 / 战斗之声 80 /
    // 乱射 100）不乘。乘错就会在爆发窗里反而怂，这正是 P7 记过的坑。
    [Fact]
    public void BurstSwitchScaleOnlyMultipliesTheSwitchPrice()
    {
        var normal = Observe(Frame(NoBuffs()));
        var doubled = Observe(Frame(NoBuffs()), With(6, 1f)); // 1 + 1 = 2

        // 开关价：四个都按倍率走。
        Assert.Equal(750f, normal.View(BardAction.RagingStrikes).Potency);
        Assert.Equal(1_500f, doubled.View(BardAction.RagingStrikes).Potency);
        Assert.Equal(400f, normal.View(BardAction.BattleVoice).Potency);
        Assert.Equal(800f, doubled.View(BardAction.BattleVoice).Potency);
        Assert.Equal(250f, normal.View(BardAction.RadiantFinale).Potency);
        Assert.Equal(500f, doubled.View(BardAction.RadiantFinale).Potency);
        Assert.Equal(560f, normal.View(BardAction.Barrage).Potency);
        Assert.Equal(1_120f, doubled.View(BardAction.Barrage).Potency);

        // 不是开关的量（绝峰箭）不受影响：420 = 140 + 7×(60−20)。
        Assert.Equal(420f, normal.View(BardAction.ApexArrow).Potency);
        Assert.Equal(420f, doubled.View(BardAction.ApexArrow).Potency);

        // 窗内廉价价不乘：buff 已经在身上时只值保住它的一点点。
        var buffedNormal = Observe(Frame(NoBuffs(), BurstBuffs()));
        var buffedDoubled = Observe(Frame(NoBuffs(), BurstBuffs()), With(6, 1f));
        Assert.Equal(120f, buffedNormal.View(BardAction.RagingStrikes).Potency);
        Assert.Equal(120f, buffedDoubled.View(BardAction.RagingStrikes).Potency);
        Assert.Equal(80f, buffedNormal.View(BardAction.BattleVoice).Potency);
        Assert.Equal(80f, buffedDoubled.View(BardAction.BattleVoice).Potency);
        Assert.Equal(100f, buffedNormal.View(BardAction.Barrage).Potency);
        Assert.Equal(100f, buffedDoubled.View(BardAction.Barrage).Potency);
    }

    // `SameSongReprice` / `SongOpportunityDivisorMs` 走同一份估值：同歌重唱价与换歌分母分别按各自的值算。
    // `DotRefreshWindowMs` 已不参与观测定价（A8b-2 起三条 DoT 恒按倍率快照口径）：它只影响候选资格门
    // （`IronJawsDue`）与意图标签，窗口收窄/放宽都不改这里的读数。
    [Fact]
    public void ObservationReadsTheValuationNotTheOldConstants()
    {
        // 剩 6 秒、只有烈毒咬箭在场、倍率恒 1 ⇒ 刷新增量 0，伶牙俐齿恒为 100（本体）。
        foreach (var valuation in new[] { With(0, -0.5f), With(0, 1f) }) // 8 000 → 4 000 / 16 000
        {
            var observation = Observe(Frame(NoBuffs(), Status(2, BardStatusIds.CausticBite, 6_000)), valuation);
            Assert.Equal(100f, observation.View(BardAction.IronJaws).Potency);
        }

        // 同歌重唱价（slot 2）：唱的是**当前这首歌**时只值"续时长"的价，不走换歌公式。
        var singing = Frame(Song(BardSong.WanderersMinuet, 30_000));
        Assert.Equal(60f, Observe(singing).View(BardAction.WanderersMinuet).Potency);
        Assert.Equal(120f, Observe(singing, With(2, 1f)).View(BardAction.WanderersMinuet).Potency);

        // 换歌分母（slot 1）：机会成本 = 当前歌价值 × 剩余 / 分母。+50% 分母 ⇒ 扣得更少。
        var normalSong = Observe(singing).View(BardAction.MagesBallad).Potency;
        var cheapSong = Observe(singing, With(1, 0.5f)).View(BardAction.MagesBallad).Potency;
        Assert.Equal(480f - (500f * 30_000 / 45_000f), normalSong, 2);
        Assert.Equal(480f - (500f * 30_000 / 67_500f), cheapSong, 2);
        Assert.True(cheapSong > normalSong, "a bigger divisor must make switching cheaper, not costlier");
    }

    // ── 脚手架 ──────────────────────────────────────────────────────

    // 只设一维权重；其余维全 0。
    private static BardValuation With(int slot, float weight)
    {
        var weights = new float[LegacyTotal];
        weights[LegacyValuation + slot] = weight;
        return BardValuation.FromWeights(weights);
    }

    // 同时设两维权重（floor/cap 校正用）。
    private static BardValuation With(int firstSlot, float first, int secondSlot, float second)
    {
        var weights = new float[LegacyTotal];
        weights[LegacyValuation + firstSlot] = first;
        weights[LegacyValuation + secondSlot] = second;
        return BardValuation.FromWeights(weights);
    }

    private static BardObservation Observe(CombatFrame frame, BardValuation? valuation = null)
    {
        var observation = new BardObservation();
        if (valuation is { } value)
            observation.Valuation = value;
        observation.Refresh(frame);
        return observation;
    }

    private static BardGauge NoBuffs() => new(BardSong.None, 0, 0, 60, BardCoda.None, BardCoda.None, BardCoda.None);

    // 正在唱某一首歌、还剩 `remainingMs`：同歌重唱价与换歌机会成本都靠它。
    private static BardGauge Song(BardSong song, long remainingMs) =>
        new(song, remainingMs, 0, 60, BardCoda.None, BardCoda.None, BardCoda.None);

    // 帧：满级诗人、有目标、在战斗中；量谱与状态由调用方铺。
    private static CombatFrame Frame(BardGauge gauge, params StatusSnapshot[] statuses) => new(
        new CombatFrameHeader(1_000, 1, 1),
        new PlayerSnapshot(
            1, JobId.Bard, 100, Vector3.Zero, 0, 10_000, 10_000, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: true, CurrentTargetObjectId: 2),
        new CurrentTargetSnapshot(2),
        ReadOnlyMemory<PartyMemberSnapshot>.Empty,
        ReadOnlyMemory<EntitySnapshot>.Empty,
        statuses,
        new JobGaugePayload(JobGaugeKind.Bard, 1, gauge),
        ReadOnlyMemory<ActionStateSnapshot>.Empty,
        new EncounterSnapshot(
            InCombat: true,
            CombatElapsedMs: null,
            CountdownRemainingMs: null,
            TerritoryId: 1,
            ContentId: 1,
            DutyState.InProgress,
            WeatherId: 1,
            IsPvp: false,
            IsHighEndDuty: true,
            IsLevelSynced: false,
            SyncedLevel: null)
        {
            InBossBattle = true,
            InMission = true,
        },
        default,
        default,
        default,
        default,
        default);

    // 玩家自己施加的状态（`OwnedStatusRemaining` 要求 source = 玩家）。
    private static StatusSnapshot Status(ulong targetObjectId, uint statusId, long remainingMs) =>
        new(targetObjectId, statusId, 1, remainingMs, 1);

    private static StatusSnapshot[] BurstBuffs() =>
    [
        Status(1, BardStatusIds.RagingStrikes, 20_000),
        Status(1, BardStatusIds.BattleVoice, 20_000),
        Status(1, BardStatusIds.Barrage, 20_000),
    ];
}
