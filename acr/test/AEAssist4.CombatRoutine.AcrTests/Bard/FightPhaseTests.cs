using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 阶段图：使用共享契约 <see cref="TimelinePhaseGraph"/> 让"血量轴"与动态阶段流转可以被表达。
/// 相对偏移展开成绝对段是纯函数；用真实 m2s 时间轴反向验证；缺阶段解析必须抛；
/// 并验证 <see cref="SimulatedCombatWorld"/> 对动态阶段推进与离线展开的支持。
/// </summary>
public sealed class FightPhaseTests
{
    [Fact]
    public void TheSameGraphExpandsRelativeToWhicheverResolutionItGets()
    {
        var graph = new TimelinePhaseGraph("p1",
        [
            new TimelinePhase("p1", "Phase 1", TimelinePhaseTrigger.Time(0),
                [new TimelinePhaseScript(8_000, 4_000, TimelineWindowFlags.Untargetable)], [], [], []),
            new TimelinePhase("p2", "Phase 2", TimelinePhaseTrigger.Time(100_000),
                [new TimelinePhaseScript(2_000, 6_000, TimelineWindowFlags.Invulnerable)], [], [], []),
        ]);

        var fast = FightPhaseExpansion.ToSegments(graph, new FightPhaseResolution(new Dictionary<string, long>
        {
            ["p1"] = 0,
            ["p2"] = 100_000,
        }));

        Assert.Equal(
            [new FightSegment(8_000, 12_000, FightWindow.Untargetable), new FightSegment(102_000, 108_000, FightWindow.Invulnerable)],
            fast);

        var slow = FightPhaseExpansion.ToSegments(graph, new FightPhaseResolution(new Dictionary<string, long>
        {
            ["p1"] = 0,
            ["p2"] = 160_000,
        }));

        Assert.Equal(
            [new FightSegment(8_000, 12_000, FightWindow.Untargetable), new FightSegment(162_000, 168_000, FightWindow.Invulnerable)],
            slow);
    }

    [Fact]
    public void TheShippedM2sExpandsBackToItsOwnAbsoluteSegments()
    {
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var handWritten = FightSchedules.Resolve("m2s").Segments;
        Assert.NotEmpty(handWritten);

        var phases = new List<TimelinePhase>(handWritten.Count);
        var resolution = new Dictionary<string, long>(StringComparer.Ordinal);
        for (var index = 0; index < handWritten.Count; index++)
        {
            var segment = handWritten[index];
            var id = $"segment-{index}";
            phases.Add(new TimelinePhase(
                id,
                id,
                TimelinePhaseTrigger.Time(segment.StartMs),
                [new TimelinePhaseScript(0, segment.DurationMs, (TimelineWindowFlags)(byte)segment.Window)],
                [],
                [],
                []));
            resolution[id] = segment.StartMs;
        }

        var expanded = FightPhaseExpansion.ToSegments(new TimelinePhaseGraph("segment-0", phases), new FightPhaseResolution(resolution));
        Assert.True(
            FightPhaseExpansion.Matches(handWritten, expanded, out var difference),
            $"m2s did not round-trip through the phase graph: {difference}");
    }

    [Fact]
    public void AnUnresolvedPhaseIsNeverSilentlyDropped()
    {
        var graph = new TimelinePhaseGraph("p1",
        [
            new TimelinePhase("p1", "P1", TimelinePhaseTrigger.HpBelow(70f),
                [new TimelinePhaseScript(0, 8_000, TimelineWindowFlags.Untargetable)], [], [], []),
            new TimelinePhase("p2", "P2", TimelinePhaseTrigger.HpBelow(30f),
                [new TimelinePhaseScript(0, 8_000, TimelineWindowFlags.Untargetable)], [], [], []),
        ]);

        var partial = new FightPhaseResolution(new Dictionary<string, long> { ["p1"] = 50_000 });
        var error = Assert.Throws<InvalidOperationException>(() => FightPhaseExpansion.ToSegments(graph, partial));
        Assert.Contains("p2", error.Message, StringComparison.Ordinal);

        var full = new FightPhaseResolution(new Dictionary<string, long> { ["p1"] = 50_000, ["p2"] = 120_000 });
        var segments = FightPhaseExpansion.ToSegments(graph, full);
        Assert.Equal(2, segments.Count);
    }

