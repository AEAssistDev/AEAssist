using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.BeastmasterAI.BeastmasterPolicy;
using static AEAssist4.Jobs.Beastmaster.BeastmasterActions;
using static AEAssist4.Jobs.Beastmaster.BeastmasterJobFacts;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>响应宿主识别的伤害与按血量使用同调借用/本能防护。</summary>
internal sealed class BeastmasterDefense
{
    private const long MitigationApplicationMs = 650;
    private long? _impactAtMs;

    public void Reset() => _impactAtMs = null;

    public void Observe(ICombatFrame frame)
    {
        if (!frame.AutoMitigationEnabled || frame.Encounter.InCombat != true || frame.Player.IsDead == true
            || frame.Encounter.DutyState != DutyState.InProgress || _impactAtMs <= frame.Header.SampledAtMs)
            Reset();
    }

    // 借用是能力技，防御本能对应的魔兽技只能在后续 GCD 窗口提交。
    public bool ShouldUseBeastTech(ICombatFrame frame)
    {
        if (!frame.AutoMitigationEnabled || frame.Encounter.InCombat != true || !HasDefensiveInstinct(frame))
            return false;

        var remaining = (_impactAtMs - frame.Header.SampledAtMs).GetValueOrDefault();
        if (remaining > MitigationApplicationMs + (frame.ExecutionWindow.GcdRemainingMs ?? 0))
            return !SkinCovers(frame, remaining);

        return FrameQuery.HpPercent(frame.Player) is <= 65 && !SkinCovers(frame, 0);
    }

    public static ResolverResult? Personal(ICombatFrame frame)
    {
        if (!frame.AutoMitigationEnabled || FrameQuery.HpPercent(frame.Player) is not { } hp || hp > 65)
            return null;

        if (HasStatus(frame, BeastSkinStatus) || HasStatus(frame, BugSkinStatus) || HasStatus(frame, ScaleSkinStatus))
            return null;

        if (frame.JobGauge?.Beastmaster is { ActiveBattlehorn: > 0 }
            && HasStatus(frame, KinshipStatus)
            && !HasAnyBorrowedInstinct(frame)
            && Ready(frame, Borrow))
        {
            return SelfOgcd(Borrow);
        }

        return null;
    }

    public MitigationAction? Mitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        Reset();
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= MitigationApplicationMs || !TryLevel(frame, out var level)
            || level < BeastTechLevel || SkinCovers(frame, remaining))
            return null;

        _impactAtMs = request.ImpactAtMs;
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

    private static bool SkinCovers(ICombatFrame frame, long remaining)
    {
        var self = frame.Player.ObjectId;
        return RangedMitigationQuery.IsStatusCoveringImpact(frame, self, BeastSkinStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, BugSkinStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, ScaleSkinStatus, remaining);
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
