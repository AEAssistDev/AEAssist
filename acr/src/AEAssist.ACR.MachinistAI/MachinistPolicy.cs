using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>单体与群攻手写基线：按帧挑一发战技或能力技；确认过的动作才推进连击。</summary>
internal sealed class MachinistPolicy
{
    private const long WildfireHeatReserveMs = 20_000;
    private const long HeatSequenceMs = MachinistJobFacts.OverheatStacks * MachinistJobFacts.BlazingGcdMs;

    private long _seenSequence;
    private long? _lastEpoch;
    private uint _lastCombo;
    private long _comboUntilMs;
    private ulong? _wildfireTarget;
    private long _wildfireUntilMs;
    private long _countdownReassembleHoldUntilMs;

    public void Reset()
    {
        _seenSequence = 0;
        _lastEpoch = null;
        ResetExecutionMemory();
    }

    public void Observe(ICombatFrame frame, long epoch)
    {
        // 是否开打由框架裁决；这里只按执行会话隔离记忆，确认事件和有效期决定连击如何推进。
        if (_lastEpoch != epoch)
        {
            _seenSequence = 0;
            ResetExecutionMemory();
            _lastEpoch = epoch;
        }

        var seen = _seenSequence;
        foreach (ref readonly var entry in frame.ExecutionHistory.Entries.Span)
        {
            if (entry.Sequence <= seen)
                continue;
            _seenSequence = Math.Max(_seenSequence, entry.Sequence);
            if (entry.AttemptId.Epoch != epoch || entry.State != ExecutionHistoryState.Confirmed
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
        if (_lastCombo == 0)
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

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext context)
    {
        if (frame.ExecutionWindow.PrePullOpenMs is > 0
            || !frame.ExecutionWindow.CanSubmitGcd || !TryReadAttackContext(frame, out var level))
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
        var nextGcdMs = frame.ExecutionWindow.GcdRemainingMs ?? 0;
        var filler = Filler(frame, nextGcdMs);
        var refreshCombo = aoeHits < MachinistJobFacts.AoeMinimumTargets
            && !HasSelfStatus(frame, MachinistJobFacts.Reassembled)
            && ComboExpiresBy(frame, nextGcdMs + NormalGcdMs(frame));
        // 全金属预备允许先开空气锚／飞锯的复唱，满层钻头也先消耗；最后一层留作野火第六发。
        if (Ready(frame, MachinistActions.FullMetal)
            && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.FullMetalMachinist) is { } remainingMs
            && remainingMs > 0)
        {
            if (aoeHits >= MachinistJobFacts.AoeMinimumTargets || !CanDeferFullMetal(frame.ExecutionWindow, remainingMs))
                return IntentBuild.Gcd(MachinistActions.FullMetal.Key);
            if (refreshCombo && Ready(frame, filler))
                return IntentBuild.Gcd(filler.Key);
            if (PickTool(frame, level, anchorReady, aoeHits) is { } burstTool
                && (burstTool != MachinistActions.Drill || HasSelfStatus(frame, MachinistJobFacts.Reassembled)
                    || FrameQuery.Action(frame, MachinistActions.Drill.Key)?.CurrentCharges >= 2))
                return IntentBuild.Gcd(burstTool.Key);
            return IntentBuild.Gcd(MachinistActions.FullMetal.Key);
        }

        if (refreshCombo && Ready(frame, filler))
            return IntentBuild.Gcd(filler.Key);

        if (PickTool(frame, level, anchorReady, aoeHits) is { } tool)
            return IntentBuild.Gcd(tool.Key);

        if (aoeHits >= MachinistJobFacts.AoeMinimumTargets && Ready(frame, MachinistActions.Spread))
            return IntentBuild.Gcd(MachinistActions.Spread.Key);

        return Ready(frame, filler) ? IntentBuild.Gcd(filler.Key) : ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        var window = frame.ExecutionWindow;
        if (window.PrePullOpenMs is > 0
            || !window.CanSubmitOgcd || window.RemainingWeaveCapacity < 1 || !TryReadAttackContext(frame, out var level))
            return ResolverResult.NoDecision;

        var burst = context.ReadBool(MachinistSettings.Burst);
        var aoeHits = AoeHits(frame, context);
        var gauge = frame.JobGauge?.Machinist;
        var overheated = gauge is { IsOverheated: true };
        var freeHeat = HasSelfStatus(frame, MachinistJobFacts.Hypercharged);
        var fullMetal = HasSelfStatus(frame, MachinistJobFacts.FullMetalMachinist);
        var canHeat = gauge is { IsOverheated: false } heat && (freeHeat || heat.Heat >= MachinistJobFacts.HeatCost)
            && Ready(frame, MachinistActions.Hypercharge);
        var target = frame.CurrentTarget.ObjectId!.Value;
        var wildfireUp = (_wildfireTarget == target && _wildfireUntilMs > frame.Header.SampledAtMs)
            || FrameQuery.OwnedStatusRemaining(frame, target, MachinistJobFacts.WildfireStatus) > 0;
        var wildfire = FrameQuery.Action(frame, MachinistActions.Wildfire.Key);
        var wildfireReady = burst && Ready(wildfire, MachinistActions.Wildfire);
        var wildfireSoon = wildfire is { Availability: Availability.Available, IsUnlocked: true,
            ResolvedId: MachinistJobFacts.Wildfire, CooldownRemainingMs: > 0 and <= WildfireHeatReserveMs };
        // 野火快转好时，付费超荷若会花掉下轮需要的 50 热量，就把它留给野火。
        var reserveHeat = burst && !freeHeat && gauge is { Heat: < 2 * MachinistJobFacts.HeatCost }
            && wildfireSoon;
        var poolForWildfire = burst && !overheated && !wildfireUp && !freeHeat && !fullMetal && wildfireSoon;
        var nextGcdMs = window.GcdRemainingMs ?? MachinistJobFacts.BaseGcdMs;
        var hasToolNext = aoeHits >= MachinistJobFacts.AoeMinimumTargets
            ? PickAoeTool(frame, level, aoeHits, nextGcdMs) is not null
            : ToolReadyBy(frame, nextGcdMs);
        // 五发短 GCD 会占满 7.5 秒；从下一发战技开始计算，不能只看当前插槽前的工具状态。
        var heatDeadlineMs = nextGcdMs + HeatSequenceMs
            + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
        var hasToolDuringHeat = Unlocked(frame, MachinistActions.HeatShot)
            && (aoeHits >= MachinistJobFacts.AoeMinimumTargets
                ? PickAoeTool(frame, level, aoeHits, heatDeadlineMs) is not null
                : ToolReadyBy(frame, heatDeadlineMs));
        // 野火可把一层钻头留作第六发，但不能把空气锚、飞锯和掘地预备压到过热之后。
        var hasFixedToolDuringHeat = ReadyBy(frame, MachinistActions.Anchor, heatDeadlineMs)
                && (aoeHits < MachinistJobFacts.AoeMinimumTargets
                    || FrameQuery.Action(frame, MachinistActions.Anchor.Key)?.ResolvedId == MachinistJobFacts.AirAnchor)
            || ReadyBy(frame, MachinistActions.ChainSaw, heatDeadlineMs)
            || HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady) && ReadyBy(frame, MachinistActions.Excavator, heatDeadlineMs);
        var comboDuringHeat = aoeHits < MachinistJobFacts.AoeMinimumTargets && ComboExpiresBy(frame, heatDeadlineMs);
        var reassembled = HasSelfStatus(frame, MachinistJobFacts.Reassembled);
        var first = FrameQuery.Action(frame, MachinistActions.Gauss.Key);
        var second = FrameQuery.Action(frame, MachinistActions.Ricochet.Key);
        var usesHeatShot = Unlocked(frame, MachinistActions.HeatShot)
            && (aoeHits < MachinistJobFacts.AoeMinimumTargets || !MachinistAoe.PreferCrossbow(frame, level, aoeHits));
        var needsChargeDrain = usesHeatShot && (Ready(first, MachinistActions.Gauss) && first?.CurrentCharges > 1
            || Ready(second, MachinistActions.Ricochet) && second?.CurrentCharges > 1);

        // 野火一经确认，下一格必须接超荷；不能让刚退场的人偶或其他能力技拆开这对插入。
        if (canHeat && wildfireUp)
            return Self(MachinistActions.Hypercharge);

        if (burst && !freeHeat && !fullMetal && Ready(frame, MachinistActions.Barrel))
            return Self(MachinistActions.Barrel);

        // 先于野火召唤，给人偶进场时间；平稳段允许电能涨到 100，只有下一发会溢出时才提前花掉。
        if (gauge is { IsRobotActive: false, Battery: >= MachinistJobFacts.RobotMinimumBattery } robot
            && Ready(frame, MachinistActions.Robot)
            && (robot.Battery == MachinistJobFacts.GaugeMax
                || robot.Battery + NextBatteryGain(frame, nextGcdMs) > MachinistJobFacts.GaugeMax
                || burst && (freeHeat || fullMetal || wildfireReady || wildfireUp)))
            return Self(MachinistActions.Robot);

        // 先给野火上状态，再开超荷。留足时间让五次烈焰弹和下一发战技命中同一个目标。
        var pairsThisGcd = window.RemainingWeaveCapacity >= 2;
        if (canHeat && wildfireReady && !wildfireUp && !fullMetal && !reassembled && !comboDuringHeat && !hasFixedToolDuringHeat
            && (pairsThisGcd || window.SecondHalfOpen))
            return IntentBuild.Ogcd(MachinistActions.Wildfire.Key);
        if (canHeat && !wildfireReady && !reserveHeat && !fullMetal && !reassembled
            && !hasToolNext && !hasToolDuringHeat && !comboDuringHeat && !needsChargeDrain)
            return Self(MachinistActions.Hypercharge);

        var reassemble = FrameQuery.Action(frame, MachinistActions.Reassemble.Key);
        var holdReassemble = poolForWildfire && reassemble is
            { CurrentCharges: 1, MaximumCharges: > 1, NextChargeRemainingMs: { } nextReassembleMs }
            && nextReassembleMs > wildfire?.CooldownRemainingMs;
        if (burst && !overheated && !reassembled && Ready(reassemble, MachinistActions.Reassemble)
            && frame.Header.SampledAtMs >= _countdownReassembleHoldUntilMs
            && (aoeHits < MachinistJobFacts.AoeMinimumTargets || !fullMetal)
            && !holdReassemble
            && ReassembleTargetReady(frame, level, nextGcdMs, hasToolNext, aoeHits))
            return Self(MachinistActions.Reassemble);

        // 临近野火保留各一层能力技，超过一层仍照常花掉，给自然复唱和过热回转留位置。
        var firstReady = Ready(first, MachinistActions.Gauss) && (!poolForWildfire || first?.CurrentCharges is not 1);
        var secondReady = Ready(second, MachinistActions.Ricochet) && (!poolForWildfire || second?.CurrentCharges is not 1);
        if (firstReady && (!secondReady || CompareCharge(first!.Value, second!.Value) >= 0))
            return IntentBuild.Ogcd(MachinistActions.Gauss.Key);
        return secondReady ? IntentBuild.Ogcd(MachinistActions.Ricochet.Key) : ResolverResult.NoDecision;
    }

