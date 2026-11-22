using System.Text.Json.Nodes;
using AEAssist4.Framework.Diagnostics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 投影框架：逐 section 隔离、三重封顶、按点路径导航并自报可用的键。
//
// 这一层唯一存在的理由是：取值发生在框架线程上、而查我的人在线程池上，
// 所以它必须便宜、必须有界、且任何一个 provider 出事都不许把整份投影带走。
// 三条断言对应这三件事：逐 section 隔离、三重封顶、路径导航能自报可用的键。
public sealed class DebugRpcProjectionTests
{
    [Fact]
    public void AProviderThatThrowsDegradesOnlyItsOwnSection()
    {
        var projector = new DebugProjector(
        [
            new FakeProvider("good", (target, _) => target["value"] = 1),
            new FakeProvider("bad", (_, _) => throw new InvalidOperationException("boom"))
        ]);

        var projection = projector.Project();

        Assert.Equal(1, projection.Sections["good"]!["value"]!.GetValue<int>());
        Assert.False(projection.Sections.ContainsKey("bad"));
        var failure = Assert.Single(projection.Failures);
        Assert.Equal("bad", failure.Section);
        Assert.Equal(DebugSectionUnavailableReason.ProviderFault, failure.Reason);
    }

    [Fact]
    public void AProviderThatReturnsFalseIsReportedAsNotPublished()
    {
        var projector = new DebugProjector(
        [
            new FakeProvider("quiet", (_, _) => { }, published: false)
        ]);

        var projection = projector.Project();

        Assert.False(projection.Sections.ContainsKey("quiet"));
        var failure = Assert.Single(projection.Failures);
        Assert.Equal("quiet", failure.Section);
        Assert.Equal(DebugSectionUnavailableReason.NotPublished, failure.Reason);
    }

    [Fact]
    public void CollectionsLongerThanTheLimitAreTruncatedAndMarkedOnTheParent()
    {
        var projector = new DebugProjector(
        [
            new FakeProvider("alpha", (target, _) =>
            {
                var aura = new JsonArray();
                for (var index = 0; index < 100; index++)
                    aura.Add(index);
                target["aura"] = aura;
            })
        ]);

        var projection = projector.Project(DebugProjectionLimits.Default with { MaxCollectionItems = 32 });
        var alpha = projection.Sections["alpha"]!.AsObject();

        Assert.Equal(32, alpha["aura"]!.AsArray().Count);
        Assert.True(alpha["auraTruncated"]!.GetValue<bool>());
    }

    [Fact]
    public void NodesDeeperThanTheLimitAreCutOffAndMarkedOnTheParent()
    {
        var projector = new DebugProjector(
        [
            new FakeProvider("alpha", (target, _) => target["a"] = new JsonObject
            {
                ["b"] = new JsonObject
                {
                    ["c"] = new JsonObject
                    {
                        ["d"] = new JsonObject()
                    }
                }
            })
        ]);

        var projection = projector.Project(DebugProjectionLimits.Default with { MaxDepth = 3 });
        var alpha = projection.Sections["alpha"]!.AsObject();
        var a = alpha["a"]!.AsObject();
        var b = a["b"]!.AsObject();
        var c = b["c"]!.AsObject();

        Assert.True(c.ContainsKey("dTruncated"));
        Assert.False(c.ContainsKey("d"));
    }

    [Fact]
    public void ASectionOverItsByteCapIsReplacedInsteadOfBeingCutInHalf()
    {
        var projector = new DebugProjector(
        [
            new FakeProvider("huge", (target, _) => target["blob"] = new string('x', 200))
        ]);

        var projection = projector.Project(DebugProjectionLimits.Default with { MaxSectionBytes = 64 });
        var huge = projection.Sections["huge"]!.AsObject();

        Assert.Equal("ProviderFault", huge["unavailable"]!.GetValue<string>());
        Assert.True(huge["oversizeBytes"]!.GetValue<int>() > 64);
    }

    [Fact]
    public void QueryNavigatesByDottedPathAndReportsKeysWhenNotFound()
    {
        var projector = new DebugProjector(
        [
            new FakeProvider("alpha", (target, _) =>
            {
                target["inner"] = new JsonObject { ["value"] = 42 };
                target["list"] = new JsonArray(1, 2, 3);
            })
        ]);

        var hit = projector.Query("alpha.inner.value");
        Assert.True(hit.Found);
        Assert.Equal(42, hit.Node!.GetValue<int>());

        var miss = projector.Query("alpha.nope");
        Assert.False(miss.Found);
        Assert.Null(miss.Node);
        Assert.Equal(["inner", "list"], miss.AvailableKeys);

        // 数组没有键可枚举，长度就在响应里；给一串编造的 "#0/#1" 只会让调用方以为那是可查询的键。
        var array = projector.Query("alpha.list");
        Assert.True(array.Found);
        Assert.Equal(3, array.Node!.AsArray().Count);
        Assert.Empty(array.AvailableKeys);
    }

    // 假 provider：section 名 + 往 target 里写什么。`published: false` 冒充"这个 section 现在没内容"。
    private sealed class FakeProvider(string name, Action<JsonObject, DebugProjectionLimits> write, bool published = true)
        : IDebugStateProvider
    {
        public IReadOnlyList<DebugSectionInfo> Sections { get; } = [new(name, $"{name} section")];

        public bool Project(string section, JsonObject target, DebugProjectionLimits limits)
        {
            if (!published)
                return false;
            write(target, limits);
            return true;
        }
    }
}
