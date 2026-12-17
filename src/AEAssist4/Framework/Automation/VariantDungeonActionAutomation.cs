using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using ActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;

namespace AEAssist4.Framework.Automation;

// 特殊迷宫探索（V&C Dungeon）的多变技能选择。只处理当前显示在副本动作槽里的技能，
// 可用性、射程与复唱仍由游戏原生检查回答。
internal sealed class VariantDungeonActionAutomation(Configuration configuration, IMemApiAction actions, IMemApiDuty? duty)
{
    private const string Source = "host.duty-action";
    private const long RetryDelayMs = 1500;
    private const int CureHpThreshold = 70;
    private const int RampartHpThreshold = 70;
    private const float UltimatumRadiusYalms = 5;
    private const int UltimatumMinimumTargets = 2;
    private const uint RaisePendingStatus = 148;
    private const uint RaisePendingStatusAlt = 4263;

    private readonly Dictionary<uint, long> _retryAt = new();

    public bool InDungeon => duty?.InVariantCriterionDungeon() == true;

    public void Reset() => _retryAt.Clear();

    public void NoteFailure(uint actionId, long nowMs) => _retryAt[actionId] = nowMs + RetryDelayMs;

    public DutyActionChoice? Select(in CombatFrame frame, bool gcdOpen, bool ogcdOpen, float gcdRemainingMs,
        Func<uint, bool> pending, CastSubmissionGate castGate)
    {
        if (!InDungeon || (!gcdOpen && !ogcdOpen) || frame.Player.IsDead != false || frame.Player.InCombat != true
            || frame.Encounter.CountdownRemainingMs is >= 0
            || configuration.DutyActions is not { AutoUseVariantActions: true } settings
            || actions.ReadActionQueue() is { ActionId: > 0 })
            return null;

        var active = actions.ReadPhantomActions();
        var hasBest = false;
        var best = default(VariantActionInfo);
        var bestTarget = default(ResolvedActionTarget);
        var bestCastTimeMs = 0L;
        var bestPriority = int.MinValue;

        for (var index = 0; index < PhantomActionSlots.Count; index++)
        {
            var rawId = active[index];
            if (rawId == 0)
                continue;

            var actionId = actions.CheckActionChange(rawId);
            if (!VariantActionCatalog.TryGet(actionId, out var rule))
            {
                actionId = rawId;
                if (!VariantActionCatalog.TryGet(actionId, out rule))
                    continue;
            }

            if (!settings.IsVariantActionEnabled(rule.SettingsId) || pending(actionId)
                || _retryAt.TryGetValue(actionId, out var retryAt) && frame.Header.SampledAtMs < retryAt
                || (rule.IsGcd ? !gcdOpen : !ogcdOpen))
                continue;

            if (rule.MinimumIntervalMs > 0
                && FrameQuery.RecentlyUsedAction(frame, rule.Key, rule.MinimumIntervalMs))
                continue;

            var castTimeMs = actions.GetCastTimeMs(actionId);
            if (castTimeMs > 0 && frame.Player.IsMoving != false)
                continue;

            var selected = SelectTarget(frame, rule, actionId);
            if (selected is not { } target)
                continue;

            var kind = rule.IsGcd ? ActionKind.Gcd : ActionKind.Ogcd;
            if (castGate.Blocks(kind, castTimeMs, rule.Key, actionId) || !CanSubmit(rule, actionId, target))
                continue;

            var priority = PriorityOf(rule.Kind);
            if (hasBest && priority <= bestPriority)
                continue;

            hasBest = true;
            best = rule;
            bestTarget = target;
            bestCastTimeMs = castTimeMs;
            bestPriority = priority;
        }

        if (!hasBest)
            return null;

        var intent = new ActionIntent(
            best.Key,
            best.IsGcd ? ActionKind.Gcd : ActionKind.Ogcd,
            best.IsGcd ? ActionLane.Gcd : ActionLane.Ogcd,
            bestTarget.ObjectId == frame.Player.ObjectId ? ActionTarget.Self : ActionTarget.ForObjectId(bestTarget.ObjectId),
            Source: Source);
        return new DutyActionChoice(intent, best.ActionId, bestCastTimeMs, bestTarget);
    }

    public ErrorCode Validate(in CombatFrame frame, ActionCatalogKey key, uint id, ResolvedActionTarget target,
        ICombatFrameSnapshotSource source)
    {
        if (!InDungeon || configuration.DutyActions is not { AutoUseVariantActions: true } settings
            || !VariantActionCatalog.TryGet(id, out var rule) || key != rule.Key
            || !settings.IsVariantActionEnabled(rule.SettingsId))
            return ErrorCode.ActionUnavailable;

        if (!IsActiveInSlots(id))
            return ErrorCode.ActionUnavailable;

        if (target.Kind != ResolvedActionTargetKind.ObjectId
            || !source.TryReadLiveEntity(target.ObjectId, out var live) || live.IsTargetable != true
            || live.IsDead != rule.TargetsDead || live.DataId != target.FrozenDataId)
            return ErrorCode.TargetUnavailable;

        if (rule.TargetsDead && !ActionTargetResolver.IsDeadPartyMember(frame, live))
            return ErrorCode.TargetUnavailable;
        if (rule.Kind is VariantActionKind.Rampart or VariantActionKind.Ultimatum
            && live.ObjectId != frame.Player.ObjectId)
            return ErrorCode.TargetUnavailable;
        if (rule.Kind == VariantActionKind.Cure
            && live.ObjectId != frame.Player.ObjectId && live.Category != CombatEntityCategory.PartyMember)
            return ErrorCode.TargetUnavailable;
        if (rule.Kind is VariantActionKind.SpiritDart or VariantActionKind.EagleEyeShot && live.IsHostile != true)
            return ErrorCode.TargetUnavailable;

        return CanSubmit(rule, id, target) ? ErrorCode.None : ErrorCode.ActionUnavailable;
    }

