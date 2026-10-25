using AEAssist.ACR.Shared;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.BardAI.Fidelity;

/// <summary>B5：生成事实表与手写世界表逐字段对账；生成物有字段但没被读时会在这里红。</summary>
public sealed class FactsReconciliationTests
{
    [Fact]
    public void GeneratedActionsMatchEveryFieldOfTheHandwrittenTable()
    {
        var expected = SimulatedActionSpecs.BardDefaults;
        var actual = GeneratedFacts.Actions;
        Assert.Equal(expected.Count, actual.Length);

        for (var index = 0; index < expected.Count; index++)
        {
            var left = expected[index];
            var right = actual[index];
            var where = $"action[{index}] id={left.ActionId}";
            Assert.Equal(left.ActionId, right.Id);
            Assert.Equal(left.CanonicalId, right.CanonicalId);
            Assert.Equal(Kind(left.Kind), right.Kind);
            Assert.Equal(left.Potency, right.Potency);
            Assert.Equal(left.RecastMs, right.RecastMs);
            Assert.Equal(left.Charges, right.Charges);
            Assert.Equal(left.RangeYalms, right.RangeYalms);
            Assert.Equal(left.ResourceCost, right.ResourceCost);
            Assert.Equal(left.ReplacementInto, right.ReplacementInto);
            Assert.Equal(left.ReplacementMinLevel, right.ReplacementMinLevel);
            Assert.Equal(left.CastMs, right.CastMs);
            Assert.Equal(left.AnimationLockMs, right.AnimationLockMs);
            Assert.Equal(left.RecastGroup ?? -1, right.RecastGroup);
            Assert.Equal(left.Level, right.Level);
            Assert.True(SimulatedActionSpecs.TryGetBardActionKey(right.Id, out var expectedKey), $"{where}: key {right.Key}");
            Assert.Equal(expectedKey, right.Key);
            Assert.True(SimulatedActionSpecs.TryGetBardActionId(right.Key, out var keyedId), $"{where}: key {right.Key}");
            Assert.Equal(right.Id, keyedId);

            Assert.Equal(left.Preconditions?.Count ?? 0, right.Preconditions.Length);
            for (var condition = 0; condition < right.Preconditions.Length; condition++)
                AssertCondition(left.Preconditions![condition], right.Preconditions[condition], $"{where} precondition[{condition}]");

            Assert.Equal(left.AppliedStatuses?.Count ?? 0, right.AppliedStatuses.Length);
            for (var status = 0; status < right.AppliedStatuses.Length; status++)
                AssertAppliedStatus(left.AppliedStatuses![status], right.AppliedStatuses[status], $"{where} status[{status}]");

            Assert.Equal(left.GaugeEffects?.Count ?? 0, right.GaugeEffects.Length);
            for (var effect = 0; effect < right.GaugeEffects.Length; effect++)
                AssertGaugeEffect(left.GaugeEffects![effect], right.GaugeEffects[effect], $"{where} effect[{effect}]");

            Assert.Equal(left.ConsumedStatuses ?? [], right.ConsumedStatuses);
        }
    }

    [Fact]
    public void GeneratedStatusesMatchTheAppliedStatusFacts()
    {
        var expected = SimulatedActionSpecs.BardDefaults
            .SelectMany(spec => spec.AppliedStatuses ?? [])
            .GroupBy(status => status.StatusId)
            .Select(group => group.First())
            .OrderBy(status => status.StatusId)
            .ToArray();
        Assert.Equal(expected.Length, GeneratedFacts.Statuses.Length);
        for (var index = 0; index < expected.Length; index++)
        {
            Assert.Equal(expected[index].StatusId, GeneratedFacts.Statuses[index].Id);
            Assert.Equal(expected[index].DurationMs, GeneratedFacts.Statuses[index].DurationMs);
            Assert.Equal(expected[index].Potency, GeneratedFacts.Statuses[index].PotencyPerTick);
            Assert.Equal(expected[index].TickIntervalMs, GeneratedFacts.Statuses[index].TickIntervalMs);
        }
    }

    [Fact]
    public void JobFactsConstantsComeFromTheGeneratedFacts()
    {
        Assert.Equal(GeneratedFacts.GcdSlotMs, BardJobFacts.GcdSlotMs);
        Assert.Equal(GeneratedFacts.SongDurationMs, BardJobFacts.SongDurationMs);
        Assert.Equal(GeneratedFacts.SongCycleMs, BardJobFacts.SongCycleMs);
        Assert.Equal(GeneratedFacts.DotTickMs, BardJobFacts.DotTickMs);
        Assert.Equal(GeneratedFacts.DotDurationMs, BardJobFacts.DotDurationMs);
        Assert.Equal(GeneratedFacts.DotFullTicks, BardJobFacts.DotFullTicks);
        Assert.Equal(GeneratedFacts.CausticTickPotency, BardJobFacts.CausticTickPotency);
        Assert.Equal(GeneratedFacts.StormTickPotency, BardJobFacts.StormTickPotency);
        Assert.Equal(GeneratedFacts.IronJawsBasePotency, BardJobFacts.IronJawsBasePotency);
        Assert.Equal(GeneratedFacts.CausticBiteBasePotency, BardJobFacts.CausticBiteBasePotency);
        Assert.Equal(GeneratedFacts.StormbiteBasePotency, BardJobFacts.StormbiteBasePotency);
        Assert.Equal(GeneratedFacts.FactsHash, MechanicsProfileManifest.CurrentFactsHash);
        Assert.Equal(BardJobFacts.SongDurationMs, GeneratedFacts.Gauge.SongDurationMs);
        Assert.Equal(BardJobFacts.DotDurationMs, GeneratedFacts.Gauge.DotDurationMs);
    }

