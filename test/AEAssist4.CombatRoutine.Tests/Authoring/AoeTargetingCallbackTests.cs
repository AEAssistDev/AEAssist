using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 验证AoE回调经包会话隔离异常、停止派发及卸载时移除委托根。
public sealed class AoeTargetingCallbackTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProxyIsolatesFailuresAndRevokesTheCallbackWhenTheSessionCloses(bool throws)
    {
        var registry = new PackageInvocationRegistry();
        var session = PackageSessionKey.Create("test");
        registry.RegisterSession(session, () => { });
        var calls = 0;
        ICombatFrame? borrowedFrame = null;
        AoeTargetingCallback callback = (frame, context, targets) =>
        {
            calls++;
            borrowedFrame = frame;
            Assert.Equal(42, context.ExecutionEpoch);
            Assert.Equal(7UL, frame.Header.RuntimeSessionId);
            if (throws) throw new InvalidOperationException("Target scoring failed.");
            return new(12, new("test.aoe"), 300, 3);
        };
        var id = registry.Register(session, PackageCallbackKind.AoeTargeting, callback);
        var identity = new RotationIdentity(new PackageId("pkg"), new RotationId("rot"));
        var metadata = new RotationMetadata(identity, "Test", "Author", [JobId.Machinist], 1, 100, "Combat");
        var callbacks = new PackageCallbackMap { Resolvers = [], Commands = [], Plans = [], AoeTargeting = id };
        using var proxy = new PackageRotationProxy(registry, session, metadata, callbacks, new RotationFactStore([], new TimelineInterpreter()));
        var frame = new CombatFrame { Header = new(1_000, 70, 7) };
        var result = proxy.SelectAoeTarget(frame, default, 42);
        Assert.Equal(!throws, result.IsValid);
        Assert.False(proxy.Faulted);
        Assert.NotNull(borrowedFrame);
        Assert.Equal(default, borrowedFrame.Header); // 出口清空宿主缓存的借用视图。
        registry.Close(session);
        Assert.False(proxy.SelectAoeTarget(frame, default, 42).IsValid);
        Assert.Equal(1, calls);
        Assert.Equal(0, registry.CallbackCount);
    }

    [Fact]
    public void ClearingFluentAndFrozenDefinitionsReleasesTheTargetingClosure()
    {
        var (fluent, frozen, root) = Definitions();
        fluent.ClearDelegates();
        frozen.ClearDelegates();
        for (var attempt = 0; attempt < 5 && root.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(root.IsAlive);
        GC.KeepAlive(fluent);
        GC.KeepAlive(frozen);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Rotation, FrozenRotation, WeakReference) Definitions()
    {
        var root = new object();
        var fluent = Rotation.Create().Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .AoeTargeting((_, _, _) => { GC.KeepAlive(root); return default; });
        return (fluent, fluent.Freeze(), new WeakReference(root));
    }
}
