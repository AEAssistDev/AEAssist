using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Hosting;

// 验证精确技能 ID 的提交约束与替换恢复。
public sealed class ExactActionSubmissionTests
{
    private const uint RequestedId = 41;
    private const uint ReplacementId = 42;
    private const ulong TargetId = 7;

    [Fact]
    public void ZeroAdjustedIdIsObservedWithoutNativeSubmission()
    {
        var result = ActionUseResult.CheckExactActionId(NativeActionKind.ExactAction, RequestedId, 0);

        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.Equal(ActionUseFailureKind.ActionIdChanged, result.FailureKind);
        Assert.Equal(0u, result.ObservedAdjustedActionId);
        Assert.Null(result.NativeSubmittedActionId);
    }

    [Fact]
    public void ExactActionWithMatchingIdReachesTheWorld()
    {
        var world = CreateWorld(replacementMinLevel: 101);
        var actions = new MockMemApiAction(world);

        var result = actions.TryUseAction(RequestedId, NativeActionKind.ExactAction, ResolvedActionTarget.ForObjectId(TargetId));

        Assert.True(result.Succeeded);
        Assert.Equal(1, world.ActionRequests);
        Assert.Equal(1, world.UsedActionCount(RequestedId));
    }

    [Fact]
    public void ChangedExactActionNeverReachesTheWorldAndRecoversWhenMappingChanges()
    {
        var world = CreateWorld(replacementMinLevel: 0);
        var actions = new MockMemApiAction(world);
        var target = ResolvedActionTarget.ForObjectId(TargetId);

        var rejected = actions.TryUseAction(RequestedId, NativeActionKind.ExactAction, target);

        Assert.False(rejected.Succeeded);
        Assert.Equal(ActionUseFailureKind.ActionIdChanged, rejected.FailureKind);
        Assert.Equal(ReplacementId, rejected.ObservedAdjustedActionId);
        Assert.Null(rejected.NativeSubmittedActionId);
        Assert.Equal(0, world.ActionRequests);
        Assert.Equal(0, world.UsedActionCount(ReplacementId));

        world.Declare(RequestedAction(replacementMinLevel: 101));

        var recovered = actions.TryUseAction(RequestedId, NativeActionKind.ExactAction, target);

        Assert.True(recovered.Succeeded);
        Assert.Equal(1, world.ActionRequests);
        Assert.Equal(1, world.UsedActionCount(RequestedId));
        Assert.Equal(0, world.UsedActionCount(ReplacementId));
    }

    [Fact]
    public void OrdinaryActionStillExecutesItsUpgrade()
    {
        var world = CreateWorld(replacementMinLevel: 0);
        var actions = new MockMemApiAction(world);

        var result = actions.TryUseAction(RequestedId, NativeActionKind.Action, ResolvedActionTarget.ForObjectId(TargetId));

        Assert.True(result.Succeeded);
        Assert.Equal(1, world.ActionRequests);
        Assert.Equal(1, world.UsedActionCount(ReplacementId));
    }

    private static SimulatedActionSpec RequestedAction(byte replacementMinLevel) =>
        SimulatedActionSpec.Gcd(RequestedId, replacementInto: ReplacementId) with { ReplacementMinLevel = replacementMinLevel };

    private static SimulatedCombatWorld CreateWorld(byte replacementMinLevel)
    {
        var world = new SimulatedCombatWorld();
        world.Declare(RequestedAction(replacementMinLevel));
        world.Declare(SimulatedActionSpec.Gcd(ReplacementId));
        world.SetEntities([new SimEntity(new EntitySnapshot(
            TargetId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1f, 0f, null, null,
            null, null, true, true, false, true, 10_000, 10_000, null, null, null), "Dummy")]);
        world.SetCurrentTarget(TargetId);
        return world;
    }
}
