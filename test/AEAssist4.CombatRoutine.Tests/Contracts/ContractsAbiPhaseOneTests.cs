using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 契约 ABI 的行为回归：验证声明身份按 rotation 隔离且回调上下文原样承载调用身份与请求标识。
public sealed class ContractsAbiPhaseOneTests
{
    [Fact]
    public void EveryAppDeclarationKindHasAStableRotationScopedIdentity()
    {
        var rotation = new RotationIdentity(new("package"), new("rotation"));
        var kinds = new[]
        {
            InvocationKind.Resolver,
            InvocationKind.NamedCommand,
            InvocationKind.Plan,
            InvocationKind.PlanStep,
            InvocationKind.PriorityRequestSource,
            InvocationKind.Hotkey,
            InvocationKind.Timeline,
            InvocationKind.Lifecycle,
            InvocationKind.Update,
            InvocationKind.ExecutionEvent,
        };
        var identities = kinds.Select(kind => new InvocationIdentity(rotation, kind, "stable-key")).ToArray();

        Assert.Equal(kinds.Length, identities.Distinct().Count());
        Assert.All(identities, identity => Assert.Equal(rotation, identity.Rotation));

        var requestId = new RequestId(42);
        var requestResult = new PriorityRequestResult(PriorityRequestSubmitOutcome.Accepted, requestId, PriorityRequestReason.None);
        Assert.Equal(requestId, requestResult.RequestId);
    }
}
