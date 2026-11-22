using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 自定义页签：`Freeze` 后保留、重名拒绝、`ClearDelegates` 清空、声明进元数据。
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
    public void DuplicateTabNameKeyIsRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            Rotation.Create()
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .CustomUi(new TestTab("acr.test.dup"), new TestTab("acr.test.dup")));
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

    private sealed class TestTab(string tabNameKey) : ICustomUiTab
    {
        public string TabNameKey { get; } = tabNameKey;
        public int DrawCount { get; private set; }
        public void Draw(ICustomUiTabContext context) => DrawCount++;
    }
}
