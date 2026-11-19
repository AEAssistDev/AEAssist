using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// Mechanical guardrails for the S4 compilation carrier: it is a class outside
/// the planner state, carries no action identity, and its gate reads state facts.
/// </summary>
public sealed class QuotaCompiledShapeTests
{
    private static readonly string[] BannedNames =
        ["ActionId", "Subject", "Preferred", "Priority", "Weight", "Rank", "CanonicalId"];

    private static readonly Type[] CarrierTypes =
        [typeof(CompiledQuota), typeof(QuotaBinding), typeof(QuotaGate)];

    private const int CountedAction = 97;

    [Fact]
    public void CompiledCarrierCarriesNoActionIdentity()
    {
        foreach (var type in CarrierTypes)
        {
            foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance
                                                   | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (member is not FieldInfo && member is not PropertyInfo)
                    continue;

                foreach (var banned in BannedNames)
                {
                    Assert.False(member.Name.Contains(banned, StringComparison.OrdinalIgnoreCase),
                        $"{type.Name}.{member.Name} must not name an action identity or a priority.");
                }
            }
        }
    }

    [Fact]
    public void CompiledCarrierIsAClassOutsideThePlannerState()
    {
        Assert.True(typeof(CompiledQuota).IsClass);
        Assert.False(typeof(CompiledQuota).IsValueType);
        Assert.True(typeof(QuotaBinding).IsValueType);

        foreach (var field in typeof(PlannerState).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            Assert.NotEqual(typeof(CompiledQuota), field.FieldType);
            Assert.False(field.FieldType.IsArray && field.FieldType.GetElementType() == typeof(CompiledQuota),
                $"PlannerState.{field.Name} must not hold the compilation carrier.");
        }
    }

    [Fact]
    public void CompiledCarrierDoesNotChangeTheStateByteBudget()
    {
        var size = Unsafe.SizeOf<PlannerState>();
        Assert.True(size <= PlanCapacity.StateByteBudget,
            $"PlannerState grew to {size} bytes, budget is {PlanCapacity.StateByteBudget}.");
        Assert.True(size * 100 <= PlanCapacity.StateByteBudget * 90,
            $"PlannerState reached {size} bytes, above the 90% line.");
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<PlannerState>());
    }

    [Fact]
    public void CompiledSourceContainsNoActionIdentityLiterals()
    {
        var root = RepositoryRoots.Find();
        var path = Path.Combine(root, "src", "AEAssist.ACR.BardAI", "Decision", "CompiledQuota.cs");
        Assert.True(File.Exists(path), $"carrier source not found: {path}");

        var source = File.ReadAllText(path);
        var banned = new[]
        {
            "BardAction.", "BardActions.", "CanonicalId", "TryParseKey",
            "GeneratedFacts.Actions", "PlanAction.Of",
        };
        foreach (var token in banned)
            Assert.DoesNotContain(token, source, StringComparison.Ordinal);

        var keys = new[] { "burst-shot", "heavy-shot", "caustic-bite", "stormbite", "iron-jaws" };
        var methods = typeof(CompiledQuota).GetMethods(BindingFlags.Public | BindingFlags.Instance
                                                       | BindingFlags.Static | BindingFlags.DeclaredOnly);
        foreach (var method in methods)
        {
            foreach (var literal in IlReferenceScan.StringLiterals(method))
            {
                foreach (var key in keys)
                    Assert.DoesNotContain(key, literal, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.NotEmpty(methods);
    }

    [Fact]
    public void CompiledMethodsNeverCallTheActionCatalog()
    {
        var methods = typeof(CompiledQuota).GetMethods(BindingFlags.Public | BindingFlags.Instance
                                                       | BindingFlags.Static | BindingFlags.DeclaredOnly);
        foreach (var method in methods)
        {
            foreach (var call in IlReferenceScan.CalledMethods(method))
            {
                var owner = call.DeclaringType;
                Assert.False(owner == typeof(BardActions) || owner == typeof(BardActionTable),
                    $"{method.Name} must not reach into the action catalog: {owner?.Name}.{call.Name}");
            }
        }
    }

    [Fact]
    public void AnEmptyCompilationIsANoOp()
    {
        var compiled = new CompiledQuota([], (in PlannerState _, long _) => true);
        var state = new BardPlanningKernel(360_000).CreateStart();

        Assert.True(compiled.IsEmpty);
        Assert.Null(compiled.ResourceAt(in state, 0));
        Assert.Null(compiled.ResourceAt(in state, 360_000));
    }

    [Fact]
    public void BindingsArePhaseOrderedAndGatedByThePredicate()
    {
        // Deliberately out of order: the carrier must sort by phase, not by declaration order.
        var compiled = new CompiledQuota(
            [
                new QuotaBinding(10_000, QuotaResource.SoulVoice, 1),
                new QuotaBinding(0, QuotaResource.Repertoire, 1),
                new QuotaBinding(5_000, QuotaResource.BurstCooldown, 0),
            ],
            (in PlannerState _, long _) => true);
        var state = new BardPlanningKernel(360_000).CreateStart();

        Assert.Equal(0L, compiled.Bindings[0].PhaseMs);
        Assert.Equal(5_000L, compiled.Bindings[1].PhaseMs);
        Assert.Equal(10_000L, compiled.Bindings[2].PhaseMs);

        // The 5000ms entry has Amount 0, so the 0ms entry stays active until 10000ms.
        Assert.Equal(QuotaResource.Repertoire, compiled.ResourceAt(in state, 4_000));
        Assert.Equal(QuotaResource.Repertoire, compiled.ResourceAt(in state, 5_000));
        Assert.Equal(QuotaResource.SoulVoice, compiled.ResourceAt(in state, 10_000));
        Assert.Null(compiled.ResourceAt(in state, -1));
    }

    [Fact]
    public void AStateFactAloneChangesTheUnlockedResource()
    {
        var kernel = new BardPlanningKernel(360_000);
        var untouched = kernel.CreateStart();
        var used = kernel.CreateStart();
        used.RecordActionUse(CountedAction);

        QuotaGate gate = (in PlannerState state, long _) => state.ActionUseCountOf(CountedAction) == 0;
        var compiled = new CompiledQuota(
            [new QuotaBinding(0, QuotaResource.Repertoire, 1)], gate);

        Assert.Equal(QuotaResource.Repertoire, compiled.ResourceAt(in untouched, 0));
        Assert.Null(compiled.ResourceAt(in used, 0));
    }
}