    [Fact]
    public void AHpPhaseMovesWithTheKillSpeedWhileAnAbsoluteScheduleDoesNot()
    {
        var graph = new TimelinePhaseGraph("phase-1",
        [
            new TimelinePhase("phase-1", "Phase 1", TimelinePhaseTrigger.Time(0), [], [], [], []),
            new TimelinePhase("phase-2", "Phase 2", TimelinePhaseTrigger.HpBelow(70f),
                [new TimelinePhaseScript(8_000, 5_000, TimelineWindowFlags.Untargetable)], [], [], []),
        ]);

        Assert.True(graph.NeedsResolution, "an hp trigger cannot resolve itself from the script axis alone");

        var fast = FightPhaseExpansion.ToSchedule(
            graph,
            new FightPhaseResolution(new Dictionary<string, long> { ["phase-1"] = 0, ["phase-2"] = 90_000 }),
            300_000);
        var slow = FightPhaseExpansion.ToSchedule(
            graph,
            new FightPhaseResolution(new Dictionary<string, long> { ["phase-1"] = 0, ["phase-2"] = 160_000 }),
            300_000);

        Assert.Equal(FightWindow.Untargetable, fast.WindowAt(99_000));
        Assert.Equal(FightWindow.None, slow.WindowAt(99_000));

        Assert.Equal(FightWindow.None, fast.WindowAt(169_000));
        Assert.Equal(FightWindow.Untargetable, slow.WindowAt(169_000));

        var absolute = new FightSchedule([new FightSegment(98_000, 103_000, FightWindow.Untargetable)], 300_000);
        Assert.Equal(FightWindow.Untargetable, absolute.WindowAt(99_000));
        Assert.Equal(FightWindow.None, absolute.WindowAt(169_000));
        Assert.False(FightPhaseExpansion.Matches(slow.Segments, absolute.Segments, out _));
    }

