using System.Numerics;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 队友支援窗口的跨层契约：包看不到世界（`SimulatedPartySpec` 在训练/模拟工程里），
/// 所以 `BardObservation` 有意重复了一份常量。两边不一致不会报错，只会让策略相位与世界的 +15% 错开；
/// 这组测试就是那道闸，只钉非特征部分。
/// </summary>
public class BardObservationContractTests
{
    private const long NowMs = 100_000;

    // 包侧常量 vs 世界侧 spec：周期 / 默认起点 / 时长 / 倍率必须逐项相等。
    //
    // **起点钉的是默认档位**：真正的起点是实例值（`PartyWindowStartMs`，按"起手打几发 GCD"下发），
    // 所以"包与世界同相位"由 `BardPartyWindowParityTests` 按派生出来的那份模板逐档钉，
    // 这里只保证"谁都没设时两边是同一个数"。
    [Fact]
    public void PackageConstantsMatchTheWorld()
    {
        var spec = SimulatedPartySpec.Default;
        Assert.Equal(BardObservation.PartyBuffCycleMs, spec.CycleMs);
        Assert.Equal(BardObservation.DefaultPartyBuffStartMs, spec.SupportStartMs);
        Assert.Equal(BardObservation.PartyBuffDurationMs, spec.SupportDurationMs);
        Assert.Equal(1.15f, spec.SupportFactor);
        Assert.Equal(25_000L, spec.SupportStartMs + spec.SupportDurationMs);
        Assert.Equal(30_000L, BardObservation.PartyBuffLookaheadMs);
    }

    // 六个采样点覆盖三个区间：窗口前（0 / 4 900）、窗口内（5 000 / 24 900）、窗口后（25 000）、
    // 第二个周期的同一相位（125 000）。`NextPartyBuffMs` 的语义是"还有多久进窗口"：窗口内是 0。
    [Theory]
    [InlineData(0L, false, 5_000L)]
    [InlineData(4_900L, false, 100L)]
    [InlineData(5_000L, true, 0L)]
    [InlineData(24_900L, true, 0L)]
    [InlineData(25_000L, false, 100_000L)]
    [InlineData(125_000L, true, 0L)]
    public void ObservationReportsTheWindowPhase(long elapsedMs, bool active, long nextMs)
    {
        var observation = new BardObservation();
        observation.ResumeAt(elapsedMs, NowMs);
        observation.Refresh(Frame(NowMs));

        Assert.Equal(active, observation.State.PartyBuffActive);
        Assert.Equal(nextMs, observation.State.NextPartyBuffMs);
    }

    // 世界侧只读事实：帧里没有可攻击目标、没有量谱、不在倒计时里；时间由 `ResumeAt` 给定。
    private static CombatFrame Frame(long nowMs) => new(
        new CombatFrameHeader(nowMs, 1, 1),
        new PlayerSnapshot(
            1, JobId.Bard, 100, Vector3.Zero, 0, 100, 100, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: true, CurrentTargetObjectId: 2),
        new CurrentTargetSnapshot(2),
        ReadOnlyMemory<PartyMemberSnapshot>.Empty,
        ReadOnlyMemory<EntitySnapshot>.Empty,
        ReadOnlyMemory<StatusSnapshot>.Empty,
        null,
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
}

