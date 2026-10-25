using AEAssist4.CombatRoutine.Contracts;

using Xunit;
using C = AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Tests;

// AuthoringHelpers相关测试。
public sealed class AuthoringHelpersTests
{
    [Fact]
    public void FrameQueryActionReturnsNullWhenNoActions()
    {
        var frame = FrameWithActions(null);
        Assert.Null(FrameQuery.Action(frame, new("test")));
    }

    [Fact]
    public void FrameQueryActionReturnsStateWhenAvailableAndKeyMatches()
    {
        var key = new ActionCatalogKey("test");
        var state = new C.ActionStateSnapshot(key, C.Availability.Available, 1, 1, true, true, 0, 0, 1, 1, 0, 0, 0, 0, 25, ActionTargetCompatibility.Any);
        var frame = FrameWithActions([state]);
        var found = FrameQuery.Action(frame, key);
        Assert.NotNull(found);
        Assert.Equal(key, found!.Value.ActionKey);
    }

    [Fact]
    public void FrameQueryActionReturnsNullWhenKeyMisses()
    {
        var state = new C.ActionStateSnapshot(new("other"), C.Availability.Available, 1, 1, true, true, 0, 0, 1, 1, 0, 0, 0, 0, 25, ActionTargetCompatibility.Any);
        var frame = FrameWithActions([state]);
        Assert.Null(FrameQuery.Action(frame, new("test")));
    }

    [Fact]
    public void SettingsReadThrowsForUndeclaredKey()
    {
        var context = Context();

        var failure = Assert.Throws<SettingAccessException>(() => context.ReadBool("undeclared"));

        Assert.Equal("undeclared", failure.Key);
        Assert.Equal(SettingValueKind.Bool, failure.Expected);
        Assert.Null(failure.Actual);
    }

    [Fact]
    public void SettingsReadThrowsWhenReaderDoesNotMatchDeclaredKind()
    {
        var context = Context(("toggled", SettingValue.FromBool(true)));

        var failure = Assert.Throws<SettingAccessException>(() => context.ReadOption("toggled"));

        Assert.Equal("toggled", failure.Key);
        Assert.Equal(SettingValueKind.OptionKey, failure.Expected);
        Assert.Equal(SettingValueKind.Bool, failure.Actual);
    }

    [Fact]
    public void SettingsReadReturnsExactlyTheValuePassedIn()
    {
        var context = Context(
            ("toggled", SettingValue.FromBool(true)),
            ("count", SettingValue.FromInt64(99)),
            ("ratio", SettingValue.FromFiniteDouble(1.5)),
            ("label", SettingValue.FromText("hello")),
            ("mode", SettingValue.FromOptionKey("auto")),
            ("songs", SettingValue.FromOrderedUniqueList(["wanderer", "mage", "army"])),
            ("steps", SettingValue.FromCustomOpenerSteps([new("one", "burst")])));

        Assert.True(context.ReadBool("toggled"));
        Assert.Equal(99L, context.ReadInt("count"));
        Assert.Equal(1.5, context.ReadFloat("ratio"));
        Assert.Equal("hello", context.ReadString("label"));
        Assert.Equal("auto", context.ReadOption("mode"));
        Assert.Equal(["wanderer", "mage", "army"], context.ReadStringList("songs"));
        Assert.Equal("one", Assert.Single(context.ReadSteps("steps")).StepKey);
    }

    private static ResolverContext Context(params (string Key, SettingValue Value)[] values) => new(
        1,
        new(new(new("package"), new("rotation")), InvocationKind.Resolver, "resolver"),
        values.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));

    private static C.CombatFrame FrameWithActions(C.ActionStateSnapshot[]? states)
    {
        return default(C.CombatFrame) with { ActionStates = states ?? [] };
    }
}
