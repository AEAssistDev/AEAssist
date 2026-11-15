using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>单体与群攻手写基线：按帧挑一发战技或能力技；确认过的动作才推进连击。</summary>
internal sealed class MachinistPolicy
{
    private const long WildfireHeatReserveMs = 20_000;

    private long _seenSequence;
    private bool _wasInCombat;
    private long _lastEpoch;
    private uint _lastCombo;
    private long _comboUntilMs;
    private ulong? _wildfireTarget;
    private long _wildfireUntilMs;

    public void Reset()
    {
        _seenSequence = 0;
        _wasInCombat = false;
        ResetFight();
    }

    public void Observe(ICombatFrame frame, long epoch)
    {
        var inCombat = frame.Encounter.InCombat == true && frame.Player.IsDead != true;
        var continuing = inCombat && _wasInCombat && _lastEpoch == epoch;
        if (!continuing)
            ResetFight();
        _wasInCombat = inCombat;
        _lastEpoch = epoch;

        var seen = _seenSequence;
        foreach (ref readonly var entry in frame.ExecutionHistory.Entries.Span)
        {
            if (entry.Sequence <= seen)
                continue;
            _seenSequence = Math.Max(_seenSequence, entry.Sequence);
            if (!continuing || entry.AttemptId.Epoch != epoch || entry.State != ExecutionHistoryState.Confirmed
                || entry.ActorObjectId != frame.Player.ObjectId)
                continue;

            var atMs = entry.EffectiveAtMs == ExecutionHistoryEntry.UnknownEffectiveAtMs
                ? entry.OccurredAtMs
                : entry.EffectiveAtMs;
            switch (entry.ActualId)
            {
                case MachinistJobFacts.SplitShot:
                case MachinistJobFacts.HeatedSplitShot:
                case MachinistJobFacts.SlugShot:
                case MachinistJobFacts.HeatedSlugShot:
                    _lastCombo = entry.ActualId;
                    _comboUntilMs = atMs + MachinistJobFacts.ComboDurationMs;
                    break;
                case MachinistJobFacts.Wildfire:
                    _wildfireTarget = entry.TargetObjectId;
                    _wildfireUntilMs = atMs + MachinistJobFacts.WildfireDurationMs;
                    break;
                case var action when EndsCombo(action):
                    ResetCombo();
                    break;
            }
        }

        // 手动群攻或未关联到 attempt 的第三段也会结束连击。动作序号事件只用来清除旧连击，不推进连击。
        if (!continuing || _lastCombo == 0)
            return;
        foreach (ref readonly var action in frame.Events.Events.Span)
        {
            if (action.ActorObjectId != frame.Player.ObjectId || action.ErrorCode != ErrorCode.None
                || action.Kind is not (CombatEventKind.RequestAccepted or CombatEventKind.ActionEffect)
                || action.ObservedAtMs < _comboUntilMs - MachinistJobFacts.ComboDurationMs || !EndsCombo(action.ActionId))
                continue;

            ResetCombo();
            break;
        }
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext context)
    {
        if (!frame.ExecutionWindow.CanSubmitGcd || !TryFight(frame, out var level))
            return ResolverResult.NoDecision;

        var aoeHits = AoeHits(frame, context);
        if (frame.JobGauge?.Machinist is { IsOverheated: true }
            && aoeHits >= MachinistJobFacts.AoeMinimumTargets && Ready(frame, MachinistActions.Crossbow)
            && (!Ready(frame, MachinistActions.HeatShot) || MachinistAoe.PreferCrossbow(frame, level, aoeHits)))
            return IntentBuild.Gcd(MachinistActions.Crossbow.Key);

        // 有热冲击或烈焰弹时优先打完过热；未解锁时继续普通战技。
        if (frame.JobGauge?.Machinist is { IsOverheated: true } && Ready(frame, MachinistActions.HeatShot))
            return IntentBuild.Gcd(MachinistActions.HeatShot.Key);

        var anchorReady = Ready(frame, MachinistActions.Anchor);
        // 空气锚的 40 秒冷却从出手才开始；全金属预备还能留一拍时，先走工具技优先级。
        if (Ready(frame, MachinistActions.FullMetal)
            && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.FullMetalMachinist) is { } remainingMs
            && remainingMs > 0)
        {
            if (aoeHits >= MachinistJobFacts.AoeMinimumTargets || !CanDeferFullMetal(frame.ExecutionWindow, remainingMs))
                return IntentBuild.Gcd(MachinistActions.FullMetal.Key);
            if ((anchorReady || HasSelfStatus(frame, MachinistJobFacts.Reassembled))
                && PickTool(frame, level, anchorReady, aoeHits) is { } burstTool)
                return IntentBuild.Gcd(burstTool.Key);
            return IntentBuild.Gcd(MachinistActions.FullMetal.Key);
        }

