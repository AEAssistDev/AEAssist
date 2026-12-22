using System.Numerics;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

// Regression tests for DutyFlowEngine single state machine: Stop() clears references, SelectYesno failure
// does not silently skip, and 64-bit GameObjectId is preserved end-to-end.
public sealed class DutyFlowEngineTests
{
    private sealed class FakeDutyFlowPort : IDutyFlowPort
    {
        public int StopMoveCalls { get; private set; }
        public List<ulong> InteractedObjectIds { get; } = [];
        public Func<ulong, uint, DutyInteractableKind, DutyFlowPortResult>? OnInteract { get; set; }
        public Func<bool, DutyFlowPortResult>? OnYesNo { get; set; }

        public bool RequestMove(in DutyFlowMoveRequest request) => true;
        public void StopMove() => StopMoveCalls++;
        public DutyFlowPortResult TryInteract(ulong gameObjectId, uint dataId, DutyInteractableKind kind)
        {
            InteractedObjectIds.Add(gameObjectId);
            return OnInteract?.Invoke(gameObjectId, dataId, kind) ?? DutyFlowPortResult.Succeeded;
        }
        public DutyFlowPortResult TryConfirmSelectYesNo(bool accept) =>
            OnYesNo?.Invoke(accept) ?? DutyFlowPortResult.Failed("YesNo handler unavailable");
        public DutyFlowPortResult TryUseReturn() => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryConfirmRevive() => DutyFlowPortResult.Succeeded;
        public void SetCombatActive(bool active, bool suspendAutoTarget) { }
        public DutyFlowPortResult TryLeaveDuty(bool forced) => DutyFlowPortResult.Succeeded;
    }

    [Fact]
    public void StopClearsAllActiveDocumentAndRoleReferences()
    {
        var port = new FakeDutyFlowPort();
        var engine = new DutyFlowEngine(port);
        var doc = new DutyFlowDocument
        {
            TerritoryId = 1040u,
            DutyKey = "stop_test",
            Nodes =
            [
                new DutyFlowNode { Id = "p1", Kind = DutyFlowNodeKind.PullAnchor, Position = new DutyFlowVector3(0f, 1f, 0f) }
            ]
        };

        var validation = engine.Start(doc, DutyFlowRoleCategory.Tank, Vector3.Zero, nowSec: 0f);
        Assert.True(validation.IsValid);
        Assert.Same(doc, engine.ActiveDocument);
        Assert.NotNull(engine.ActiveRoleProfile);
        Assert.Equal(DutyFlowState.RunningNode, engine.State);

        engine.Stop();
        Assert.Equal(DutyFlowState.Idle, engine.State);
        Assert.Null(engine.ActiveDocument);
        Assert.Null(engine.ActiveRoleProfile);
        Assert.Equal(0, engine.TotalNodes);
        Assert.Equal(string.Empty, engine.CurrentNodeId);
        Assert.True(port.StopMoveCalls > 0);
    }

    [Fact]
    public void SelectYesNoWithoutHandlerExplicitlyFailsInsteadOfSkippingAndPasses64BitGameObjectId()
    {
        const ulong high64BitObjectId = 0x0000_0001_0000_BEEFUL;
        var port = new FakeDutyFlowPort
        {
            OnYesNo = _ => DutyFlowPortResult.Failed("SelectYesno handler unavailable")
        };
        var engine = new DutyFlowEngine(port);
        var doc = new DutyFlowDocument
        {
            TerritoryId = 1040u,
            DutyKey = "yesno_test",
            Nodes =
            [
                new DutyFlowNode
                {
                    Id = "door_1",
                    Kind = DutyFlowNodeKind.Interactable,
                    InteractableKind = DutyInteractableKind.Door,
                    DataId = 2000123u,
                    RequiresYesNo = true,
                    Position = new DutyFlowVector3(1f, 1f, 0f),
                    MaxInteractDistanceYalms = 4f
                },
                new DutyFlowNode
                {
                    Id = "after_door",
                    Kind = DutyFlowNodeKind.PullAnchor,
                    Position = new DutyFlowVector3(5f, 1f, 0f)
                }
            ]
        };

        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Melee, Vector3.Zero, nowSec: 0f).IsValid);

        var ctx = new DutyFlowContext
        {
            NowSec = 1f,
            TerritoryId = 1040u,
            InDuty = true,
            PlayerRole = DutyFlowRoleCategory.Melee,
            PlayerPosition = Vector3.Zero,
            NearbyActors = new[]
            {
                new DutyFlowActor
                {
                    GameObjectId = high64BitObjectId,
                    DataId = 2000123u,
                    Kind = DutyFlowActorKind.Interactable,
                    Position = new Vector3(1f, 1f, 0f),
                    IsInteractable = true
                }
            }
        };

        var step = engine.Tick(in ctx);
        Assert.Equal(high64BitObjectId, Assert.Single(port.InteractedObjectIds));
        Assert.Equal(DutyFlowState.Failed, step.State);
        Assert.Equal(DutyFlowFailureReason.YesNoHandlerUnavailable, engine.FailureReason);
        Assert.Equal(0, engine.CurrentNodeIndex);
    }
}
