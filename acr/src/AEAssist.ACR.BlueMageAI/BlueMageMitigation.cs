using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlueMage.BlueMageActions;
using static AEAssist4.Jobs.BlueMage.BlueMageJobFacts;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>团伤优先昏乱，无法使用时将预计命中时刻交给 GCD lane 判断哥布防御。</summary>
internal sealed class BlueMageMitigation
{
    private const long MinimumCastMitigationLeadMs = 2_200;
    private const long MitigationApplicationMs = 650;
    private long? _impactAtMs;
    private ulong _caster;

    public void Reset() => _impactAtMs = null;

    public MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        Reset();
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= MitigationApplicationMs || !BlueMagePolicy.TryLevel(frame, out var level)
            || Covered(frame, request.CasterObjectId, remaining))
            return null;

        if (level >= AddleLevel && CanAddle(frame, request.CasterObjectId))
            return new(Addle.Key, ActionTarget.ForObjectId(request.CasterObjectId));

        var available = remaining - (frame.ExecutionWindow.GcdRemainingMs ?? 0);
        if (available <= MitigationApplicationMs || request.MarkerKind == DamageMarkerKind.TankBuster
            || !BlueMagePolicy.Ready(frame, Gobskin, forecast: true)
            || FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GobskinStatus) is > 0)
            return null;

        _impactAtMs = request.ImpactAtMs;
        _caster = request.CasterObjectId;
        // 正常穿插窗结束后往往已不足两秒读条。复活优先，且不预支尚未生效的即刻咏唱。
        if (!CanCastGobskin(frame, available)
            && level >= SwiftcastLevel && BlueMagePolicy.Ready(frame, Swiftcast)
            && !BlueMageHealing.NeedsSwiftcastForRaise(frame)
            && !BlueMagePolicy.HasStatus(frame, WaningNocturneStatus)
            && !BlueMagePolicy.HasStatus(frame, PhantomFlurryStatus))
            return new(Swiftcast.Key, ActionTarget.Self);
        return null;
    }

    public bool ShouldUseGobskin(ICombatFrame frame)
    {
        return _impactAtMs is { } impact
            && frame.AutoMitigationEnabled
            && CanCastGobskin(frame, impact - frame.Header.SampledAtMs - (frame.ExecutionWindow.GcdRemainingMs ?? 0))
            && !Covered(frame, _caster, impact - frame.Header.SampledAtMs)
            && BlueMagePolicy.Ready(frame, Gobskin)
            && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GobskinStatus) is not > 0;
    }

    private static bool CanCastGobskin(ICombatFrame frame, long available) =>
        BlueMagePolicy.HasStatus(frame, SwiftcastStatus)
            ? available > MitigationApplicationMs
            : frame.Player.IsMoving != true && available >= MinimumCastMitigationLeadMs;

    private static bool Covered(ICombatFrame frame, ulong caster, long remaining) =>
        RangedMitigationQuery.IsStatusCoveringImpact(frame, caster, AddleStatus, remaining)
        || RangedMitigationQuery.IsStatusCoveringImpact(frame, frame.Player.ObjectId, DiamondbackStatus, remaining)
        || RangedMitigationQuery.IsStatusCoveringImpact(frame, frame.Player.ObjectId, GobskinStatus, remaining);

    private static bool CanAddle(ICombatFrame frame, ulong caster) =>
        TargetSelection.Admit(frame, caster) == TargetAdmission.Admitted
        && TargetSelection.TryFindEntity(frame, caster, out var entity)
        && BlueMagePolicy.Ready(frame, Addle, entity.IsHostile == true ? null : caster)
        && (frame.IsActionTargetReachable(Addle.Key, caster) ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= AttackRange);
}
