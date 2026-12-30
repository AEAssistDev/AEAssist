using System.Numerics;

namespace AEAssist4.DutyFlow;

public sealed partial class DutyFlowEngine
{
    /// <summary>SetPos 模式自动高空拉取亲信 NPC 相对目标点的默认抬升高度（yalms）。</summary>
    public const float SetPosPullNpcHeightOffsetYalms = 60f;
    internal const float SetPosPullNpcTriggerDistanceYalms = 15f;
    internal const float SetPosPullNpcTransitTriggerDistanceYalms = 30f;
    internal const float SetPosPullNpcTriggerHeightYalms = 6f;
    internal const float SetPosPullNpcGatherRadiusYalms = 6f;
    internal const float SetPosPullNpcGatherHeightYalms = 6f;
    internal const float SetPosPullNpcPlayerArrivalRadiusYalms = 6f;
    internal const float SetPosPullNpcPlayerArrivalHeightYalms = 8f;
    internal const float SetPosPullNpcTimeoutSec = 10f;
    private const float SetPosPullNpcHostileSenseMinRadiusYalms = 18f;
    private const float SetPosPullNpcHoverStopDistanceYalms = 1.5f;

    private bool _setPosPullNpcActive;
    private int _setPosPullNpcWaypointIndex = -1;
    private Vector3 _setPosPullNpcHoverPos;
    private float _setPosPullNpcStartSec = float.NegativeInfinity;
    private float _setPosPullNpcLastPauseTickSec = float.NegativeInfinity;
    private int _setPosPullNpcCompletedWaypointIndex = -1;

    private void ResetSetPosPullNpcState()
    {
        _setPosPullNpcActive = false;
        _setPosPullNpcWaypointIndex = -1;
        _setPosPullNpcHoverPos = Vector3.Zero;
        _setPosPullNpcStartSec = float.NegativeInfinity;
        _setPosPullNpcLastPauseTickSec = float.NegativeInfinity;
        _setPosPullNpcCompletedWaypointIndex = -1;
    }

    private void CompleteSetPosPullNpc(int waypointIndex)
    {
        _setPosPullNpcActive = false;
        _setPosPullNpcWaypointIndex = -1;
        _setPosPullNpcHoverPos = Vector3.Zero;
        _setPosPullNpcStartSec = float.NegativeInfinity;
        _setPosPullNpcLastPauseTickSec = float.NegativeInfinity;
        _setPosPullNpcCompletedWaypointIndex = waypointIndex;
    }

