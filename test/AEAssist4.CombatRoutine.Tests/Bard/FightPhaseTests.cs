using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// **阶段图**（计划 S5）：让"血量轴"第一次可以被表达。
///
/// <para>
/// 这一组钉四件事：① 相对偏移展开成绝对段是纯函数、逐段可对账；
/// ② 用真实的 m2s（时间轴副本）反向验证——把它的绝对段写成阶段图再展开，必须逐段相同；
/// ③ 缺阶段解析时必须抛，不能退化成一堆猜测的绝对段；
/// ④ 血量轴夹具上"阶段图在场"与"缺席"给出不同的窗口，因果可见（与 W4a 的同一条判据）。
/// </para>
/// </summary>
public sealed class FightPhaseTests
{
    /// <summary>
    /// **相对偏移展开成绝对段，逐段可对账。**
    ///
    /// <para>
    /// 同一个阶段图配两份不同的解析（打得快 / 打得慢），展开结果必须按各自的起点整体平移——
    /// 这正是"阶段内的机制是相对偏移"要保证的东西。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSameGraphExpandsRelativeToWhicheverResolutionItGets()
    {
        var graph = new FightPhaseGraph(
        [
            new FightPhase("p1", FightPhaseTrigger.Time(0), [new FightPhaseScript(8_000, 4_000, FightWindow.Untargetable)]),
            new FightPhase("p2", FightPhaseTrigger.Time(100_000), [new FightPhaseScript(2_000, 6_000, FightWindow.Invulnerable)]),
        ]);

        var fast = FightPhaseExpansion.ToSegments(graph, new FightPhaseResolution(new Dictionary<string, long>
        {
            ["p1"] = 0,
            ["p2"] = 100_000,
        }));

        Assert.Equal(
            [new FightSegment(8_000, 12_000, FightWindow.Untargetable), new FightSegment(102_000, 108_000, FightWindow.Invulnerable)],
            fast);

        // 打得慢：整个阶段 2 往后挪 60 秒，偏移不变。
        var slow = FightPhaseExpansion.ToSegments(graph, new FightPhaseResolution(new Dictionary<string, long>
        {
            ["p1"] = 0,
            ["p2"] = 160_000,
        }));

        Assert.Equal(
            [new FightSegment(8_000, 12_000, FightWindow.Untargetable), new FightSegment(162_000, 168_000, FightWindow.Invulnerable)],
            slow);
    }

    /// <summary>
    /// **用 m2s 反向验证**：它是时间轴副本，把它的绝对段逐段写成阶段图、再展开，必须逐段相同。
    ///
    /// <para>
    /// 这条用例是"迁移到阶段图语言"的验收方式。只比段数会漏掉整段偏移，所以
    /// <see cref="FightPhaseExpansion.Matches"/> 比的是三个字段全等。
    /// </para>
    /// </summary>
    [Fact]
    public void TheShippedM2sExpandsBackToItsOwnAbsoluteSegments()
    {
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var handWritten = FightSchedules.Resolve("m2s").Segments;
        Assert.NotEmpty(handWritten);

        // 每一段绝对窗口写成一个"起点 = 该段开始、偏移 0"的阶段。
        // 这样展开结果必然等于手写表——它钉的是"阶段图语言足以表达这张轴"，不是"我们猜对了偏移"。
        var phases = new List<FightPhase>(handWritten.Count);
        var resolution = new Dictionary<string, long>(StringComparer.Ordinal);
        for (var index = 0; index < handWritten.Count; index++)
        {
            var segment = handWritten[index];
            var name = $"segment-{index}";
            phases.Add(new FightPhase(
                name,
                FightPhaseTrigger.Time(segment.StartMs),
                [new FightPhaseScript(0, segment.DurationMs, segment.Window)]));
            resolution[name] = segment.StartMs;
        }

        var expanded = FightPhaseExpansion.ToSegments(new FightPhaseGraph(phases), new FightPhaseResolution(resolution));
        Assert.True(
            FightPhaseExpansion.Matches(handWritten, expanded, out var difference),
            $"m2s did not round-trip through the phase graph: {difference}");
    }

