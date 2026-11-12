using System;
using System.IO;
using System.Linq;
using System.Reflection;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// Mechanical guardrails for the quota carrier: it must not grow into a
/// hand-written priority table, and it must never enter the planner state.
/// </summary>
public sealed class QuotaShapeTests
{
    private static readonly string[] BannedNames =
        ["ActionId", "Subject", "Preferred", "Priority", "Weight", "Rank", "CanonicalId"];

    [Fact]
    public void QuotaTypesCarryNoActionIdentity()
    {
        foreach (var type in new[] { typeof(ResourceQuota), typeof(QuotaResource) })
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
    public void QuotaIsAPureValueOutsideThePlannerState()
    {
        Assert.True(typeof(ResourceQuota).IsValueType);

        foreach (var field in typeof(PlannerState).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            Assert.NotEqual(typeof(ResourceQuota), field.FieldType);
            Assert.False(field.FieldType.IsArray &&
                         field.FieldType.GetElementType() == typeof(ResourceQuota),
                $"PlannerState.{field.Name} must not hold a quota table.");
        }
    }

    [Fact]
    public void QuotaValuesCompareByTheirThreeFields()
    {
        var a = new ResourceQuota(QuotaResource.Repertoire, 5_000, 2);
        var b = new ResourceQuota(QuotaResource.Repertoire, 5_000, 2);
        var c = new ResourceQuota(QuotaResource.Repertoire, 5_000, 3);

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.False(a.IsEmpty);
        Assert.True(new ResourceQuota(QuotaResource.SoulVoice, 0, 0).IsEmpty);
    }

    [Fact]
    public void QuotaSourceContainsNoActionIdentityLiterals()
    {
        var root = RepositoryRoots.Find();
        var path = Path.Combine(root, "src", "AEAssist.ACR.BardAI", "Decision", "ResourceQuota.cs");
        Assert.True(File.Exists(path), $"quota carrier source not found: {path}");

        var source = File.ReadAllText(path);
        var banned = new[]
        {
            "BardAction.", "BardActions.", "CanonicalId", "TryParseKey",
            "GeneratedFacts.Actions", "PlanAction.Of",
        };

        foreach (var token in banned)
            Assert.DoesNotContain(token, source, StringComparison.Ordinal);

        // Action keys must not appear in any method body of the carrier either
        // (the IL scan includes compiler-generated closures).
        var keys = new[] { "burst-shot", "heavy-shot", "caustic-bite", "stormbite", "iron-jaws" };
        var methods = typeof(ResourceQuota).GetMethods(BindingFlags.Public | BindingFlags.Instance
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
    public void QuotaMethodsNeverCallTheActionCatalog()
    {
        var methods = typeof(ResourceQuota).GetMethods(BindingFlags.Public | BindingFlags.Instance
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
}