    private void ResetExecutionMemory()
    {
        ResetCombo();
        _wildfireTarget = null;
        _wildfireUntilMs = 0;
        _countdownReassembleHoldUntilMs = 0;
    }

    public bool CanPreparePull(ICombatFrame frame)
        => TryReadAttackContext(frame, out _) && Unlocked(frame, MachinistActions.Reassemble)
            && frame.JobGauge?.Machinist is not { IsOverheated: true }
            && !HasSelfStatus(frame, MachinistJobFacts.FullMetalMachinist);

    public void BeginCountdownPull(ICombatFrame frame)
        => _countdownReassembleHoldUntilMs = frame.Header.SampledAtMs + 2 * NormalGcdMs(frame);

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

    private bool ComboExpiresBy(ICombatFrame frame, long deadlineMs)
        => _lastCombo != 0 && _comboUntilMs > frame.Header.SampledAtMs + (frame.ExecutionWindow.GcdRemainingMs ?? 0)
            && _comboUntilMs <= frame.Header.SampledAtMs + deadlineMs;

    private static long NormalGcdMs(ICombatFrame frame)
        => Math.Max(MachinistJobFacts.BaseGcdMs, frame.ExecutionWindow.GcdDurationMs ?? 0);

    private int NextBatteryGain(ICombatFrame frame, long deadlineMs)
    {
        if (ReadyBy(frame, MachinistActions.Anchor, deadlineMs) || ReadyBy(frame, MachinistActions.ChainSaw, deadlineMs)
            || HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady) && ReadyBy(frame, MachinistActions.Excavator, deadlineMs))
            return MachinistJobFacts.ToolBattery;
        return Filler(frame, deadlineMs) == MachinistActions.Clean ? MachinistJobFacts.ComboBattery : 0;
    }

    // 宿主已检查职业与玩家可行动状态；选招只需本包支持的等级/模式，以及当前攻击目标的事实。
    private static bool TryReadAttackContext(ICombatFrame frame, out byte? level)
    {
        var encounter = frame.Encounter;
        level = encounter.IsLevelSynced == true ? encounter.SyncedLevel : frame.Player.Level;
        if (level is not (>= MachinistJobFacts.MinLevel and <= MachinistJobFacts.MaxLevel)
            || encounter.IsPvp == true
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

    private static int AoeHits(ICombatFrame frame, ICallbackContext context)
        => context.ReadBool(MachinistSettings.Aoe) && Unlocked(frame, MachinistActions.Spread)
            ? MachinistAoe.ConeHits(frame) : 0;

    private static ActionCatalogEntry? PickTool(ICombatFrame frame, byte? level, bool anchorReady, int aoeHits)
    {
        if (aoeHits >= MachinistJobFacts.AoeMinimumTargets)
            return PickAoeTool(frame, level, aoeHits);

        var drillReady = Ready(frame, MachinistActions.Drill);
        // 空气锚先开启 40 秒复唱并获取电能；未升级的热弹仍排在钻头之后。
        if (anchorReady && level >= MachinistJobFacts.AirAnchorLevel)
            return MachinistActions.Anchor;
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

        if (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.FullMetalMachinist) is { } remainingMs
            && remainingMs > 0)
        {
            if (!CanDeferFullMetal(frame.ExecutionWindow, remainingMs))
                return false;
            var toolBeforeFullMetal = ReadyBy(frame, MachinistActions.Anchor, deadlineMs)
                || ReadyBy(frame, MachinistActions.ChainSaw, deadlineMs)
                || HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady) && ReadyBy(frame, MachinistActions.Excavator, deadlineMs)
                || FrameQuery.Action(frame, MachinistActions.Drill.Key)?.CurrentCharges >= 2;
            if (!toolBeforeFullMetal)
                return false;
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
