using AEAssist4.CombatRoutine.Contracts;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// IntentBuild相关测试。
public sealed class IntentBuildTests
{
    [Fact]
    public void GcdReturnsExecuteWithCorrectFields()
    {
        var key = new ActionCatalogKey("test-gcd");
        var result = IntentBuild.Gcd(key);

        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.Equal(key, result.Intent.ActionKey);
        Assert.Equal(ActionKind.Gcd, result.Intent.Kind);
        Assert.Equal(ActionLane.Gcd, result.Intent.Lane);
        Assert.Equal(WeaveTiming.Asap, result.Intent.Weave);
        Assert.Null(result.Intent.DeadlineMs);
        Assert.False(result.Intent.HoldGcdCycle);
    }

    [Fact]
    public void OgcdDefaultsToAsap()
    {
        var key = new ActionCatalogKey("test-ogcd");
        var result = IntentBuild.Ogcd(key);

        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.Equal(ActionKind.Ogcd, result.Intent.Kind);
        Assert.Equal(ActionLane.Ogcd, result.Intent.Lane);
        Assert.Equal(WeaveTiming.Asap, result.Intent.Weave);
    }

    [Fact]
    public void OgcdCarriesDeclaredWeaveTiming()
    {
        var result = IntentBuild.Ogcd(new ActionCatalogKey("test-ogcd"), WeaveTiming.SecondHalf);
        Assert.Equal(WeaveTiming.SecondHalf, result.Intent.Weave);
    }

    [Fact]
    public void PotionReturnsExecuteWithSelfTarget()
    {
        var key = new ActionCatalogKey("test-potion");
        var result = IntentBuild.Potion(key);

        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.Equal(ActionKind.Potion, result.Intent.Kind);
        Assert.Equal(ActionLane.Ogcd, result.Intent.Lane);
        Assert.Equal(ActionTarget.Self, result.Intent.Target);
    }
}