    private ResolvedActionTarget? SelectTarget(in CombatFrame frame, VariantActionInfo rule, uint actionId)
    {
        if (!TargetSelection.TryFindEntity(frame, frame.Player.ObjectId, out var self))
            return null;

        return rule.Kind switch
        {
            VariantActionKind.Cure => SelectAlly(frame, actionId, self, dead: false, CureHpThreshold),
            VariantActionKind.Raise or VariantActionKind.RaiseIi => SelectAlly(frame, actionId, self, dead: true, hpThreshold: null),
            VariantActionKind.Rampart => FrameQuery.HpPercent(frame.Player) is { } hp && hp <= RampartHpThreshold
                ? Lock(frame, actionId, self)
                : null,
            VariantActionKind.Ultimatum => CountEngagedNearby(frame, UltimatumRadiusYalms) >= UltimatumMinimumTargets
                ? Lock(frame, actionId, self)
                : null,
            VariantActionKind.SpiritDart or VariantActionKind.EagleEyeShot => SelectCurrentEnemy(frame, actionId),
            _ => null
        };
    }

    private ResolvedActionTarget? SelectAlly(in CombatFrame frame, uint actionId, in EntitySnapshot self, bool dead,
        int? hpThreshold)
    {
        var best = default(ResolvedActionTarget);
        var hasBest = false;
        var bestScore = int.MaxValue;

        foreach (ref readonly var entity in frame.Entities.Span)
        {
            var isSelf = entity.ObjectId == self.ObjectId;
            if (entity.IsTargetable != true || entity.IsDead != dead
                || !isSelf && entity.Category != CombatEntityCategory.PartyMember
                || isSelf && dead)
                continue;

            int score;
            if (dead)
            {
                if (HasStatus(frame, entity.ObjectId, RaisePendingStatus)
                    || HasStatus(frame, entity.ObjectId, RaisePendingStatusAlt))
                    continue;
                score = entity.Role switch
                {
                    JobRole.Healer => 0,
                    JobRole.Tank => 1,
                    _ => 2
                };
            }
            else
            {
                var percent = isSelf ? FrameQuery.HpPercent(frame.Player) : FrameQuery.HpPercent(entity);
                if (percent is not { } hp || hp > hpThreshold)
                    continue;
                score = hp;
            }

            if (hasBest && score >= bestScore)
                continue;

            if (Lock(frame, actionId, entity) is not { } frozen)
                continue;

            hasBest = true;
            bestScore = score;
            best = frozen;
        }

        return hasBest ? best : null;
    }

    private ResolvedActionTarget? SelectCurrentEnemy(in CombatFrame frame, uint actionId)
    {
        if (frame.CurrentTarget.ObjectId is not { } targetId
            || !TargetSelection.TryFindEntity(frame, targetId, out var target)
            || target is not { IsHostile: true, IsTargetable: true, IsDead: false, InCombat: true })
            return null;

        return Lock(frame, actionId, target);
    }

    private ResolvedActionTarget? Lock(in CombatFrame frame, uint actionId, in EntitySnapshot entity)
    {
        if (entity.ObjectId == 0 || entity.IsTargetable != true)
            return null;

        var frozen = ActionTargetResolver.FreezeEntity(entity);
        return actions.CheckActionRange(actionId, frozen) == ActionRangeCheck.Ok ? frozen : null;
    }

    private int CountEngagedNearby(in CombatFrame frame, float radius)
    {
        var count = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity is { Category: CombatEntityCategory.Hostile, IsHostile: true, IsDead: false, InCombat: true }
                && FrameQuery.HitboxDistanceYalms(frame.Player, entity) is { } distance && distance <= radius)
                count++;
        }
        return count;
    }

    private bool CanSubmit(VariantActionInfo rule, uint actionId, ResolvedActionTarget target) =>
        actions.CheckActionRange(actionId, target) == ActionRangeCheck.Ok
        && (actions.IsReadyOnTarget(actionId, target.ObjectId)
            || rule.IsGcd && actions.CanQueueGcd(actionId, actions.GetCooldownMs(actionId), target.ObjectId));

    private bool IsActiveInSlots(uint id)
    {
        var active = actions.ReadPhantomActions();
        for (var index = 0; index < PhantomActionSlots.Count; index++)
        {
            var rawId = active[index];
            if (rawId == 0)
                continue;
            var actionId = actions.CheckActionChange(rawId);
            if (actionId == id
                || !VariantActionCatalog.TryGet(actionId, out _) && rawId == id)
                return true;
        }
        return false;
    }

    private static bool HasStatus(in CombatFrame frame, ulong objectId, uint statusId)
        => statusId != 0 && FrameQuery.Status(frame, objectId, statusId) is { } value
            && (value.RemainingMs is not { } remaining || remaining > 0);

    private static int PriorityOf(VariantActionKind kind) => kind switch
    {
        VariantActionKind.Raise or VariantActionKind.RaiseIi => 100,
        VariantActionKind.Cure => 90,
        VariantActionKind.Rampart => 80,
        VariantActionKind.Ultimatum => 60,
        VariantActionKind.SpiritDart => 50,
        VariantActionKind.EagleEyeShot => 40,
        _ => 0
    };
}
