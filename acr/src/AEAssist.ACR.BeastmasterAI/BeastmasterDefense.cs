using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.BeastmasterAI.BeastmasterPolicy;
using static AEAssist4.JobPack.Beastmaster.BeastmasterActions;
using static AEAssist4.JobPack.Beastmaster.BeastmasterJobFacts;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>响应宿主识别的伤害与按血量使用同调借用/本能防护。</summary>
internal static class BeastmasterDefense
{
    private const long MitigationApplicationMs = 650;

    public static ResolverResult? Personal(ICombatFrame frame)
    {
        if (!frame.AutoMitigationEnabled || FrameQuery.HpPercent(frame.Player) is not { } hp || hp > 65)
            return null;

        if (HasStatus(frame, BeastSkinStatus) || HasStatus(frame, BugSkinStatus) || HasStatus(frame, ScaleSkinStatus))
            return null;

        if (HasDefensiveInstinct(frame) && Ready(frame, BeastTech))
            return IntentBuild.Gcd(BeastTech.Key, ActionTarget.Self);

        if (frame.JobGauge?.Beastmaster is { ActiveBattlehorn: > 0 }
            && HasStatus(frame, KinshipStatus)
            && !HasAnyBorrowedInstinct(frame)
            && Ready(frame, Borrow))
        {
            return SelfOgcd(Borrow);
        }

        return null;
    }

    public static MitigationAction? Mitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= MitigationApplicationMs || !TryLevel(frame, out var level))
            return null;

        var self = frame.Player.ObjectId;
        if (RangedMitigationQuery.IsStatusCoveringImpact(frame, self, BeastSkinStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, BugSkinStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, ScaleSkinStatus, remaining))
        {
            return null;
        }

        if (level >= BeastTechLevel && HasDefensiveInstinct(frame) && Ready(frame, BeastTech))
            return new(BeastTech.Key, ActionTarget.Self);

        if (level >= BorrowLevel
            && frame.JobGauge?.Beastmaster is { ActiveBattlehorn: > 0 }
            && HasStatus(frame, KinshipStatus)
            && !HasAnyBorrowedInstinct(frame)
            && Ready(frame, Borrow))
        {
            return new(Borrow.Key, ActionTarget.Self);
        }

        return null;
    }

    internal static bool HasDefensiveInstinct(ICombatFrame frame) =>
        HasStatus(frame, InstinctBeastStatus)
        || HasStatus(frame, InstinctBugStatus)
        || HasStatus(frame, InstinctScaleStatus);

    internal static bool HasAnyBorrowedInstinct(ICombatFrame frame) =>
        HasStatus(frame, InstinctBeastStatus)
        || HasStatus(frame, InstinctBugStatus)
        || HasStatus(frame, InstinctWingStatus)
        || HasStatus(frame, InstinctPlantStatus)
        || HasStatus(frame, InstinctAquaticStatus)
        || HasStatus(frame, InstinctScaleStatus)
        || HasStatus(frame, InstinctCursedStatus)
        || HasStatus(frame, InstinctUndeadStatus);
}