    [Fact]
    public void OverlappingExpansionsAreRefusedInsteadOfMerged()
    {
        var graph = new TimelinePhaseGraph("p1",
        [
            new TimelinePhase("p1", "P1", TimelinePhaseTrigger.Time(0),
                [new TimelinePhaseScript(0, 10_000, TimelineWindowFlags.Untargetable)], [], [], []),
            new TimelinePhase("p2", "P2", TimelinePhaseTrigger.Time(5_000),
                [new TimelinePhaseScript(0, 10_000, TimelineWindowFlags.Invulnerable)], [], [], []),
        ]);

        var resolution = new FightPhaseResolution(new Dictionary<string, long> { ["p1"] = 0, ["p2"] = 5_000 });
        var error = Assert.Throws<InvalidOperationException>(() => FightPhaseExpansion.ToSegments(graph, resolution));
        Assert.Contains("重叠", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TriggersRejectNonsenseInsteadOfDefaulting()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TimelinePhaseTrigger.HpBelow(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimelinePhaseTrigger.HpBelow(101f));
        Assert.Throws<ArgumentException>(() => TimelinePhaseTrigger.VoiceLine("   "));

        var hp = TimelinePhaseTrigger.HpBelow(70f);
        Assert.False(hp.IsSelfResolving);
        Assert.Equal("hp<70%", hp.Describe());

        var time = TimelinePhaseTrigger.Time(12_345);
        Assert.True(time.IsSelfResolving);
        Assert.Equal("time 12345ms", time.Describe());
    }

    [Fact]
    public void AnHpPhaseGraphInTheAxisFileBecomesAbsoluteSegments()
    {
        var file = FightScheduleFile.Parse(Axis(PhaseGraphJson), "blood-axis-fixture.json");
        Assert.NotNull(file.Phases);
        Assert.True(file.Phases!.NeedsResolution);

        var resolved = FightPhaseExpansion.ToSchedule(
            file.Phases,
            new FightPhaseResolution(new Dictionary<string, long> { ["phase-1"] = 0, ["phase-2"] = 90_000 }),
            300_000);

        Assert.Equal(
            [new FightSegment(0, 8_000, FightWindow.Untargetable), new FightSegment(98_000, 103_000, FightWindow.Untargetable)],
            resolved.Segments);

        var absolute = FightScheduleFile.Parse(Axis(string.Empty), "absolute-fixture.json");
        Assert.Null(absolute.Phases);
        Assert.Single(absolute.Schedule.Segments);
    }

    [Fact]
    public void SimulatedCombatWorldSupportsDynamicPhaseProgression()
    {
        var graph = new TimelinePhaseGraph("phase-1",
        [
            new TimelinePhase(
                "phase-1",
                "Phase 1",
                TimelinePhaseTrigger.Time(0),
                [],
                [],
                [new TimelinePhaseTransition("phase-2", TimelinePhaseTrigger.HpBelow(80f))],
                []),
            new TimelinePhase(
                "phase-2",
                "Phase 2",
                TimelinePhaseTrigger.HpBelow(80f),
                [new TimelinePhaseScript(1_000, 2_000, TimelineWindowFlags.Untargetable)],
                [],
                [],
                []),
        ]);

        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(100);
        world.SetEntities([
            new SimEntity(
                new EntitySnapshot(7, 1, CombatEntityCategory.Hostile, System.Numerics.Vector3.Zero, 1, 0,
                    null, null, null, null, true, true, false, true, 1_000, 1_000, null, null, null)
                { IsBoss = true },
                "Boss"),
        ]);
        world.SetSchedule(new FightSchedule(new TimelineSchedule(60_000, [], [], [], [], [], graph)));

        Assert.Equal("phase-1", world.CurrentPhaseId);
        world.Advance(1_000);
        Assert.Equal("phase-1", world.CurrentPhaseId);

        // 压低目标血量到 70% 以下，世界推进后切换到 phase-2 并按相对偏移开启不可选中窗口。
        world.SetEntities([
            new SimEntity(
                new EntitySnapshot(7, 1, CombatEntityCategory.Hostile, System.Numerics.Vector3.Zero, 1, 0,
                    null, null, null, null, true, true, false, true, 700, 1_000, null, null, null)
                { IsBoss = true },
                "Boss"),
        ]);
        world.Advance(100);
        Assert.Equal("phase-2", world.CurrentPhaseId);
        Assert.Equal(1, world.PhaseTransitionCount);
        Assert.Equal(FightWindow.None, world.CurrentWindow);

        world.Advance(1_000);
        Assert.Equal(FightWindow.Untargetable, world.CurrentWindow);
    }

    private const string PhaseGraphJson = """
        , "phaseGraph": {
          "initialPhaseId": "phase-1",
          "phases": [
            {
              "id": "phase-1",
              "entryTrigger": { "kind": "time", "atMs": 0 },
              "windows": [ { "offsetMs": 0, "durationMs": 8000, "window": "untargetable" } ]
            },
            {
              "id": "phase-2",
              "entryTrigger": { "kind": "hp-below", "hpPercent": 70 },
              "windows": [ { "offsetMs": 8000, "durationMs": 5000, "window": "untargetable" } ]
            }
          ]
        }
        """;

    private static string Axis(string phaseGraph) => $$"""
        {
          "id": "phase-fixture",
          "schemaVersion": 4,
          "title": "phase fixture",
          "schedule": {
            "lengthMs": 300000,
            "segments": [
              { "startMs": 0, "endMs": 8000, "window": "untargetable" }
            ]{{phaseGraph}}
          },
          "evidence": [ { "kind": "probe", "reference": "fixture", "claim": "synthetic fixture for the phase graph" } ],
          "unresolved": []
        }
        """;
}
