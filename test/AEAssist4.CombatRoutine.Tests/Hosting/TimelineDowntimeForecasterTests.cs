using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 宿主时间轴层的血量阈值退场停手预测（<see cref="TimelineDowntimeForecaster"/>）：
/// 斜率拟合、阈值到达、时间门、转移 entryOffset 与阶段/战斗状态复位。
/// </summary>
public sealed class TimelineDowntimeForecasterTests
{
    private const uint BossDataId = 15708;
    private const uint BossMaxHp = 1_000_000;

    private static TimelinePhaseTrigger RetireTrigger(float hpPercent = 2f, long timeGateMs = 0)
    {
        var hp = TimelinePhaseTrigger.HpBelow(hpPercent, entityDataId: BossDataId);
        var targetable = TimelinePhaseTrigger.TargetableChanged(false, entityDataId: BossDataId);
        return timeGateMs > 0
            ? TimelinePhaseTrigger.All(new[] { hp, targetable, TimelinePhaseTrigger.Time(timeGateMs) })
            : TimelinePhaseTrigger.All(new[] { hp, targetable });
    }

    private static TimelineSchedule BuildSchedule(
        TimelinePhaseTrigger? trigger = null,
        long entryOffsetMs = 0,
        long targetWindowOffsetMs = 0,
        long targetWindowDurationMs = 3_000,
        TimelineWindowFlags targetWindowFlags = TimelineWindowFlags.Untargetable)
    {
        var p1 = new TimelinePhase(
            "p1", null, null,
            Array.Empty<TimelinePhaseScript>(),
            Array.Empty<TimelineEncounterEvent>(),
            new[]
            {
                new TimelinePhaseTransition("p1-end", trigger ?? RetireTrigger(), 3)
                {
                    EntryOffsetMs = entryOffsetMs,
                },
            },
            Array.Empty<TimelinePhaseSyncPoint>());
        var p1End = new TimelinePhase(
            "p1-end", null, null,
            new[] { new TimelinePhaseScript(targetWindowOffsetMs, targetWindowDurationMs, targetWindowFlags) },
            Array.Empty<TimelineEncounterEvent>(),
            Array.Empty<TimelinePhaseTransition>(),
            Array.Empty<TimelinePhaseSyncPoint>());
        return new TimelineSchedule(300_000, [], [], [], [], [], new TimelinePhaseGraph("p1", new[] { p1, p1End }));
    }

    private static EntitySnapshot Boss(float hpPercent, bool targetable = true) =>
        new(999UL, BossDataId, CombatEntityCategory.Hostile, new Vector3(0, 0, 5), 1f, 0f,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsTargetable: targetable, IsHostile: true, IsDead: false, InCombat: true,
            CurrentHp: (uint)(BossMaxHp * hpPercent / 100), MaxHp: BossMaxHp, CurrentMp: 0, MaxMp: 0,
            CurrentTargetObjectId: null)
        {
            IsBoss = true,
        };

    private static TimelineDowntimeForecast Observe(
        TimelineDowntimeForecaster forecaster,
        HeadlessCombatHarness harness,
        TimelineSchedule schedule,
        TimelinePhaseState phaseState,
        long combatElapsedMs,
        bool inCombat = true)
    {
        harness.Encounter = new EncounterSnapshot(
            inCombat, inCombat ? combatElapsedMs : 0, null, 1, 1, DutyState.InProgress, 1, false, true, false, null);
        TimelineDowntimeForecast result = default;
        Assert.True(harness.Publish(frame => result = forecaster.Observe(in frame, schedule, phaseState)));
        return result;
    }

    private static TimelineDowntimeForecast RunLinearHp(
        TimelineDowntimeForecaster forecaster,
        HeadlessCombatHarness harness,
        TimelineSchedule schedule,
        TimelinePhaseState phaseState,
        long upToMs,
        bool targetable = true)
    {
        TimelineDowntimeForecast last = default;
        for (long t = 0; t <= upToMs; t += 250)
        {
            var hp = 10f - t / 1_000f;
            harness.Entities.Clear();
            harness.Entities.Add(Boss(hp, targetable));
            last = Observe(forecaster, harness, schedule, phaseState, t);
        }
        return last;
    }

