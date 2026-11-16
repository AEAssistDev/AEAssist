using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;

namespace AEAssist4.TargetSelector;

// 在节流与手动切换宽限期之外选优；每次最多向游戏提交一个硬目标。
[Service(typeof(ICombatFrameTargetSelector))]
internal sealed class TargetSelectorService(
    Configuration configuration,
    IMemApiTarget targets,
    IEnumerable<IDutyTargetRule> dutyRules) : ICombatFrameTargetSelector
{
    private const long EvaluationIntervalMs = 150;
    private const long ManualSelectionHoldMs = 1_200;

    private readonly EnemyTargetRanker _ranker = new(dutyRules);
    private (uint TerritoryId, ulong RuntimeSessionId, ulong PlayerId)? _scope;
    private ulong? _observedTarget;
    private long _nextEvaluationAtMs;
    private long _preserveCurrentUntilMs;

    public bool TrySelectTarget(in CombatFrame frame, out ulong selectedObjectId) =>
        TrySelectTarget(frame, null, 0, out selectedObjectId);

    public bool TrySelectTarget(in CombatFrame frame, IAoeTargetingProvider? aoe, long epoch, out ulong selectedObjectId)
    {
        selectedObjectId = 0;
        if (configuration.TargetSelector is not { Enabled: true } settings
            || frame.Header.TerritoryId == 0
            || frame.Encounter.IsPvp != false
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
        {
            _scope = null;
            return false;
        }

        var scope = (frame.Header.TerritoryId, frame.Header.RuntimeSessionId, frame.Player.ObjectId);
        var now = frame.Header.SampledAtMs;
        var current = frame.CurrentTarget.ObjectId;
        if (_scope != scope)
        {
            _scope = scope;
            _observedTarget = current;
            _nextEvaluationAtMs = now;
            _preserveCurrentUntilMs = now;
        }
        else if (current != _observedTarget)
        {
            _observedTarget = current;
            _preserveCurrentUntilMs = current is > 0 ? now + ManualSelectionHoldMs : now;
        }

        // 保留硬目标时不必建立候选索引；目标槽清空后恢复获取。
        if ((settings.KeepCurrentTarget && current is > 0)
            || frame.Player.IsCasting == true || now < _nextEvaluationAtMs)
            return false;

        _nextEvaluationAtMs = now + EvaluationIntervalMs;
        if (_ranker.Pick(frame, settings, preserveCurrent: now < _preserveCurrentUntilMs, aoe, epoch) is not { } candidate
            || !targets.TrySetHostileTarget(candidate.ObjectId, candidate.DataId, current))
            return false;

        _observedTarget = selectedObjectId = candidate.ObjectId;
        _preserveCurrentUntilMs = now;
        return true;
    }
}