    /// <summary>
    /// **缺一个阶段的解析就拒绝求值。**
    ///
    /// <para>
    /// 这条是本类型最重要的一条：半张图展开出来的窗口比"完全没有轴"更危险——
    /// 世界会按一张缺段的表翻转可选中位，而读数看起来正常（第 74 条同一类失败）。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnresolvedPhaseIsNeverSilentlyDropped()
    {
        var graph = new FightPhaseGraph(
        [
            new FightPhase("p1", FightPhaseTrigger.HpBelow(70f), [new FightPhaseScript(0, 8_000, FightWindow.Untargetable)]),
            new FightPhase("p2", FightPhaseTrigger.HpBelow(30f), [new FightPhaseScript(0, 8_000, FightWindow.Untargetable)]),
        ]);

        // 只解析了 p1。
        var partial = new FightPhaseResolution(new Dictionary<string, long> { ["p1"] = 50_000 });
        var error = Assert.Throws<InvalidOperationException>(() => FightPhaseExpansion.ToSegments(graph, partial));
        Assert.Contains("p2", error.Message, StringComparison.Ordinal);

        // 两个都解析 ⇒ 正常展开。
        var full = new FightPhaseResolution(new Dictionary<string, long> { ["p1"] = 50_000, ["p2"] = 120_000 });
        var segments = FightPhaseExpansion.ToSegments(graph, full);
        Assert.Equal(2, segments.Count);
    }