    [Fact]
    public void PredictsHpThresholdDowntimeFromSlope()
    {
        var schedule = BuildSchedule();
        var forecaster = new TimelineDowntimeForecaster();
        var harness = new HeadlessCombatHarness();
        var phase = new TimelinePhaseState("p1", 60_000, 0);

        // 1 秒内的样本跨度不足以拟合。
        var tooEarly = RunLinearHp(forecaster, harness, schedule, phase, 1_000);
        Assert.False(tooEarly.IsValid);

        // 1% / 秒匀速掉血：8 秒后到 2% 阈值。
        var predicted = RunLinearHp(forecaster, harness, schedule, phase, 7_000);
        Assert.True(predicted.IsValid);
        Assert.Equal(8_000, predicted.DowntimeAtMs);
        Assert.Equal(TimelineWindowFlags.Untargetable, predicted.WindowFlags);
        Assert.Equal(TimelineDowntimeForecastSource.HpThreshold, predicted.Source);
        Assert.Equal("p1-end", predicted.TargetPhaseId);

        // 到达阈值：按 1ms 处理。
        var reached = RunLinearHp(forecaster, harness, schedule, phase, 8_000);
        Assert.True(reached.IsValid);
        Assert.Equal(8_001, reached.DowntimeAtMs);
    }

    [Fact]
    public void TargetableFalseAndPhaseChangeResetOrTerminateForecast()
    {
        var schedule = BuildSchedule();
        var forecaster = new TimelineDowntimeForecaster();
        var harness = new HeadlessCombatHarness();
        var phase = new TimelinePhaseState("p1", 60_000, 0);

        var predicted = RunLinearHp(forecaster, harness, schedule, phase, 7_000);
        Assert.True(predicted.IsValid);

        // 目标已不可选中：立即停手。
        harness.Entities.Clear();
        harness.Entities.Add(Boss(3f, targetable: false));
        var untargetable = Observe(forecaster, harness, schedule, phase, 7_250);
        Assert.True(untargetable.IsValid);
        Assert.Equal(7_251, untargetable.DowntimeAtMs);

        // 离开当前阶段后不再沿用上一阶段的预测。
        var nextPhase = new TimelinePhaseState("other", 0, 1);
        harness.Entities.Clear();
        harness.Entities.Add(Boss(3f));
        var changed = Observe(forecaster, harness, schedule, nextPhase, 7_500);
        Assert.False(changed.IsValid);
    }

    [Fact]
    public void OutOfCombatOrMissingDowntimeWindowYieldsNoForecast()
    {
        var schedule = BuildSchedule();
        var forecaster = new TimelineDowntimeForecaster();
        var harness = new HeadlessCombatHarness();
        var phase = new TimelinePhaseState("p1", 60_000, 0);

        var predicted = RunLinearHp(forecaster, harness, schedule, phase, 7_000);
        Assert.True(predicted.IsValid);

        harness.Entities.Clear();
        harness.Entities.Add(Boss(3f));
        var outOfCombat = Observe(forecaster, harness, schedule, phase, 7_250, inCombat: false);
        Assert.False(outOfCombat.IsValid);

        var noWindow = new TimelineSchedule(300_000, [], [], [], [], [],
            new TimelinePhaseGraph("p1", new[]
            {
                new TimelinePhase("p1", null, null, Array.Empty<TimelinePhaseScript>(),
                    Array.Empty<TimelineEncounterEvent>(),
                    new[] { new TimelinePhaseTransition("p1-end", RetireTrigger(), 3) },
                    Array.Empty<TimelinePhaseSyncPoint>()),
                new TimelinePhase("p1-end", null, null, Array.Empty<TimelinePhaseScript>(),
                    Array.Empty<TimelineEncounterEvent>(),
                    Array.Empty<TimelinePhaseTransition>(),
                    Array.Empty<TimelinePhaseSyncPoint>()),
            }));
        var forecaster2 = new TimelineDowntimeForecaster();
        var harness2 = new HeadlessCombatHarness();
        var none = RunLinearHp(forecaster2, harness2, noWindow, phase, 7_000);
        Assert.False(none.IsValid);
    }

    [Fact]
    public void TimeGateDelaysOrSuppressesForecastWithinCap()
    {
        var phase = new TimelinePhaseState("p1", 5_000, 0);
        var schedule = BuildSchedule(RetireTrigger(timeGateMs: 12_000));

        var forecaster = new TimelineDowntimeForecaster();
        var harness = new HeadlessCombatHarness();
        // 时间门剩余 7 秒，大于斜率估算的 1 秒，但仍在 8 秒上限内。
        var gated = RunLinearHp(forecaster, harness, schedule, phase, 7_000);
        Assert.True(gated.IsValid);
        Assert.Equal(14_000, gated.DowntimeAtMs);

        // 时间门剩余超过 8 秒上限：不输出预测。
        var early = new TimelinePhaseState("p1", 0, 0);
        var forecaster2 = new TimelineDowntimeForecaster();
        var harness2 = new HeadlessCombatHarness();
        var suppressed = RunLinearHp(forecaster2, harness2, schedule, early, 7_000);
        Assert.False(suppressed.IsValid);
    }

