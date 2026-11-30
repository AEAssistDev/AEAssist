using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using ActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;

namespace AEAssist4.Framework.Automation;

// 副本技能的候选选择与提交复核。由战斗调度器调用，沿用同一条游戏动作提交链。
internal sealed class DutyActionAutomation(Configuration configuration, IMemApiAction actions, IMemApiData? data)
{
    public const string KeyPrefix = "host.duty-action.";
    private const string Source = "host.duty-action";
    private const ulong NoTarget = 0xE000_0000;
    private const long RetryDelayMs = 1500;

    private readonly OccultCrescentActionRules _occultCrescent = new(actions, data);
    private readonly Dictionary<uint, long> _retryAt = new();

    public static bool OwnsKey(ActionCatalogKey key) => key.Value?.StartsWith(KeyPrefix, StringComparison.Ordinal) == true;

    public void Reset() => _retryAt.Clear();

    public void NoteFailure(uint actionId, long nowMs) => _retryAt[actionId] = nowMs + RetryDelayMs;

    public DutyActionChoice? Select(in CombatFrame frame, bool gcdOpen, bool ogcdOpen, float gcdRemainingMs, Func<uint, bool> pending)
    {
        if ((!gcdOpen && !ogcdOpen) || frame.Player.IsDead != false || frame.Encounter.CountdownRemainingMs is >= 0
            || configuration.DutyActions is not { OccultCrescentEnabled: true, EnabledOccultCrescentActions: { Count: > 0 } enabled }
            || !OccultCrescentActionRules.InOccultCrescent(frame.Header.TerritoryId)
            || actions.ReadActionQueue() is { ActionId: > 0 })
            return null;

        var active = _occultCrescent.ReadActions(frame);
        DutyActionChoice? best = null;
        var bestPriority = int.MinValue;
        for (var index = 0; index < PhantomActionSlots.Count; index++)
        {
            var id = active[index];
            if (!enabled.Contains(id) || !OccultCrescentCatalog.Actions.TryGetValue(id, out var rule)
                || (rule.IsGcd ? !gcdOpen : !ogcdOpen) || pending(id)
                || _retryAt.TryGetValue(id, out var retryAt) && frame.Header.SampledAtMs < retryAt
                || rule.MinimumIntervalMs > 0 && FrameQuery.RecentlyUsedAction(frame, rule.Key, rule.MinimumIntervalMs))
                continue;

            var priority = OccultCrescentActionRules.Priority(frame, rule);
            if (priority <= bestPriority)
                continue;
            if (rule.IsGcd && frame.Player.Combo is { LastActionId: > 0, RemainingMs: > 0 }
                && rule.Trigger is PhantomTrigger.Attack or PhantomTrigger.HpCostAttack or PhantomTrigger.GroundDamage)
                continue;
            if (_occultCrescent.SelectTarget(frame, rule, enabled) is not { } proposed)
                continue;
            var castTime = actions.GetCastTimeMs(id);
            if (castTime > 0 && frame.Player.IsMoving != false)
                continue;

            var target = proposed.Kind == ResolvedActionTargetKind.ObjectId ? proposed.ObjectId : NoTarget;
            var waitForGround = proposed.Kind == ResolvedActionTargetKind.Location && rule.IsGcd && gcdRemainingMs > 0;
            if (waitForGround
                ? !actions.CanQueueGcd(id, actions.GetCooldownMs(id))
                : !CanSubmit(rule, proposed))
                continue;

            var intentTarget = proposed.Kind == ResolvedActionTargetKind.Location ? ActionTarget.ForLocation(proposed.Location)
                : target == frame.Player.ObjectId ? ActionTarget.Self : ActionTarget.ForObjectId(target);
            var intent = new ActionIntent(rule.Key, rule.IsGcd ? ActionKind.Gcd : ActionKind.Ogcd,
                rule.IsGcd ? ActionLane.Gcd : ActionLane.Ogcd, intentTarget, Source: Source);
            best = new(intent, id, castTime, proposed, waitForGround);
            bestPriority = priority;
        }
        return best;
    }

    public ErrorCode Validate(in CombatFrame frame, ActionCatalogKey key, uint id, ResolvedActionTarget target,
        ICombatFrameSnapshotSource source)
    {
        if (!OccultCrescentCatalog.Actions.TryGetValue(id, out var rule) || key != rule.Key
            || !OccultCrescentActionRules.InOccultCrescent(frame.Header.TerritoryId)
            || configuration.DutyActions is not { OccultCrescentEnabled: true, EnabledOccultCrescentActions: { } enabled }
            || !enabled.Contains(id))
            return ErrorCode.ActionUnavailable;
        var active = _occultCrescent.ReadActions(frame);
        ReadOnlySpan<uint> activeIds = active;
        if (!activeIds.Contains(id))
            return ErrorCode.ActionUnavailable;
        // 对象形态复用框架帧来源复查身份、存活情况和射程，坐标形态由游戏校验落点。
        if (target.Kind == ResolvedActionTargetKind.ObjectId
            && (!source.TryReadLiveEntity(target.ObjectId, out var live) || live.IsTargetable != true
                || live.IsDead != rule.TargetsDead || live.DataId != target.FrozenDataId
                || rule.TargetsDead && !ActionTargetResolver.IsDeadPartyMember(frame, live)))
            return ErrorCode.TargetUnavailable;
        return CanSubmit(rule, target) ? ErrorCode.None : ErrorCode.ActionUnavailable;
    }

    private bool CanSubmit(PhantomAction rule, in ResolvedActionTarget target)
    {
        var ground = target.Kind == ResolvedActionTargetKind.Location;
        var targetId = ground ? NoTarget : target.ObjectId;
        return actions.CheckActionRange(rule.Id, target) == ActionRangeCheck.Ok
            && (actions.IsReadyOnTarget(rule.Id, targetId)
                || (!ground && rule.IsGcd && actions.CanQueueGcd(rule.Id, actions.GetCooldownMs(rule.Id), targetId)));
    }
}
