using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatRoutine;

// AoE 目标描边控制器：维护非硬目标的短暂描边状态并在切靶、超时、脱战或停用时自动清除。
[Service]
public sealed class TargetOutlineController(IMemApiTargetOutline? targetOutline = null)
{
    private const int AoeOutlineDurationMs = 2_500;

    private ((ulong ObjectId, uint DataId) Target, CombatFrameHeader Scope, long ExpiresAtMs)? _aoeOutline;

    public void ObserveSubmitted(in CombatFrame frame, ActionIntent intent, ResolvedActionTarget target, long nowMs)
    {
        var aoe = frame.AoeTargeting;
        if (!aoe.IsValid
            || intent.ActionKey != aoe.ActionKey
            || intent.Target.Kind != ActionTargetKind.ObjectId
            || target.Kind != ResolvedActionTargetKind.ObjectId
            || target.ObjectId != aoe.ObjectId
            || target.FrozenDataId is not { } dataId)
        {
            return;
        }

        if (target.ObjectId != frame.CurrentTarget.ObjectId)
            _aoeOutline = ((target.ObjectId, dataId), frame.Header, nowMs + AoeOutlineDurationMs);
        else
            Clear();
    }

    public void Refresh(in CombatFrame frame, bool executionEnabled, bool isPaused, bool isStopped)
    {
        if (_aoeOutline is not { } outline)
            return;

        if (!frame.AoeDisabled
            && executionEnabled
            && !isPaused
            && !isStopped
            && frame.Encounter is { InCombat: true, DutyState: DutyState.InProgress }
            && frame.Header.RuntimeSessionId == outline.Scope.RuntimeSessionId
            && frame.Header.TerritoryId == outline.Scope.TerritoryId
            && frame.Header.SampledAtMs < outline.ExpiresAtMs
            && frame.CurrentTarget.ObjectId != outline.Target.ObjectId
            && TargetSelection.Admit(frame, outline.Target.ObjectId) == TargetAdmission.Admitted)
        {
            targetOutline?.Update(outline.Target);
        }
        else
        {
            Clear();
        }
    }

    public void Clear()
    {
        if (_aoeOutline is null)
            return;

        _aoeOutline = null;
        targetOutline?.Update(null);
    }
}
