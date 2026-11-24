using System.Text.Json;

using AEAssist4.BardAI.Trainer.Search;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// L1 提案器（`search run --regret=`）：把逐点后悔值归到「哪个旋钮能改」。
// 动作到旋钮的映射不许张冠李戴；没有旋钮能改的必须说成「没有旋钮」；提案只排顺序、不改值。
public sealed class RegretProposalTests
{
    private const string SongReport = """
        {
          "Schema": "m4-deviation-v3",
          "Points": [
            {
              "Category": "song-cut",
              "Deviations": [
                { "Action": "mages-ballad", "ActionId": 3559, "Delta": 80, "DeltaPercent": 0.31 }
              ]
            }
          ]
        }
        """;

    private const string BurstHeadReport = """
        {
          "Schema": "m4-deviation-v3",
          "Points": [
            {
              "Category": "burst-gcd",
              "Deviations": [
                { "Action": "battle-voice", "ActionId": 118, "Delta": 60, "DeltaPercent": 0.24 }
              ]
            }
          ]
        }
        """;

    private const string ApexReport = """
        {
          "Schema": "m4-deviation-v3",
          "Points": [
            {
              "Category": "apex-blast",
              "Deviations": [
                { "Action": "apex-arrow", "ActionId": 16496, "Delta": 120, "DeltaPercent": 0.44 }
              ]
            }
          ]
        }
        """;

    private const string DotReport = """
        {
          "Schema": "m4-deviation-v3",
          "Points": [
            {
              "Category": "dot-refresh",
              "Deviations": [
                { "Action": "caustic-bite", "ActionId": 7406, "Delta": 40, "DeltaPercent": 0.16 }
              ]
            }
          ]
        }
        """;

    private const string NegativeReport = """
        {
          "Schema": "m4-deviation-v3",
          "Points": [
            {
              "Category": "burst-gcd",
              "Deviations": [
                { "Action": "raging-strikes", "ActionId": 101, "Delta": -40, "DeltaPercent": -0.16 }
              ]
            }
          ]
        }
        """;

    [Fact]
    public void ASongRegretPointsAtItsCutLeadKnob()
    {
        var proposal = RegretProposal.Parse(JsonDocument.Parse(SongReport).RootElement, "test");

        var hint = Assert.Single(proposal.Hints);
        Assert.Equal(SearchKnob.SongCutLeadFirst, hint.Knob);
        Assert.Equal(1, hint.PositivePoints);
        Assert.Equal(1, hint.Tests);
        Assert.Equal(["mages-ballad"], hint.Actions);
    }

    [Fact]
    public void ABurstHeadRegretPointsAtItsSlotKnobOnly()
    {
        var proposal = RegretProposal.Parse(JsonDocument.Parse(BurstHeadReport).RootElement, "test");

        // 窗头开关有两条可调轴（第几个 GCD、这个 GCD 的第几格），但绝不许外溢到别的动作。
        Assert.Equal(2, proposal.Hints.Count);
        Assert.Contains(proposal.Hints, hint => hint.Knob == SearchKnob.BurstHeadOffsetBattleVoice);
        Assert.Contains(proposal.Hints, hint => hint.Knob == SearchKnob.WeaveSlotBattleVoice);
        Assert.DoesNotContain(
            proposal.Priority,
            knob => knob is SearchKnob.BurstHeadOffsetRaging or SearchKnob.WeaveSlotRaging);
    }

    [Fact]
    public void AnApexRegretPointsAtBothThresholdKnobs()
    {
        var proposal = RegretProposal.Parse(JsonDocument.Parse(ApexReport).RootElement, "test");

        Assert.Equal(2, proposal.Hints.Count);
        Assert.Contains(proposal.Priority, knob => knob == SearchKnob.ApexRagingRemainingMs);
        Assert.Contains(proposal.Priority, knob => knob == SearchKnob.ApexRagingCooldownMs);
    }

    // DoT 续期的后悔值没有旋钮能改：必须显式说「没有旋钮」，不许硬塞进最近的旋钮。
    [Fact]
    public void AnActionWithoutAKnobIsReportedAsUnexplained()
    {
        var proposal = RegretProposal.Parse(JsonDocument.Parse(DotReport).RootElement, "test");

        Assert.Empty(proposal.Hints);
        Assert.Empty(proposal.Priority);
        var row = Assert.Single(proposal.Unexplained);
        Assert.Equal("dot-refresh/caustic-bite×1", row);
    }

    // 事后更亏的那一格不是证据：只有 `Delta > 0` 才算"这一格本该换"。
    [Fact]
    public void ANegativeDeltaIsNotEvidence()
    {
        var proposal = RegretProposal.Parse(JsonDocument.Parse(NegativeReport).RootElement, "test");

        Assert.Empty(proposal.Hints);
        Assert.Empty(proposal.Priority);
        Assert.Empty(proposal.Unexplained);
    }

    [Fact]
    public void APriorityReorderPutsProposedKnobsFirstAndKeepsTheRestInDeclarationOrder()
    {
        IReadOnlyList<SearchKnobRange> ranges =
        [
            new(SearchKnob.SongCutLeadFirst, [2000]),
            new(SearchKnob.BurstStepSkipGraceMs, [3000]),
            new(SearchKnob.ApexRagingRemainingMs, [16000]),
        ];

        var ordered = RegretProposal.Order(ranges, [SearchKnob.ApexRagingRemainingMs, SearchKnob.SongCutLeadFirst]);

        Assert.Equal(
            [SearchKnob.ApexRagingRemainingMs, SearchKnob.SongCutLeadFirst, SearchKnob.BurstStepSkipGraceMs],
            ordered.Select(range => range.Knob));
    }

    [Fact]
    public void AForeignSchemaIsRejectedInsteadOfParsed()
    {
        var error = Assert.Throws<InvalidDataException>(
            () => RegretProposal.Parse(JsonDocument.Parse("""{ "Schema": "scenario-v1", "Points": [] }""").RootElement, "test"));

        Assert.Contains("m4-deviation", error.Message, StringComparison.Ordinal);
    }
}