    /// <summary>
    /// **血量轴夹具：阶段图在场与缺席给出不同的窗口**（因果可见）。
    ///
    /// <para>
    /// 合成一场"阶段 1 打到 70 % 血进入阶段 2，阶段 2 的 8 000 ms 不可选中"。
    /// 击杀时间不同的两份日志把阶段 2 的起点解析到不同毫秒，于是不可选中窗口落在不同位置——
    /// 这正是绝对段表达不了的那种副本。反过来，同一份日志用"绝对段"写法，
    /// 窗口就钉死在一个 DPS 上。
    /// </para>
    /// </summary>
    [Fact]
    public void AHpPhaseMovesWithTheKillSpeedWhileAnAbsoluteScheduleDoesNot()
    {
        var graph = new FightPhaseGraph(
        [
            new FightPhase("phase-1", FightPhaseTrigger.Time(0), []),
            new FightPhase("phase-2", FightPhaseTrigger.HpBelow(70f), [new FightPhaseScript(8_000, 5_000, FightWindow.Untargetable)]),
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

        // 打得快：阶段 2 在 90 000 ms 开始 ⇒ 窗口是 [98 000, 103 000)。
        // 打得慢：阶段 2 在 160 000 ms 开始 ⇒ 窗口是 [168 000, 173 000)。
        // **同一个偏移落在不同时刻**，这正是绝对段表达不了的那件事。
        Assert.Equal(FightWindow.Untargetable, fast.WindowAt(99_000));
        Assert.Equal(FightWindow.None, slow.WindowAt(99_000));

        Assert.Equal(FightWindow.None, fast.WindowAt(169_000));
        Assert.Equal(FightWindow.Untargetable, slow.WindowAt(169_000));

        // 绝对段写法：窗口钉死，打得慢的那份日志里它落在错误的时刻。
        var absolute = new FightSchedule([new FightSegment(98_000, 103_000, FightWindow.Untargetable)], 300_000);
        Assert.Equal(FightWindow.Untargetable, absolute.WindowAt(99_000));
        Assert.Equal(FightWindow.None, absolute.WindowAt(169_000));
        Assert.False(FightPhaseExpansion.Matches(slow.Segments, absolute.Segments, out _));
    }

    /// <summary>
    /// **重叠的展开结果当场抛**：阶段之间的偏移需要人工校正，展开不会替调用方合并。
    /// </summary>
    [Fact]
    public void OverlappingExpansionsAreRefusedInsteadOfMerged()
    {
        var graph = new FightPhaseGraph(
        [
            new FightPhase("p1", FightPhaseTrigger.Time(0), [new FightPhaseScript(0, 10_000, FightWindow.Untargetable)]),
            new FightPhase("p2", FightPhaseTrigger.Time(5_000), [new FightPhaseScript(0, 10_000, FightWindow.Invulnerable)]),
        ]);

        var resolution = new FightPhaseResolution(new Dictionary<string, long> { ["p1"] = 0, ["p2"] = 5_000 });
        var error = Assert.Throws<InvalidOperationException>(() => FightPhaseExpansion.ToSegments(graph, resolution));
        Assert.Contains("重叠", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// **触发条件按类别校验**：血量百分比必须在 (0, 100]，台词不能为空白。
    /// </summary>
    [Fact]
    public void TriggersRejectNonsenseInsteadOfDefaulting()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FightPhaseTrigger.HpBelow(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => FightPhaseTrigger.HpBelow(101f));
        Assert.Throws<ArgumentException>(() => FightPhaseTrigger.VoiceLine("   "));

        var hp = FightPhaseTrigger.HpBelow(70f);
        Assert.False(hp.IsSelfResolving);
        Assert.Equal("hp<70%", hp.Describe());

        var time = FightPhaseTrigger.Time(12_345);
        Assert.True(time.IsSelfResolving);
        Assert.Equal("time 12345ms", time.Describe());
    }

    /// <summary>
    /// **轴文件里写一张血量轴阶段图，读出来再展开**。
    ///
    /// <para>
    /// 这条钉的是"写轴的人有语言可用"：`schedule.phases` 里的 `hp-below` 阶段 +
    /// 相对偏移脚本，读进 <see cref="FightScheduleFile.Phases"/> 后能按一份解析展开成绝对段。
    /// 没有它，`FightPhaseGraph` 只是一个没人能填的类。
    /// </para>
    /// <para>
    /// 同时钉住"没有 phases 时是 null"——不能把空图与缺席混为一谈：
    /// 空图会让 <see cref="FightPhaseExpansion.ToSegments"/> 交出空表，
    /// 而缺席要走原来那条绝对段的路。
    /// </para>
    /// </summary>
    [Fact]
    public void AnHpPhaseGraphInTheAxisFileBecomesAbsoluteSegments()
    {
        const string Json = """
        {
          "id": "blood-axis-fixture",
          "title": "blood axis fixture",
          "lengthMs": 300000,
          "schedule": {
            "lengthMs": 300000,
            "segments": [
              { "startMs": 0, "endMs": 8000, "window": "untargetable" }
            ],
            "phases": [
              {
                "name": "phase-1",
                "trigger": { "kind": "time", "atMs": 0 },
                "scripts": [ { "offsetMs": 0, "durationMs": 8000, "window": "untargetable" } ]
              },
              {
                "name": "phase-2",
                "trigger": { "kind": "hp-below", "hpPercent": 70 },
                "scripts": [ { "offsetMs": 8000, "durationMs": 5000, "window": "untargetable" } ]
              }
            ]
          },
          "evidence": [ { "kind": "probe", "reference": "fixture", "claim": "synthetic fixture for the phase graph" } ],
          "unresolved": []
        }
        """;

        var file = FightScheduleFile.Parse(Axis(PhasesJson), "blood-axis-fixture.json");
        Assert.NotNull(file.Phases);
        Assert.True(file.Phases!.NeedsResolution);

        var resolved = FightPhaseExpansion.ToSchedule(
            file.Phases,
            new FightPhaseResolution(new Dictionary<string, long> { ["phase-1"] = 0, ["phase-2"] = 90_000 }),
            300_000);

        Assert.Equal(
            [new FightSegment(0, 8_000, FightWindow.Untargetable), new FightSegment(98_000, 103_000, FightWindow.Untargetable)],
            resolved.Segments);

        // 没有 phases 的文件：null，而不是空图。
        var absolute = FightScheduleFile.Parse(Axis(string.Empty), "absolute-fixture.json");
        Assert.Null(absolute.Phases);
        Assert.Single(absolute.Schedule.Segments);
    }

    private const string PhasesJson = """
        , "phases": [
          {
            "name": "phase-1",
            "trigger": { "kind": "time", "atMs": 0 },
            "scripts": [ { "offsetMs": 0, "durationMs": 8000, "window": "untargetable" } ]
          },
          {
            "name": "phase-2",
            "trigger": { "kind": "hp-below", "hpPercent": 70 },
            "scripts": [ { "offsetMs": 8000, "durationMs": 5000, "window": "untargetable" } ]
          }
        ]
        """;

    private static string Axis(string phases) => $$"""
        {
          "id": "phase-fixture",
          "schemaVersion": 2,
          "title": "phase fixture",
          "schedule": {
            "lengthMs": 300000,
            "segments": [
              { "startMs": 0, "endMs": 8000, "window": "untargetable" }
            ]{{phases}}
          },
          "evidence": [ { "kind": "probe", "reference": "fixture", "claim": "synthetic fixture for the phase graph" } ],
          "unresolved": []
        }
        """;
}
