using System.Numerics;
using AEAssist4.Mechanics;

namespace AEAssist4.Movement;

/// <summary>Single movement sovereignty owner in the arbitration pipeline.</summary>
public enum MovementOwner : byte
{
    /// <summary>No automated movement active; input is completely idle.</summary>
    None = 0,

    /// <summary>Macro navigation (Navex or degraded straight line) holds movement sovereignty.</summary>
    MacroNavex = 1,

    /// <summary>
    /// RMIWalk mutex handover pending: MoveStop() was sent to Navex and we wait for
    /// CurrentPlanId == 0 before driving IMemApiMovement locally.
    /// </summary>
    HandoverPending = 2,

    /// <summary>Micro geometric avoidance solver holds movement sovereignty.</summary>
    MicroSolver = 3,

    /// <summary>User manual movement input preempts all automation (with 0.4s release hysteresis).</summary>
    UserManualOverride = 4
}

/// <summary>Micro-solver movement and facing request submitted to <see cref="MovementArbiter"/> (zero allocation).</summary>
public readonly record struct MicroMovementRequest(
    bool IsActive,
    bool HasActiveHazard,
    Vector3 TargetPoint3D,
    Vector3 FallbackDirection3D = default,
    float? LockedFacingRad = null)
{
    /// <summary>Empty micro movement request.</summary>
    public static MicroMovementRequest None => default;

    /// <summary>
    /// Builds a micro movement request from solver output and current player height.
    /// IsActive is true ONLY when the solver actually requires displacement (never solely because a hazard exists).
    /// </summary>
    public static MicroMovementRequest FromSolverResult(
        in SolverResult result,
        float playerY,
        bool hasActiveHazard,
        float? lockedFacingRad = null) =>
        new(
            IsActive: result.NeedsMove,
            HasActiveHazard: hasActiveHazard,
            TargetPoint3D: new Vector3(result.NextWaypoint.X, playerY, result.NextWaypoint.Y),
            FallbackDirection3D: Vector3.Zero,
            LockedFacingRad: lockedFacingRad);
}

/// <summary>Macro navigation movement request submitted to <see cref="MovementArbiter"/> (zero allocation).</summary>
public readonly record struct MacroMovementRequest(
    bool IsActive,
    Vector3 Destination3D,
    bool IsDegradedStraightLine = false)
{
    /// <summary>Empty macro movement request.</summary>
    public static MacroMovementRequest None => default;
}

/// <summary>Single-frame summary produced by <see cref="MovementArbiter"/>.</summary>
public readonly record struct MovementArbiterDecision(
    MovementOwner Owner,
    bool LocalMovementActive,
    bool NavexStopRequested,
    bool WithinArrivalDeadband,
    float RemainingHysteresisSec,
    bool FacingApplied = false);
