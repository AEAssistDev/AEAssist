using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// CustomUiTab相关测试。
public sealed class CustomUiTabTests
{
    [Fact]
    public void FreezePreservesCustomUiTabs()
    {
        var tab1 = new TestTab("acr.test.tab1");
        var tab2 = new TestTab("acr.test.tab2");
        var frozen = Rotation.Create()
            .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .CustomUi(tab1, tab2)
            .Freeze();

        Assert.Equal(2, frozen.CustomUiTabs.Count);
        Assert.Equal("acr.test.tab1", frozen.CustomUiTabs[0].TabNameKey);
        Assert.Equal("acr.test.tab2", frozen.CustomUiTabs[1].TabNameKey);
    }

    [Fact]
    public void EmptyCustomUiArrayIsRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            Rotation.Create()
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .CustomUi());
    }

    [Fact]
    public void NullTabNameKeyIsRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            Rotation.Create()
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .CustomUi(new TestTab("")));
    }

    [Fact]
    public void DuplicateTabNameKeyIsRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            Rotation.Create()
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .CustomUi(new TestTab("acr.test.dup"), new TestTab("acr.test.dup")));
    }

    [Fact]
    public void RotationWithoutCustomUiHasEmptyTabs()
    {
        var frozen = Rotation.Create()
            .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .Freeze();

        Assert.Empty(frozen.CustomUiTabs);
    }

    [Fact]
    public void ClearDelegatesClearsCustomUiTabs()
    {
        var frozen = Rotation.Create()
            .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .CustomUi(new TestTab("acr.test.tab"))
            .Freeze();

        Assert.Single(frozen.CustomUiTabs);
        frozen.ClearDelegates();
        Assert.Empty(frozen.CustomUiTabs);
    }

    [Fact]
    public void MetadataCarriesCustomUiTabs()
    {
        var tab = new TestTab("acr.test.metadata");
        var frozen = Rotation.Create()
            .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .CustomUi(tab)
            .Freeze();

        var identity = new RotationIdentity(new PackageId("pkg"), new RotationId("rot"));
        var metadata = new RotationMetadata(
            identity, "Test", "Author", [JobId.Bard],
            1, 100, "Combat",
            CustomUiTabs: frozen.CustomUiTabs);

        Assert.Single(metadata.CustomUiTabs);
        Assert.Equal("acr.test.metadata", metadata.CustomUiTabs[0].TabNameKey);
    }

    private sealed class TestTab(string tabNameKey) : ICustomUiTab
    {
        public string TabNameKey { get; } = tabNameKey;
        public int DrawCount { get; private set; }
        public void Draw(ICustomUiTabContext context) => DrawCount++;
    }
}