    /// <summary>
    /// 在 SetPos 传送模式下，落向战斗点位或长距离路点前先高空悬停拉取滞后的亲信 NPC，
    /// 待所有存活亲信 NPC 牵引至高空点位或超时后再落地推进，减少道中单人落怪堆暴毙。
    /// </summary>
    private bool TryRunSetPosPullNpc(
        in DutyFlowContext ctx,
        DutyFlowNode node,
        int waypointIndex,
        Vector3 target,
        bool isCombatTarget,
        out DutyFlowStepResult result)
    {
        result = default;

        if (_setPosPullNpcActive)
        {
            // 开关关闭、进入战斗、切换路点、流程已显式声明直接传送/忽略战斗/原地等待或已无存活亲信 NPC 时立即结束悬停并交还常规流程/战斗处理。
            if (!ctx.EnableSetPosPullNpc
                || _document?.RequiresDirectTeleport == true
                || node.IgnoreCombat
                || node.HoldPositionDuringWait
                || !ctx.InDuty
                || ctx.IsDead
                || ctx.InCombat
                || HasAnyPartyMemberInCombat(in ctx)
                || !HasAnyAliveNpcBuddy(in ctx)
                || _setPosPullNpcWaypointIndex != waypointIndex)
            {
                CompleteSetPosPullNpc(waypointIndex);
                return false;
            }

            if (ctx.IsBetweenAreas || ctx.IsCutscene)
            {
                if (!float.IsNegativeInfinity(_setPosPullNpcLastPauseTickSec)
                    && float.IsFinite(ctx.NowSec)
                    && ctx.NowSec > _setPosPullNpcLastPauseTickSec)
                {
                    _setPosPullNpcStartSec += ctx.NowSec - _setPosPullNpcLastPauseTickSec;
                }
                _setPosPullNpcLastPauseTickSec = ctx.NowSec;
                ApplyCombatState(active: false, suspendAutoTarget: true);
                _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
                SetState(DutyFlowState.WaitingTransition);
                result = BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
                return true;
            }

            _setPosPullNpcLastPauseTickSec = float.NegativeInfinity;

            var playerAtHover = HorizontalDistanceSquared(ctx.PlayerPosition, _setPosPullNpcHoverPos)
                <= SetPosPullNpcPlayerArrivalRadiusYalms * SetPosPullNpcPlayerArrivalRadiusYalms
                && MathF.Abs(ctx.PlayerPosition.Y - _setPosPullNpcHoverPos.Y) <= SetPosPullNpcPlayerArrivalHeightYalms;
            if (playerAtHover
                && AreAliveNpcBuddiesWithin(
                    _setPosPullNpcHoverPos,
                    in ctx,
                    SetPosPullNpcGatherRadiusYalms,
                    SetPosPullNpcGatherHeightYalms))
            {
                CompleteSetPosPullNpc(waypointIndex);
                return false;
            }

            if ((ctx.NowSec - _setPosPullNpcStartSec) >= SetPosPullNpcTimeoutSec)
            {
                CompleteSetPosPullNpc(waypointIndex);
                return false;
            }

            result = BuildSetPosPullNpcHoverResult(in ctx, _setPosPullNpcHoverPos);
            return true;
        }

        if (!ctx.EnableSetPosPullNpc
            || _document?.RequiresDirectTeleport == true
            || node.IgnoreCombat
            || node.HoldPositionDuringWait
            || !ctx.InDuty
            || ctx.IsDead
            || ctx.IsBetweenAreas
            || ctx.IsCutscene
            || ctx.InCombat
            || HasAnyPartyMemberInCombat(in ctx)
            || _setPosPullNpcCompletedWaypointIndex == waypointIndex
            || !HasAnyAliveNpcBuddy(in ctx))
        {
            return false;
        }

        var isCombatPoint = isCombatTarget
            || HasHostileWithin(in ctx, target, MathF.Max(node.ClearRadiusYalms, SetPosPullNpcHostileSenseMinRadiusYalms));
        var triggerDist = isCombatPoint
            ? SetPosPullNpcTriggerDistanceYalms
            : SetPosPullNpcTransitTriggerDistanceYalms;

        if (AreAliveNpcBuddiesWithin(target, in ctx, triggerDist, SetPosPullNpcTriggerHeightYalms))
            return false;

        _setPosPullNpcActive = true;
        _setPosPullNpcWaypointIndex = waypointIndex;
        _setPosPullNpcHoverPos = new Vector3(target.X, target.Y + SetPosPullNpcHeightOffsetYalms, target.Z);
        _setPosPullNpcStartSec = ctx.NowSec;
        _setPosPullNpcLastPauseTickSec = float.NegativeInfinity;
        result = BuildSetPosPullNpcHoverResult(in ctx, _setPosPullNpcHoverPos);
        return true;
    }

    private DutyFlowStepResult BuildSetPosPullNpcHoverResult(in DutyFlowContext ctx, Vector3 hoverPos)
    {
        ApplyCombatState(active: false, suspendAutoTarget: true);
        _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
        SetState(DutyFlowState.WaitingTransition);
        var move = new DutyFlowMoveRequest(
            IsActive: true,
            TargetPosition: hoverPos,
            StopDistanceYalms: SetPosPullNpcHoverStopDistanceYalms,
            RequestSprint: false,
            ShouldJump: false,
            DeflectDirectionXZ: Vector2.Zero,
            ShouldReplan: false,
            BypassNavmesh: true);
        return BuildResult(move, default, shouldAbort: false);
    }

    private static bool HasAnyAliveNpcBuddy(in DutyFlowContext ctx)
    {
        var span = ctx.PartyActors.Span;
        for (var i = 0; i < span.Length; i++)
        {
            ref readonly var member = ref span[i];
            if (member.GameObjectId == ctx.PlayerGameObjectId || member.IsDead)
                continue;
            if (member.IsNpcBuddy)
                return true;
        }

        return false;
    }

    private static bool AreAliveNpcBuddiesWithin(
        Vector3 referencePos,
        in DutyFlowContext ctx,
        float maxHorizontalYalms,
        float maxVerticalYalms)
    {
        var span = ctx.PartyActors.Span;
        var rSq = maxHorizontalYalms * maxHorizontalYalms;
        for (var i = 0; i < span.Length; i++)
        {
            ref readonly var member = ref span[i];
            if (member.GameObjectId == ctx.PlayerGameObjectId || member.IsDead || !member.IsNpcBuddy)
                continue;

            if (HorizontalDistanceSquared(referencePos, member.Position) > rSq)
                return false;

            if (MathF.Abs(referencePos.Y - member.Position.Y) > maxVerticalYalms)
                return false;
        }

        return true;
    }
}
