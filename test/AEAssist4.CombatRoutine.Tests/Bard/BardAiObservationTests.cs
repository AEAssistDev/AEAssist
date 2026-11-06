using System.Numerics;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 观察层的"这一把打了多久"必须从开打/倒计时锚起，而不是从 rotation 被选中锚起。
// 真机上玩家通常在倒计时前就选中 ACR；旧实现把选中时刻当战斗起点，开打时 `ElapsedMs` 已经
// 是几分钟，第一层的"开场 20 秒"特征恒 0，整段起手相位错位（2026-10-19 真机反馈）。
public class BardAiObservationTests
{
    [Fact]
    public void ElapsedMsReanchorsAtPullNotAtRotationSelection()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(1_000, inCombat: false, countdown: null));
        Assert.Equal(0, observation.State.ElapsedMs);

        // 选了 ACR 但还没开打：时间继续走，但这不该是"战斗已进行了 60 秒"。
        observation.Refresh(Frame(61_000, inCombat: false, countdown: null));
        Assert.Equal(60_000, observation.State.ElapsedMs);

        // 进入战斗的边沿 = 新的一把。
        observation.Refresh(Frame(62_000, inCombat: true, countdown: null));
        Assert.Equal(0, observation.State.ElapsedMs);

        observation.Refresh(Frame(63_000, inCombat: true, countdown: null));
        Assert.Equal(1_000, observation.State.ElapsedMs);
    }

    [Fact]
    public void CountdownEndReanchorsTheFightClock()
    {
        var observation = new BardObservation();

        observation.Refresh(Frame(10_000, inCombat: false, countdown: 15_000));
        Assert.Equal(0, observation.State.ElapsedMs);

        observation.Refresh(Frame(24_000, inCombat: false, countdown: 1_000));
        Assert.Equal(14_000, observation.State.ElapsedMs);

        // 倒计时归零、进入战斗：战斗时钟从 0 开始，而不是把 15 秒倒计时算进去。
        observation.Refresh(Frame(25_000, inCombat: true, countdown: null));
        Assert.Equal(0, observation.State.ElapsedMs);

        observation.Refresh(Frame(26_000, inCombat: true, countdown: null));
        Assert.Equal(1_000, observation.State.ElapsedMs);
    }

    private static CombatFrame Frame(long nowMs, bool inCombat, long? countdown) => new(
        new CombatFrameHeader(nowMs, 1, 1),
        new PlayerSnapshot(
            1, JobId.Bard, 100, Vector3.Zero, 0, 100, 100, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: inCombat, CurrentTargetObjectId: 2),
        new CurrentTargetSnapshot(2),
        ReadOnlyMemory<PartyMemberSnapshot>.Empty,
        ReadOnlyMemory<EntitySnapshot>.Empty,
        ReadOnlyMemory<StatusSnapshot>.Empty,
        null,
        ReadOnlyMemory<ActionStateSnapshot>.Empty,
        new EncounterSnapshot(
            InCombat: inCombat,
            CombatElapsedMs: null,
            CountdownRemainingMs: countdown,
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
}

