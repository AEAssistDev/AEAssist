using System.Numerics;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// P1a：8 个手写估值标量交给训练。`BardValuation` 是它们**唯一的解释器**——基准与夹取只在这里；
/// 调用点不再夹第二次。只有 DoT 刷新窗可训，其余七维是固定基准（旧 388 维权重解码器已随 X1 删除）。
/// <para>
/// 前半段钉先验与可训维边界；后半段用真实观测链（`BardObservation`）钉"倍率只乘开关价"：
/// 那是 `BurstSwitchScale` 最容易写错的地方（乘到窗内保底价上就变成"爆发窗里反而怂"）。
/// </para>
/// </summary>
public class BardValuationTests
{
    // 先验必须逐位等于 2026-10-26 之前的硬编码常数，否则零回退保证不成立。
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

        // 先验路径：从先验基因组构造的估值与 `Prior` 是同一份。
        Assert.Equal(prior, BardValuation.FromTuning(BardTuning.Prior));
    }

    // `BurstSwitchScale` 只乘"现在交值多少"的开关价；"已经在窗内"的廉价价（猛者 120 / 战斗之声 80 /
    // 乱射 100）不乘。乘错就会在爆发窗里反而怂，这正是 P7 记过的坑。
    [Fact]
    public void BurstSwitchScaleOnlyMultipliesTheSwitchPrice()
    {
        var normal = Observe(Frame(NoBuffs()));
        var doubled = Observe(Frame(NoBuffs()), BardValuation.Prior with { BurstSwitchScale = 2f });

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
        var buffedDoubled = Observe(Frame(NoBuffs(), BurstBuffs()), BardValuation.Prior with { BurstSwitchScale = 2f });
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
        var narrowWindow = BardValuation.FromTuning(BardTuning.Prior with { DotRefreshWindowMs = 4_000L });
        var wideWindow = BardValuation.FromTuning(BardTuning.Prior with { DotRefreshWindowMs = 16_000L });
        foreach (var valuation in new[] { narrowWindow, wideWindow })
        {
            var observation = Observe(Frame(NoBuffs(), Status(2, BardStatusIds.CausticBite, 6_000)), valuation);
            Assert.Equal(100f, observation.View(BardAction.IronJaws).Potency);
        }

        // 同歌重唱价：唱的是**当前这首歌**时只值"续时长"的价，不走换歌公式。
        var singing = Frame(Song(BardSong.WanderersMinuet, 30_000));
        Assert.Equal(60f, Observe(singing).View(BardAction.WanderersMinuet).Potency);
        Assert.Equal(120f, Observe(singing, BardValuation.Prior with { SameSongReprice = 120f })
            .View(BardAction.WanderersMinuet).Potency);

        // 换歌分母：机会成本 = 当前歌价值 × 剩余 / 分母。67 500（+50 %）⇒ 扣得更少。
        var normalSong = Observe(singing).View(BardAction.MagesBallad).Potency;
        var cheapSong = Observe(singing, BardValuation.Prior with { SongOpportunityDivisorMs = 67_500L })
            .View(BardAction.MagesBallad).Potency;
        Assert.Equal(480f - (500f * 30_000 / 45_000f), normalSong, 2);
        Assert.Equal(480f - (500f * 30_000 / 67_500f), cheapSong, 2);
        Assert.True(cheapSong > normalSong, "a bigger divisor must make switching cheaper, not costlier");
    }

    // ── 脚手架 ──────────────────────────────────────────────────────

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