    private static void AssertCondition(SimulatedSkillCondition left, GeneratedFactCondition right, string where)
    {
        Assert.Equal(Condition(left.Kind), right.Kind);
        Assert.Equal(left.StatusId, right.StatusId);
        Assert.Equal(Field(left.Field.Id), right.Field);
        Assert.Equal(left.Value, right.Value);
        Assert.NotEmpty(where);
    }

    private static void AssertAppliedStatus(SimulatedAppliedStatus left, GeneratedFactAppliedStatus right, string where)
    {
        Assert.Equal(left.StatusId, right.StatusId);
        Assert.Equal(left.DurationMs, right.DurationMs);
        Assert.Equal(left.Stacks, right.Stacks);
        Assert.Equal(left.CanDispel, right.CanDispel);
        Assert.Equal(left.Potency, right.PotencyPerTick);
        Assert.Equal(left.TickIntervalMs, right.TickIntervalMs);
        Assert.Equal(left.EveryNthUse, right.EveryNthUse);
        Assert.Equal(Side(left.Side), right.Side);
        Assert.Equal(Field(left.StacksFromGauge.Id), right.StacksFromGauge);
        Assert.Equal(left.RefreshOnly, right.RefreshOnly);
        Assert.Equal(Proc(left.Proc), right.Proc);
        if (left.Condition is { } condition)
        {
            Assert.NotNull(right.Condition);
            AssertCondition(condition, right.Condition, where);
        }
        else
        {
            Assert.Null(right.Condition);
        }
    }

    private static void AssertGaugeEffect(SimulatedGaugeEffect left, GeneratedFactGaugeEffect right, string where)
    {
        Assert.Equal(Effect(left.Kind), right.Kind);
        Assert.Equal(Field(left.Field.Id), right.Field);
        Assert.Equal(left.Value, right.Value);
        Assert.Equal(left.Delta, right.Delta);
        Assert.Equal(left.DurationMs, right.DurationMs);
        if (left.Condition is { } condition)
        {
            Assert.NotNull(right.Condition);
            AssertCondition(condition, right.Condition, where);
        }
        else
        {
            Assert.Null(right.Condition);
        }
    }

    private static string Kind(SimulatedActionKind kind) => kind switch
    {
        SimulatedActionKind.Gcd => "gcd",
        SimulatedActionKind.Ogcd => "ogcd",
        SimulatedActionKind.Item => "item",
        SimulatedActionKind.Potion => "potion",
        _ => "gcd",
    };

    private static string Condition(SimulatedConditionKind kind) => kind switch
    {
        SimulatedConditionKind.OwnsStatus => "owns-status",
        SimulatedConditionKind.OwnsAnyStatus => "owns-any-status",
        SimulatedConditionKind.OwnsStatusWithStacks => "owns-status-with-stacks",
        SimulatedConditionKind.GaugeAtLeast => "gauge-at-least",
        SimulatedConditionKind.GaugeEquals => "gauge-equals",
        SimulatedConditionKind.GaugeNotEquals => "gauge-not-equals",
        _ => "owns-status",
    };

    private static string Field(SimulatedGaugeFieldId field) => field switch
    {
        SimulatedGaugeFieldId.ActiveSong => "active-song",
        SimulatedGaugeFieldId.SoulVoice => "soul-voice",
        SimulatedGaugeFieldId.Repertoire => "repertoire",
        SimulatedGaugeFieldId.SongRemainingMs => "song-remaining-ms",
        SimulatedGaugeFieldId.CodaCount => "coda-count",
        _ => "none",
    };

    private static string Side(SimulatedStatusSide side) => side == SimulatedStatusSide.Self ? "self" : "target";

    private static string Proc(SimulatedProcKind proc) => proc switch
    {
        SimulatedProcKind.HawksEye => "hawks-eye",
        _ => "none",
    };

    private static string Effect(SimulatedGaugeEffectKind kind) => kind switch
    {
        SimulatedGaugeEffectKind.Add => "add",
        SimulatedGaugeEffectKind.ClearCodas => "clear-codas",
        _ => "set",
    };
}