    [Fact]
    public void EntryOffsetIsDeductedAndSkippedWhenWindowAlreadyMissed()
    {
        // 转移带 entryOffset 2 秒、目标停手窗在阶段入口后 3 秒：剩余的停手时刻只再等 1 秒。
        var schedule = BuildSchedule(entryOffsetMs: 2_000, targetWindowOffsetMs: 3_000);
        var phase = new TimelinePhaseState("p1", 60_000, 0);
        var forecaster = new TimelineDowntimeForecaster();
        var harness = new HeadlessCombatHarness();
        var shifted = RunLinearHp(forecaster, harness, schedule, phase, 7_000);
        Assert.True(shifted.IsValid);
        Assert.Equal(9_000, shifted.DowntimeAtMs);

        // entryOffset 已越过整个停手窗（3s 窗在 6s 结束，入场即 7s）：这条边不参与预测。
        var missed = BuildSchedule(entryOffsetMs: 7_000, targetWindowOffsetMs: 3_000, targetWindowDurationMs: 3_000);
        var forecaster2 = new TimelineDowntimeForecaster();
        var harness2 = new HeadlessCombatHarness();
        var none = RunLinearHp(forecaster2, harness2, missed, phase, 7_000);
        Assert.False(none.IsValid);
    }

    [Fact]
    public void HighestPriorityHpEdgeWins()
    {
        var p1 = new TimelinePhase(
            "p1", null, null,
            Array.Empty<TimelinePhaseScript>(),
            Array.Empty<TimelineEncounterEvent>(),
            new[]
            {
                new TimelinePhaseTransition("p2-low", RetireTrigger(3f), 3),
                new TimelinePhaseTransition("p2-high", RetireTrigger(2f), 5),
            },
            Array.Empty<TimelinePhaseSyncPoint>());
        var p2Low = new TimelinePhase(
            "p2-low", null, null,
            new[] { new TimelinePhaseScript(0, 3_000, TimelineWindowFlags.ActionLocked) },
            Array.Empty<TimelineEncounterEvent>(),
            Array.Empty<TimelinePhaseTransition>(),
            Array.Empty<TimelinePhaseSyncPoint>());
        var p2High = new TimelinePhase(
            "p2-high", null, null,
            new[] { new TimelinePhaseScript(0, 3_000, TimelineWindowFlags.Invulnerable) },
            Array.Empty<TimelineEncounterEvent>(),
            Array.Empty<TimelinePhaseTransition>(),
            Array.Empty<TimelinePhaseSyncPoint>());
        var schedule = new TimelineSchedule(300_000, [], [], [], [], [],
            new TimelinePhaseGraph("p1", new[] { p1, p2Low, p2High }));

        var forecaster = new TimelineDowntimeForecaster();
        var harness = new HeadlessCombatHarness();
        var result = RunLinearHp(forecaster, harness, schedule, new TimelinePhaseState("p1", 60_000, 0), 7_000);

        Assert.True(result.IsValid);
        Assert.Equal("p2-high", result.TargetPhaseId);
        Assert.Equal(TimelineWindowFlags.Invulnerable, result.WindowFlags);
    }

    [Fact]
    public void TimelineInterpreterPublishesForecastEachFrame()
    {
        var schedule = BuildSchedule();
        var owner = PackageSessionKey.Create("ai.test");
        var interpreter = new TimelineInterpreter();
        Assert.Equal(
            TimelineRejectionReason.None,
            interpreter.Publish(new TimelinePublication(owner, schedule), owner));

        var harness = new HeadlessCombatHarness();
        var baseNow = harness.NowMs;
        for (long t = 0; t <= 7_000; t += 250)
        {
            var hp = 10f - t / 1_000f;
            harness.NowMs = baseNow + t;
            harness.Encounter = new EncounterSnapshot(
                true, t, null, 1, 1, DutyState.InProgress, 1, false, true, false, null);
            harness.Entities.Clear();
            harness.Entities.Add(Boss(hp));
            Assert.True(harness.Publish(frame => interpreter.Tick(in frame)));
        }

        Assert.True(interpreter.DowntimeForecast.IsValid);
        Assert.Equal(8_000, interpreter.DowntimeForecast.DowntimeAtMs);
        Assert.Equal(TimelineWindowFlags.Untargetable, interpreter.DowntimeForecast.WindowFlags);
    }

    [Fact]
    public void ServiceAndProviderForwardForecastAndClearOnUnset()
    {
        var service = new CombatTimelineService();
        var provider = new CombatTimelineProvider(service);
        var forecast = new TimelineDowntimeForecast
        {
            IsValid = true,
            DowntimeAtMs = 1_234,
            WindowFlags = TimelineWindowFlags.Untargetable,
            Source = TimelineDowntimeForecastSource.HpThreshold,
        };

        service.SetDowntimeForecast(forecast);
        Assert.Equal(forecast, provider.DowntimeForecast);

        service.Set(null);
        Assert.False(provider.DowntimeForecast.IsValid);
    }
}
