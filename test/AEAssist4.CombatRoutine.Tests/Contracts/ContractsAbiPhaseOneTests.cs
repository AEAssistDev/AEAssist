using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 契约 ABI 的行为回归：验证声明身份按 rotation 隔离、回调上下文原样承载调用身份与请求标识、预设与冻结及距离边界。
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

        var lifecycleId = identities[(int)InvocationKind.Lifecycle];
        var eventId = identities[(int)InvocationKind.ExecutionEvent];
        var lifecycleCtx = new LifecycleContext(7, lifecycleId);
        var eventCtx = new ExecutionEventContext(7, eventId);
        Assert.Equal(lifecycleId, lifecycleCtx.Invocation);
        Assert.Equal(eventId, eventCtx.Invocation);

        var requestId = new RequestId(42);
        var requestResult = new PriorityRequestResult(PriorityRequestSubmitOutcome.Accepted, requestId, PriorityRequestReason.None);
        Assert.Equal(requestId, requestResult.RequestId);
    }

    [Fact]
    public void NamedSettingPresetWithMutationKeysFrozenRotationClearAndHitboxDistanceNullRadiusWork()
    {
        var preset = new NamedSettingPreset("opener", ["m1"]);
        var updated = preset with { MutationKeys = ["m2", "m3"] };
        Assert.Equal(["m2", "m3"], updated.MutationKeys);

        var frozen = Rotation.Create()
            .Resolver(ResolverLane.Gcd, "main", static (_, _) => ResolverResult.NoDecision)
            .Command("burst", static (_, _) => NamedCommandResult.Completed)
            .Freeze();
        Assert.IsType<Dictionary<string, ResolverCallback>>(frozen.ResolverHandlers);
        Assert.IsType<Dictionary<string, NamedCommandCallback>>(frozen.CommandHandlers);
        Assert.Single(frozen.ResolverHandlers);
        Assert.Single(frozen.CommandHandlers);

        frozen.ClearDelegates();
        Assert.Empty(frozen.ResolverHandlers);
        Assert.Empty(frozen.CommandHandlers);

        var p = new PlayerSnapshot(1, JobId.Bard, 100, Vector3.Zero, 0f, 100, 100, 100, 100) { HitboxRadiusYalms = null };
        var e = default(EntitySnapshot) with { PositionYalms = new Vector3(3f, 0f, 4f), HitboxRadiusYalms = null };
        Assert.Equal(5f, FrameQuery.HitboxDistanceYalms(p, e));

        var nanPlayer = p with { PositionYalms = new Vector3(float.NaN, 0f, 0f) };
        Assert.Null(FrameQuery.HitboxDistanceYalms(nanPlayer, e));
        var infRadius = e with { HitboxRadiusYalms = float.PositiveInfinity };
        Assert.Null(FrameQuery.HitboxDistanceYalms(p, infRadius));
        var negRadius = e with { HitboxRadiusYalms = -1f };
        Assert.Null(FrameQuery.HitboxDistanceYalms(p, negRadius));
    }
}