        if (PickTool(frame, level, anchorReady, aoeHits) is { } tool)
            return IntentBuild.Gcd(tool.Key);

        if (aoeHits >= MachinistJobFacts.AoeMinimumTargets && Ready(frame, MachinistActions.Spread))
            return IntentBuild.Gcd(MachinistActions.Spread.Key);

        var filler = Filler(frame, frame.ExecutionWindow.GcdRemainingMs ?? 0);
        return Ready(frame, filler) ? IntentBuild.Gcd(filler.Key) : ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        var window = frame.ExecutionWindow;
        if (!window.CanSubmitOgcd || window.RemainingWeaveCapacity < 1 || !TryFight(frame, out var level))
            return ResolverResult.NoDecision;

        var burst = context.ReadBool(MachinistSettings.Burst);
        var aoeHits = AoeHits(frame, context);
        var gauge = frame.JobGauge?.Machinist;
        var overheated = gauge is { IsOverheated: true };
        var freeHeat = HasSelfStatus(frame, MachinistJobFacts.Hypercharged);
        var fullMetal = HasSelfStatus(frame, MachinistJobFacts.FullMetalMachinist);
        var fillerHeat = aoeHits >= MachinistJobFacts.AoeMinimumTargets && level >= MachinistJobFacts.ScattergunLevel
            ? MachinistJobFacts.ScattergunHeat : MachinistJobFacts.ComboHeat;
        var highHeat = gauge is { } currentGauge && currentGauge.Heat >= MachinistJobFacts.GaugeMax - fillerHeat;
        var canHeat = gauge is { IsOverheated: false } heat && (freeHeat || heat.Heat >= MachinistJobFacts.HeatCost)
            && Ready(frame, MachinistActions.Hypercharge);
        var target = frame.CurrentTarget.ObjectId!.Value;
        var wildfireUp = (_wildfireTarget == target && _wildfireUntilMs > frame.Header.SampledAtMs)
            || FrameQuery.OwnedStatusRemaining(frame, target, MachinistJobFacts.WildfireStatus) > 0;
        var wildfire = FrameQuery.Action(frame, MachinistActions.Wildfire.Key);
        var wildfireReady = burst && Ready(wildfire, MachinistActions.Wildfire);
        // 野火快转好时，付费超荷若会花掉下轮需要的 50 热量，就把它留给野火。
        var reserveHeat = burst && !freeHeat && gauge is { Heat: < 2 * MachinistJobFacts.HeatCost }
            && wildfire is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: MachinistJobFacts.Wildfire,
                CooldownRemainingMs: > 0 and <= WildfireHeatReserveMs };
        var nextGcdMs = window.GcdRemainingMs ?? MachinistJobFacts.BaseGcdMs;
        var hasToolNext = aoeHits >= MachinistJobFacts.AoeMinimumTargets
            ? PickAoeTool(frame, level, aoeHits, nextGcdMs) is not null
            : ToolReadyBy(frame, nextGcdMs);
        var reassembled = HasSelfStatus(frame, MachinistJobFacts.Reassembled);

        if (burst && gauge is { IsOverheated: false } && !freeHeat && !fullMetal && Ready(frame, MachinistActions.Barrel))
            return Self(MachinistActions.Barrel);

        // 先给野火上状态，再开超荷。留足时间让五次烈焰弹和下一发战技命中同一个目标。
        var pairsThisGcd = window.RemainingWeaveCapacity >= 2;
        if (canHeat && wildfireReady && !wildfireUp && !fullMetal && !reassembled
            && (pairsThisGcd || window.SecondHalfOpen))
            return IntentBuild.Ogcd(MachinistActions.Wildfire.Key);
        if (canHeat && (wildfireUp || !wildfireReady && !reserveHeat && !fullMetal && !reassembled
            && (highHeat || !hasToolNext)))
            return Self(MachinistActions.Hypercharge);

        if (gauge is { IsRobotActive: false } robot && Ready(frame, MachinistActions.Robot)
            && (robot.Battery >= MachinistJobFacts.GaugeMax - MachinistJobFacts.ToolBattery
                || (robot.Battery >= MachinistJobFacts.RobotMinimumBattery && wildfireUp)))
            return Self(MachinistActions.Robot);

        if (burst && !overheated && !reassembled && Ready(frame, MachinistActions.Reassemble)
            && (aoeHits < MachinistJobFacts.AoeMinimumTargets || !fullMetal)
            && ReassembleTargetReady(frame, level, nextGcdMs, hasToolNext, aoeHits))
            return Self(MachinistActions.Reassemble);

        var first = FrameQuery.Action(frame, MachinistActions.Gauss.Key);
        var second = FrameQuery.Action(frame, MachinistActions.Ricochet.Key);
        var firstReady = Ready(first, MachinistActions.Gauss);
        var secondReady = Ready(second, MachinistActions.Ricochet);
        if (firstReady && (!secondReady || CompareCharge(first!.Value, second!.Value) >= 0))
            return IntentBuild.Ogcd(MachinistActions.Gauss.Key);
        return secondReady ? IntentBuild.Ogcd(MachinistActions.Ricochet.Key) : ResolverResult.NoDecision;
    }

    private void ResetFight()
    {
        ResetCombo();
        _wildfireTarget = null;
        _wildfireUntilMs = 0;
    }

    private static bool EndsCombo(uint action) => action is MachinistJobFacts.CleanShot or MachinistJobFacts.HeatedCleanShot
        or MachinistJobFacts.SpreadShot or MachinistJobFacts.Scattergun;

    private void ResetCombo()
    {
        _lastCombo = 0;
        _comboUntilMs = 0;
    }

    private ActionCatalogEntry Filler(ICombatFrame frame, long gcdRemainingMs)
    {
        var gcdAt = frame.Header.SampledAtMs + Math.Max(0, gcdRemainingMs);
        var combo = gcdAt < _comboUntilMs ? _lastCombo : 0;
        return combo switch
        {
            MachinistJobFacts.SplitShot or MachinistJobFacts.HeatedSplitShot
                when Unlocked(frame, MachinistActions.Slug) => MachinistActions.Slug,
            MachinistJobFacts.SlugShot or MachinistJobFacts.HeatedSlugShot
                when Unlocked(frame, MachinistActions.Clean) => MachinistActions.Clean,
            _ => MachinistActions.Split,
        };
    }

    private static bool TryFight(ICombatFrame frame, out byte? level)
    {
        var encounter = frame.Encounter;
        level = encounter.IsLevelSynced == true ? encounter.SyncedLevel : frame.Player.Level;
        if (level is not (>= MachinistJobFacts.MinLevel and <= MachinistJobFacts.MaxLevel)
            || frame.Player.JobId != JobId.Machinist || encounter.IsPvp == true || encounter.InCombat != true
            || frame.Player.IsDead == true
            || !FrameQuery.TryCurrentEntity(frame, out var target)
            || target is not { IsHostile: true, IsTargetable: true, IsDead: false })
            return false;

        var player = frame.Player;
        if (FrameQuery.HitboxDistanceYalms(in player, in target) is > MachinistJobFacts.WeaponRangeYalms)
            return false;

        return true;
    }

    private static bool CanDeferFullMetal(in ExecutionWindow window, long remainingMs)
    {
        // 上一拍可能是烈焰弹的短 GCD；工具技之后仍按常规复唱预留时间。
        var gcdMs = Math.Max(MachinistJobFacts.BaseGcdMs, window.GcdDurationMs ?? 0);
        return remainingMs > (window.GcdRemainingMs ?? 0) + gcdMs
            + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
    }

    private static int AoeHits(ICombatFrame frame, IResolverContext context)
        => context.ReadBool(MachinistSettings.Aoe) && Unlocked(frame, MachinistActions.Spread)
            ? MachinistAoe.ConeHits(frame) : 0;

    private static ActionCatalogEntry? PickTool(ICombatFrame frame, byte? level, bool anchorReady, int aoeHits)
    {
        if (aoeHits >= MachinistJobFacts.AoeMinimumTargets)
            return PickAoeTool(frame, level, aoeHits);

        var drillReady = Ready(frame, MachinistActions.Drill);
        // 热弹的威力低于钻头；升级为空气锚以后回到原有工具优先级。
        if (drillReady && (level < MachinistJobFacts.AirAnchorLevel
            || FrameQuery.Action(frame, MachinistActions.Drill.Key)?.CurrentCharges >= 2))
            return MachinistActions.Drill;
        if (anchorReady)
            return MachinistActions.Anchor;
        if (Ready(frame, MachinistActions.Excavator) && HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady))
            return MachinistActions.Excavator;
        if (Ready(frame, MachinistActions.ChainSaw))
            return MachinistActions.ChainSaw;
        return drillReady ? MachinistActions.Drill : null;
    }

    private static ActionCatalogEntry? PickAoeTool(ICombatFrame frame, byte? level, int hits, long? deadlineMs = null)
    {
        bool Available(ActionCatalogEntry entry) => deadlineMs is { } deadline
            ? ReadyBy(frame, entry, deadline) : Ready(frame, entry);

        if (HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady) && Available(MachinistActions.Excavator))
            return MachinistActions.Excavator;
        if (Available(MachinistActions.ChainSaw))
            return MachinistActions.ChainSaw;

        var reassembled = HasSelfStatus(frame, MachinistJobFacts.Reassembled);
        if (!reassembled && MachinistAoe.NeedsBioblaster(frame, deadlineMs ?? 0) && Available(MachinistActions.Bioblaster))
            return MachinistActions.Bioblaster;

        // 空气锚提供 20 电能并开启下一轮 40 秒复唱，群攻也排在填充之前。
        if (Available(MachinistActions.Anchor)
            && FrameQuery.Action(frame, MachinistActions.Anchor.Key)?.ResolvedId == MachinistJobFacts.AirAnchor)
            return MachinistActions.Anchor;

        var fillerPotency = hits * (level >= MachinistJobFacts.ScattergunLevel
            ? MachinistJobFacts.ScattergunPotency : MachinistJobFacts.SpreadPotency);
        // 毒菌仍在跳时保留共享充能，避免钻头把下一轮毒菌的充能花掉。
        // 已有整备时用其他工具或范围填充消耗，不借用毒菌的共享充能。
        return !Unlocked(frame, MachinistActions.Bioblaster)
            && MachinistJobFacts.ToolPotency >= fillerPotency && Available(MachinistActions.Drill)
                ? MachinistActions.Drill : null;
    }

    private bool ReassembleTargetReady(ICombatFrame frame, byte? level, long deadlineMs, bool hasToolNext, int aoeHits)
    {
        if (aoeHits >= MachinistJobFacts.AoeMinimumTargets)
        {
            var nextTool = PickAoeTool(frame, level, aoeHits, deadlineMs);
            return nextTool != MachinistActions.Bioblaster
                && (nextTool is not null || ReadyBy(frame, MachinistActions.Spread, deadlineMs));
        }

        if (level < MachinistJobFacts.AirAnchorLevel && Unlocked(frame, MachinistActions.Drill))
            return ReadyBy(frame, MachinistActions.Drill, deadlineMs);

        return hasToolNext || level < MachinistJobFacts.AirAnchorLevel
            && Filler(frame, deadlineMs) == MachinistActions.Clean;
    }

    private static bool ToolReadyBy(ICombatFrame frame, long deadlineMs)
        => ReadyBy(frame, MachinistActions.Drill, deadlineMs)
        || ReadyBy(frame, MachinistActions.Anchor, deadlineMs)
        || (HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady) && ReadyBy(frame, MachinistActions.Excavator, deadlineMs))
        || ReadyBy(frame, MachinistActions.ChainSaw, deadlineMs);

    private static bool ReadyBy(ICombatFrame frame, ActionCatalogEntry entry, long deadlineMs)
        => FrameQuery.Action(frame, entry.Key) is
            { Availability: Availability.Available, IsUnlocked: true, ResolvedId: { } actual, CooldownRemainingMs: { } wait }
            && MachinistActions.Accepts(entry, actual) && wait <= deadlineMs;

    private static bool Unlocked(ICombatFrame frame, ActionCatalogEntry entry)
        => FrameQuery.Action(frame, entry.Key) is
            { Availability: Availability.Available, IsUnlocked: true, ResolvedId: { } actual }
            && MachinistActions.Accepts(entry, actual);

    private static bool Ready(ICombatFrame frame, ActionCatalogEntry entry)
        => Ready(FrameQuery.Action(frame, entry.Key), entry);

    private static bool Ready(ActionStateSnapshot? state, ActionCatalogEntry entry)
        => state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: { } actual }
            && MachinistActions.Accepts(entry, actual);

    private static int CompareCharge(in ActionStateSnapshot a, in ActionStateSnapshot b)
    {
        var charge = (a.CurrentCharges ?? 0).CompareTo(b.CurrentCharges ?? 0);
        return charge != 0 ? charge : (b.NextChargeRemainingMs ?? long.MaxValue).CompareTo(a.NextChargeRemainingMs ?? long.MaxValue);
    }

    private static bool HasSelfStatus(ICombatFrame frame, uint status)
        => FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) > 0;

    private static ResolverResult Self(ActionCatalogEntry entry)
        => IntentBuild.Ogcd(entry.Key, target: ActionTarget.Self);
}
