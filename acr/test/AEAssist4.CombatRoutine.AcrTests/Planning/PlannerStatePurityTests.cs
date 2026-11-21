using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// Byte-budget gate for the planner state. The capacity comments reference this
/// test by name; keeping it executable is what makes the budget a real check.
/// </summary>
public sealed class PlannerStatePurityTests
{
    // A new field can land inside existing padding without changing
    // Unsafe.SizeOf (see PlanEnemySlot.cs:56-59), so the byte gate alone cannot
    // prove that no action-id-keyed table was added. Pin the whole field surface.
    // Snapshot of the 53 public instance fields, sorted with StringComparer.Ordinal.
    private static readonly string[] PinnedFieldNames =
    [
        "ActionUseCount", "ActionUseCounts", "AnimationLockRemainingMs", "AnimationLockUnknown",
        "BurstCycleMs", "BurstWindowKnown", "CastActionId", "CastInterruptible",
        "CastRemainingMs", "CombatEndMs", "ComboRemainingMs", "ComboStep",
        "CountdownRemainingMs", "Enemies", "EnemyCount", "GaugeSlotCount",
        "GaugeSlots", "GcdDurationMs", "GcdRemainingMs", "GcdRemainingUnknown",
        "Hp", "InBurstWindow", "InCountdown", "InFinalBurst", "InFlight",
        "InFlightCount", "IsActionLocked", "IsCombatEnded", "IsDead", "IsImmune",
        "LastConfirmedSequence", "MaxHp", "MitigationPercent", "Mp", "NextBurstInMs",
        "NowMs", "ObligationCount", "Obligations", "OpenerPhase", "OpenerTargetBurstGcd",
        "Phase", "PhaseNowMs", "RecastGroupCount", "RecastGroups", "Resource",
        "SelfStatusCount", "SelfStatuses", "ShieldPercent", "TimelineEventCount",
        "TimelineEvents", "Versions", "WeaveCapacityKnown", "WeaveSlotsAvailable",
    ];

    [Fact]
    public void StateHasNoNewFields()
    {
        var names = typeof(PlannerState).GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Select(field => field.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(PinnedFieldNames, names);
    }

    [Fact]
    public void StateStaysWithinByteBudget()
    {
        var size = Unsafe.SizeOf<PlannerState>();
        var budget = PlanCapacity.StateByteBudget;

        Assert.True(size <= budget,
            $"PlannerState is {size} B; the byte budget is {budget} B");

        // The exact size is pinned so the annotations in PlanCapacity.cs / PlanFrontierHeap.cs
        // cannot drift silently; update all three together when a field is added.
        Assert.Equal(7_024, size);

        // The comment in PlanCapacity.cs records a 90% headroom line. Keep the
        // state below it so a single new table cannot eat the whole margin.
        Assert.True(size * 100 <= budget * 90,
            $"PlannerState is {size} B; the 90% headroom line is {budget * 90 / 100} B");
    }

    [Fact]
    public void StateRemainsAnUnmanagedValueType()
    {
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<PlannerState>(),
            "PlannerState must stay a pure value type: search copies it per node.");
    }

    [Fact]
    public void StateCarriesNoQuotaOrCommitmentTables()
    {
        // The quota / commitment carrier lives in the package as a class, never
        // as a field on the state. This gate refuses the "just add one table"
        // shortcut that would push PlannerState past its byte budget.
        var banned = new[] { "Quota", "Commitment", "Prerequisite", "Priority", "Weight", "Rank" };
        var fields = typeof(PlannerState).GetFields(BindingFlags.Public | BindingFlags.Instance);

        foreach (var field in fields)
        {
            foreach (var word in banned)
            {
                Assert.False(field.Name.Contains(word, StringComparison.OrdinalIgnoreCase),
                    $"PlannerState.{field.Name} must not carry a {word} table; the carrier belongs to the package.");
            }
        }
    }
}
