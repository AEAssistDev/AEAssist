using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.OnlineData;

namespace AEAssist4.TargetSelector;

// 在节流与手动切换宽限期之外选优；每次最多向游戏提交一个硬目标。
[Service(typeof(ICombatFrameTargetSelector))]
internal sealed class TargetSelectorService(
    Configuration configuration,
    IMemApiTarget targets,
    IEnumerable<IDutyTargetRule> dutyRules,
    OnlineDataCenter? onlineData = null) : ICombatFrameTargetSelector
{
    private const long EvaluationIntervalMs = 150;
    private const long ManualSelectionHoldMs = 1_200;

    private readonly EnemyTargetRanker _ranker = new(dutyRules);
    private readonly Func<IReadOnlySet<uint>?>? _invincibleStatus = onlineData is null ? null : () => onlineData.InvincibleStatus;
    private HashSet<ulong> _invincibleTargets = [];
    private HashSet<ulong> _nextInvincibleTargets = [];
    private (uint TerritoryId, ulong RuntimeSessionId, ulong PlayerId)? _scope;
    private ulong? _observedTarget;
    private long _nextEvaluationAtMs;
    private long _preserveCurrentUntilMs;
    // AoE提供者是否在场。它在启用/暂停/停止/计划切换时会变，而"没有提供者"的那一帧
    // 仍然是一次评估——会把 `_nextEvaluationAtMs` 往后推 150ms。提供者刚上线的那一帧
    // 若被这段间隔压掉，首发 GCD 就用旧目标出手（机工 2870/2866 用例）。
    private (bool Available, long Epoch) _aoeProvider;
    private AoeTargetingDecision _aoeDecision;

    internal TargetSelectorService(Configuration configuration, IMemApiTarget targets, IEnumerable<IDutyTargetRule> dutyRules,
        Func<IReadOnlySet<uint>?> invincibleStatus) : this(configuration, targets, dutyRules)
        => _invincibleStatus = invincibleStatus;

    public bool TrySelectTarget(in CombatFrame frame, out ulong selectedObjectId) =>
        TrySelectTarget(frame, null, 0, out selectedObjectId, out _);

    public bool TrySelectTarget(in CombatFrame frame, IAoeTargetingProvider? aoe, long epoch, out ulong selectedObjectId,
        out AoeTargetingDecision aoeDecision)
    {
        selectedObjectId = 0;
        aoeDecision = default;
        if (configuration.TargetSelector is not { Enabled: true } settings
            || frame.Header.TerritoryId == 0
            || frame.Encounter.IsPvp != false
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
        {
            _scope = null;
            _aoeDecision = default;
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
            _aoeDecision = default;
        }
        else if (current != _observedTarget)
        {
            _observedTarget = current;
            _preserveCurrentUntilMs = current is > 0 ? now + ManualSelectionHoldMs : now;
            _nextEvaluationAtMs = now;
            _aoeDecision = default;
        }

        // 等起始圈解除后立即重新评估，期间仍记录手动选中的目标。
        if (frame.Encounter.IsDutyStarted == false)
        {
            _nextEvaluationAtMs = now;
            _aoeDecision = default;
            return false;
        }

        var canScoreAoe = aoe is not null && EnemyTargetRanker.CanScoreAoe(frame);
        var provider = (canScoreAoe, canScoreAoe ? epoch : 0);
        if (provider != _aoeProvider)
        {
            _aoeProvider = provider;
            _nextEvaluationAtMs = now;
            _aoeDecision = default;
        }

        if (settings.KeepCurrentTarget && current is > 0 && !canScoreAoe)
            return false;

        // 某个覆盖范围内的单位开始或结束无敌时，上一发的AoE评分也随之失效。
        var invincibilityChanged = RefreshInvincibleTargets(frame);
        // 副本状态变化可能在节流期内使上一帧的AoE主目标失效。
        if (!invincibilityChanged && now < _nextEvaluationAtMs
            && (!_aoeDecision.IsValid || _ranker.IsAllowedByDuty(frame, _aoeDecision.ObjectId)))
        {
            if (_aoeDecision.IsValid && TargetSelection.Admit(frame, _aoeDecision.ObjectId) == TargetAdmission.Admitted)
                aoeDecision = _aoeDecision;
            return false;
        }

        _nextEvaluationAtMs = now + EvaluationIntervalMs;
        _aoeDecision = default;
        var ranked = _ranker.Pick(frame, settings, preserveCurrent: now < _preserveCurrentUntilMs,
            out aoeDecision, canScoreAoe ? aoe : null, epoch, _invincibleTargets);
        _aoeDecision = aoeDecision;
        if (ranked is not { } candidate)
            return false;
        // 排序器只允许副本明确识别的机制目标绕过敌对标志。
        var selected = candidate is { Category: CombatEntityCategory.Hostile, IsHostile: true }
            ? targets.TrySetHostileTarget(candidate.ObjectId, candidate.DataId, current)
            : targets.TrySetMechanicTarget(candidate.ObjectId, candidate.DataId, current);
        if (!selected)
            return false;

        _observedTarget = selectedObjectId = candidate.ObjectId;
        _preserveCurrentUntilMs = now;
        return true;
    }

    private bool RefreshInvincibleTargets(in CombatFrame frame)
    {
        _nextInvincibleTargets.Clear();
        if (_invincibleStatus?.Invoke() is { } statusIds)
            foreach (ref readonly var status in frame.Statuses.Span)
                if (statusIds.Contains(status.StatusId))
                    _nextInvincibleTargets.Add(status.TargetObjectId);

        if (_invincibleTargets.SetEquals(_nextInvincibleTargets))
            return false;

        (_invincibleTargets, _nextInvincibleTargets) = (_nextInvincibleTargets, _invincibleTargets);
        return true;
    }
}
