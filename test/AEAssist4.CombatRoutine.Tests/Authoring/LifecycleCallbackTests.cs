using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// v12 生命周期拆分的网：三个时机互相独立、ClearDelegates 清干净、诊断身份不漂。
// 拆分本身（通知不收帧、更新收非空帧）由 ContractsAbiPhaseOneTests 的 delegate 签名断言钉住。
public sealed class LifecycleCallbackTests
{
    [Fact]
    public void LifecycleSlotsAreIndependentAndOptional()
    {
        // 三个时机各是一个独立槽位：只声明 Update、不声明 Enter/Exit 是合法的。
        var frozen = Rotation.Create()
            .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .OnUpdate((_, _) => { })
            .Freeze();

        Assert.Null(frozen.Enter);
        Assert.Null(frozen.Exit);
        Assert.NotNull(frozen.Update);
    }

    [Fact]
    public void DeclaringTheSameLifecycleSlotTwiceIsRejected()
    {
        // SetOnce 逐槽位生效：同一时机第二次声明当场抛（不是等 Freeze）。
        Assert.Throws<InvalidOperationException>(() =>
            Rotation.Create()
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .OnExit(_ => { })
                .OnExit(_ => { }));
    }

    [Fact]
    public void ClearDelegatesClearsAllThreeLifecycleRoots()
    {
        var frozen = Rotation.Create()
            .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .OnEnter(_ => { })
            .OnExit(_ => { })
            .OnUpdate((_, _) => { })
            .Freeze();

        Assert.NotNull(frozen.Enter);
        Assert.NotNull(frozen.Exit);
        Assert.NotNull(frozen.Update);

        // 会话释放闭包调的就是这个方法；漏清任何一个都留一个委托根，collectible ALC 回收不掉。
        frozen.ClearDelegates();

        Assert.Null(frozen.Enter);
        Assert.Null(frozen.Exit);
        Assert.Null(frozen.Update);
    }

    [Fact]
    public void LifecycleCallbacksKeepStableInvocationIdentity()
    {
        // Invocation 的 key 是诊断身份，历史上是 "Enter"/"Exit"/"update"。这里把它钉住：
        // 拆分后有人把字面量换成 nameof(OnEnter) 之类，历史诊断就对不上了，且不会有别的测试报警。
        var registry = new PackageInvocationRegistry();
        var sessionKey = PackageSessionKey.Create("test");
        registry.RegisterSession(sessionKey, () => { });

        var invocations = new List<(InvocationKind Kind, string Key)>();
        var epochs = new List<long>();
        void Record(ILifecycleContext context)
        {
            invocations.Add((context.Invocation.Kind, context.Invocation.Key));
            epochs.Add(context.ExecutionEpoch);
        }

        var frozen = Rotation.Create()
            .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
            .OnEnter(context => Record(context))
            .OnExit(context => Record(context))
            .OnUpdate((_, context) => Record(context))
            .Freeze();

        var identity = new RotationIdentity(new PackageId("pkg"), new RotationId("rot"));
        var metadata = new RotationMetadata(identity, "Test", "Author", [JobId.Bard], 1, 100, "Combat");
        var callbacks = new PackageCallbackMap
        {
            Resolvers = new Dictionary<string, CallbackId>(StringComparer.Ordinal),
            Commands = new Dictionary<string, CallbackId>(StringComparer.Ordinal),
            Plans = new Dictionary<string, CallbackId>(StringComparer.Ordinal),
            Enter = registry.Register(sessionKey, PackageCallbackKind.Enter, frozen.Enter!),
            Exit = registry.Register(sessionKey, PackageCallbackKind.Exit, frozen.Exit!),
            Update = registry.Register(sessionKey, PackageCallbackKind.Update, frozen.Update!),
        };
        using var proxy = new PackageRotationProxy(registry, sessionKey, metadata, callbacks, new RotationFactStore([], new TimelineInterpreter()));

        proxy.OnEnter();
        proxy.OnExit();
        proxy.OnUpdate(new CombatFrame(), 7);

        Assert.Equal(3, invocations.Count);
        Assert.Equal((InvocationKind.Lifecycle, "Enter"), invocations[0]);
        Assert.Equal((InvocationKind.Lifecycle, "Exit"), invocations[1]);
        Assert.Equal((InvocationKind.Update, "update"), invocations[2]);
        // 通知期没有帧内 epoch，固定 0；只有 Update 拿得到真实 epoch。
        Assert.Equal([0L, 0L, 7L], epochs);
    }
}
