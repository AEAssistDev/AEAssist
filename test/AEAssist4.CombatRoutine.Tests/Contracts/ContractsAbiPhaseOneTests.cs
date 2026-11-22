using System.Reflection;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 契约 ABI 的钉子：帧大小预算、纯值公开面、回调签名，以及废弃类型不许复活。
public sealed class ContractsAbiPhaseOneTests
{

    [Fact]
    public void EveryAppDeclarationKindHasAStableRotationScopedIdentity()
    {
        var rotation = new RotationIdentity(new("package"), new("rotation"));
        var kinds = new[] { InvocationKind.Resolver, InvocationKind.NamedCommand, InvocationKind.Plan, InvocationKind.PlanStep, InvocationKind.PriorityRequestSource, InvocationKind.Hotkey, InvocationKind.Timeline, InvocationKind.Lifecycle, InvocationKind.Update, InvocationKind.ExecutionEvent };
        var identities = kinds.Select(kind => new InvocationIdentity(rotation, kind, "stable-key")).ToArray();

        Assert.Equal(kinds.Length, identities.Distinct().Count());
        Assert.All(identities, identity => Assert.Equal(rotation, identity.Rotation));
        Assert.Equal(typeof(InvocationIdentity), typeof(LifecycleContext).GetProperty(nameof(CallbackContext.Invocation))!.PropertyType);
        Assert.Equal(typeof(InvocationIdentity), typeof(ExecutionEventContext).GetProperty(nameof(CallbackContext.Invocation))!.PropertyType);
        Assert.Equal(typeof(RequestId), typeof(PriorityRequestResult).GetProperty(nameof(PriorityRequestResult.RequestId))!.PropertyType.GetGenericArguments().Single());
    }
}
