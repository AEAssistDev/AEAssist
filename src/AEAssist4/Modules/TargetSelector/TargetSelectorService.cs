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
    // 群攻提供者是否在场。它在启用/暂停/停止/计划切换时会变，而"没有提供者"的那一帧
    // 仍然是一次评估——会把 `_nextEvaluationAtMs` 往后推 150ms。提供者刚上线的那一帧
    // 若被这段间隔压掉，首发 GCD 就用旧目标出手（机工 2870/2866 用例）。
    private bool _hadAoeProvider;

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

        // 提供者可用性变了就当场重评：可选目标面刚变过，上一次（没有群攻建议的）评估不算数。
        if ((aoe is not null) != _hadAoeProvider)
        {
            _hadAoeProvider = aoe is not null;
            _nextEvaluationAtMs = now;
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
