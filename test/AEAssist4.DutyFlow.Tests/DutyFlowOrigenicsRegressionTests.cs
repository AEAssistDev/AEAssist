using System.Numerics;
using System.Text.Json;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

/// <summary>验证 T1208 一号首领后的浮台转场和上层路线衔接。</summary>
public sealed class DutyFlowOrigenicsRegressionTests
{
    [Fact]
    public void AfterFirstBossWalksEastOntoPlatformThenFollowsUpperCorridorWest()
    {
        var doc = LoadOrigenicsFlow();
        var position = new Vector3(74, -120, -144);
        var lastPull = doc.Nodes.FindIndex(n => n.Kind == DutyFlowNodeKind.PullAnchor
            && Vector3.Distance(n.Position.ToVector3(), position) < 4);
        Assert.True(lastPull >= 0);

        var engine = new DutyFlowEngine(new StubFlowPort());
        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Tank, position, 0).IsValid);
        Assert.True(engine.JumpToNode(lastPull + 1, position, 0));
        var time = 0f;
        DutyFlowStepResult Tick() => engine.Tick(new DutyFlowContext
        {
            NowSec = time += 0.5f,
            TerritoryId = 1208,
            InDuty = true,
            IsDutyStarted = true,
            PlayerRole = DutyFlowRoleCategory.Tank,
            PlayerPosition = position
        });

        // 按引擎下发的目标推进。旧路线在下层向西折返，卡在货箱旁。
        var step = Tick();
        var reachedApproach = false;
        for (var i = 0; i < 12 && step.State != DutyFlowState.WaitingTransition; i++)
        {
            Assert.True(step.MoveRequest.IsActive, step.FailureDetail);
            position = step.MoveRequest.TargetPosition;
            Assert.InRange(position.X, 73f, 90f);
            Assert.InRange(position.Y, -121f, -117f);
            reachedApproach |= Vector3.Distance(position, new(85, -120, -125)) < 4;
            step = Tick();
        }

        Assert.True(reachedApproach);
        Assert.Equal(DutyFlowState.WaitingTransition, step.State);
        Assert.InRange(Vector3.Distance(position, new(85.6f, -118.8f, -110.8f)), 0f, 2f);

        // 模拟抵达上层，随后应沿上层走廊向西回到下一组怪。
        position = new(49.4f, -94, -61);
        for (var i = 0; i < 12 && position.X > -105; i++)
        {
            step = Tick();
            Assert.Equal(DutyFlowState.RunningNode, step.State);
            if (!step.MoveRequest.IsActive)
                continue;
            position = step.MoveRequest.TargetPosition;
            Assert.InRange(position.Y, -95f, -93f);
            // 走廊在东侧有缺口，先向西绕过缺口再转弯。
            Assert.InRange(position.Z, position.X > 28f ? -69f : -85f, -58f);
        }
        Assert.InRange(position.X, -120f, -105f);
    }

    private static DutyFlowDocument LoadOrigenicsFlow()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "data", "packs", "_official", "duties", "d05origenics", "flow.json");
            if (File.Exists(path))
                return JsonSerializer.Deserialize(File.ReadAllText(path), DutyFlowJsonContext.Default.DutyFlowDocument)!;
        }
        throw new FileNotFoundException("Official Origenics flow.json not found.");
    }

    private sealed class StubFlowPort : IDutyFlowPort
    {
        public DutyFlowCapabilities Capabilities => DutyFlowCapabilities.ConfirmYesNo | DutyFlowCapabilities.UseReturn;
        public DutyFlowPortResult TryInteract(ulong gameObjectId, uint dataId, DutyInteractableKind kind) => throw new NotSupportedException();
        public DutyFlowPortResult TryConfirmSelectYesNo(bool accept) => throw new NotSupportedException();
        public DutyFlowPortResult TryUseReturn() => throw new NotSupportedException();
        public DutyFlowPortResult TryConfirmRevive() => throw new NotSupportedException();
        public void SetCombatActive(bool active, bool suspendAutoTarget) { }
        public DutyFlowPortResult TryLeaveDuty(bool forced) => throw new NotSupportedException();
    }
}
