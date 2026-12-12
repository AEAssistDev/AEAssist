using System.Linq;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Encounter;
using Xunit;

namespace AEAssist4.CombatRoutine.AcrTests.Timeline;

/// <summary>
/// 阶段规格合成的回归测试：作者（人或 AI）只写阶段边界与跳转条件，脚本按每场日志各自的阶段锚点
/// 搬运事件并把偏移重新锚定到新阶段。
/// </summary>
public sealed class EncounterComposeTests
{
    [Fact]
    public void ComposeFromSpecSplitsEventsAtAuthoredBoundaryAndReanchorsOffsets()
    {
        var analysis = BuildTwoPhaseAnalysis();
        var spec = new EncounterPhaseSpecDocument(
            1,
            "two-phase-fight",
            [
                new EncounterPhaseSpecPhase(
                    "p1",
                    "P1 前半",
                    "开场到第一次 Boss 更替。",
                    Start: null,
                    Transitions:
                    [
                        new EncounterPhaseTransitionSpec(
                            "p2",
                            new EncounterTriggerSpec("ability-cast", ActionId: 2000, BnpcNameId: 12345)),
                    ]),
                new EncounterPhaseSpecPhase(
                    "p2",
                    "P2 后半",
                    "第二次 Boss 登场后的固定轴。",
                    Start: new EncounterPhaseAnchor(ActionId: 2000, Occurrence: 1)),
            ],
            Title: "Two Phase Fight",
            Author: "test");

        var result = MultiLogPhaseAnalyzer.ComposeFromSpec(analysis, spec);

        var phaseGraph = result.Schedule.PhaseGraph;
        Assert.NotNull(phaseGraph);
        var phases = phaseGraph.Phases;
        Assert.Equal("p1", phaseGraph.InitialPhaseId);
        Assert.Equal(2, phases.Count);

        var p1 = phases[0];
        var p2 = phases[1];

        // 阶段一保留开场机制，绝不含阶段二的内容。
        var p1Opening = Assert.Single(p1.Events, e => e.ActionId == 1000)!;
        Assert.InRange(p1Opening.OffsetMs, 4_000L, 6_000L);
        Assert.DoesNotContain(p1.Events, e => e.ActionId == 3000);
        Assert.DoesNotContain(p1.Events, e => e.ActionId == 4000);

        // 阶段二的事件相对新阶段锚点重新计时（两场日志锚点分别为 60s/62s）。
        var p2Mid = Assert.Single(p2.Events, e => e.ActionId == 3000)!;
        Assert.InRange(p2Mid.OffsetMs, 29_000L, 32_000L);
        var p2Late = Assert.Single(p2.Events, e => e.ActionId == 4000)!;
        Assert.InRange(p2Late.OffsetMs, 89_000L, 92_000L);

        // 转移条件原样来自作者规格。
        var transition = Assert.Single(p1.Transitions)!;
        Assert.Equal("p2", transition.TargetPhaseId);
        Assert.Equal(TimelinePhaseTriggerKind.AbilityCast, transition.Trigger.Kind);
        Assert.Equal(2000u, transition.Trigger.ActionId);
        Assert.Equal(12345u, transition.Trigger.BnpcNameId);
    }

    [Fact]
    public void ComposeFromSpecRejectsPhaseSpecForAnotherEncounter()
    {
        var analysis = BuildTwoPhaseAnalysis();
        var spec = new EncounterPhaseSpecDocument(
            1,
            "other-fight",
            [new EncounterPhaseSpecPhase("p1")]);

        var error = Assert.Throws<InvalidOperationException>(
            () => MultiLogPhaseAnalyzer.ComposeFromSpec(analysis, spec));
        Assert.Contains("does not match analysis", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadNameOverridesKeepsNumericActionKeysAndDropsAnnotations()
    {
        // 名字覆盖表是作者补名用的：只认“技能 ID → 非空名字”，_source 之类的说明键与空名字都要被丢掉。
        var path = Path.Combine(Path.GetTempPath(), $"acr-names-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """
                {
                  "_source": "人工白轴三运分支",
                  "11475": "家长会·风",
                  "11476": "   ",
                  "not-an-action-id": "忽略"
                }
                """);

            var overrides = EncounterAuthoringJson.LoadNameOverrides(path);

            var entry = Assert.Single(overrides);
            Assert.Equal(11475u, entry.Key);
            Assert.Equal("家长会·风", entry.Value);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static EncounterAnalysisDocument BuildTwoPhaseAnalysis()
    {
        // 两场日志：Boss 更替时刻相差 2s，阶段二内容因此在阶段一里会落在不同位置。
        return new EncounterAnalysisDocument(
            EncounterAnalysisDocument.SchemaId,
            "two-phase-fight",
            "Two Phase Fight",
            777,
            null,
            1074,
            50,
            null,
            300_000,
            3_000,
            30_000,
            [],
            [],
            [
                new EncounterAnalysisFight("CODE-A", 1, 300_000, "Fast", []),
                new EncounterAnalysisFight("CODE-B", 2, 300_000, "Slow", []),
            ],
            [],
            [],
            [
                new EncounterAnalysisEvent(1000, 1, "开场机制", "Mechanic", "Physical", "Low", 0, 0, null, [5_000L, 5_200L]),
                new EncounterAnalysisEvent(2000, 1, "Boss 更替", "Mechanic", "Physical", "Low", 0, 0, null, [60_000L, 62_000L]),
                new EncounterAnalysisEvent(3000, 1, "中段机制", "Mechanic", "Magical", "Low", 0, 0, null, [90_000L, 93_000L]),
                new EncounterAnalysisEvent(4000, 1, "尾段机制", "Raidwide", "Magical", "Lethal", 0, 0, null, [150_000L, 155_000L]),
            ],
            []);
    }
}
