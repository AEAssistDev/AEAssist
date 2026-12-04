using System.Globalization;
using AEAssist4.JobPack.Machinist;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>单体与AoE手写基线：按帧读取游戏连击，挑一发战技或能力技。</summary>
internal sealed class MachinistPolicy
{
    private const long WildfireHeatReserveMs = 20_000;
    private const long HeatSequenceMs = MachinistJobFacts.OverheatStacks * MachinistJobFacts.BlazingGcdMs;

    private long _seenSequence;
    private long? _lastEpoch;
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
        // 是否开打由框架裁决；野火确认与倒计时整备保留按执行会话隔离。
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
            if (entry.ActualId != MachinistJobFacts.Wildfire || entry.AttemptId.Epoch != epoch
                || entry.State != ExecutionHistoryState.Confirmed
                || entry.ActorObjectId != frame.Player.ObjectId)
                continue;

            var atMs = entry.EffectiveAtMs == ExecutionHistoryEntry.UnknownEffectiveAtMs
                ? entry.OccurredAtMs
                : entry.EffectiveAtMs;
            _wildfireTarget = entry.TargetObjectId;
            _wildfireUntilMs = atMs + MachinistJobFacts.WildfireDurationMs;
        }
    }

    public ResolverResult Gcd(ICombatFrame frame)
    {
        if (frame.ExecutionWindow.PrePullOpenMs is > 0
            || !frame.ExecutionWindow.CanSubmitGcd)
            return ResolverResult.NoDecision;

        var aoe = frame.AoeTargeting;
        if (!frame.AoeDisabled && aoe.IsValid
            && TargetSelection.Admit(frame, aoe.ObjectId) == TargetAdmission.Admitted
            && IsAoeDecisionReady(frame, aoe.ActionKey))
            return IntentBuild.Gcd(aoe.ActionKey, ActionTarget.ForObjectId(aoe.ObjectId));

        if (!TryReadAttackContext(frame, out var attack))
            return ResolverResult.NoDecision;

        var enemies = frame.Entities.Span;
        var coverage = MeasureCurrentCone(frame, attack, enemies);
        return SelectGcd(frame, attack, coverage, enemies) is { } action
            ? IntentBuild.Gcd(action.Key) : ResolverResult.NoDecision;
    }

    // 自动选敌传入宿主已经过滤的候选和覆盖结果，使用下一拍的复唱预测。
    public ActionCatalogEntry? PreviewGcd(ICombatFrame frame, in EntitySnapshot target,
        byte level, in MachinistConeCoverage coverage, ReadOnlySpan<EntitySnapshot> enemies)
    {
        if (!InWeaponRange(frame, target))
            return null;
        return SelectGcd(frame, new(target, level, null), coverage, enemies,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0));
    }

    private ActionCatalogEntry? SelectGcd(ICombatFrame frame, in AttackContext attack,
        in MachinistConeCoverage coverage, ReadOnlySpan<EntitySnapshot> enemies, long? forecastMs = null)
    {
        if (frame.JobGauge?.Machinist is { IsOverheated: true }
            && PickOverheatGcd(frame, attack, coverage, enemies, forecastMs) is { } heatGcd)
            return heatGcd;

        var nextGcdMs = Math.Max(0, forecastMs ?? frame.ExecutionWindow.GcdRemainingMs ?? 0);
        var filler = Filler(frame, nextGcdMs, attack.NativeTarget);
        var reassembled = HasSelfStatus(frame, MachinistJobFacts.Reassembled, forecastMs ?? 0);
        var remainingMs = FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.FullMetalMachinist) ?? 0;
        var fullMetal = remainingMs > (forecastMs ?? 0)
            && ReadyForGcd(frame, MachinistActions.FullMetal, attack.NativeTarget, forecastMs);
        // 全金属预备允许先开空气锚／飞锯的复唱，满层钻头也先消耗；最后一层留作野火第六发。
        if (fullMetal && (coverage.IsPack || !CanDeferFullMetal(frame.ExecutionWindow, remainingMs, nextGcdMs)))
            return MachinistActions.FullMetal;

        var fillerReady = filler is { } entry && ReadyForGcd(frame, entry, attack.NativeTarget, forecastMs);
        if (!coverage.IsPack && !reassembled && ComboExpiresBy(frame, nextGcdMs + NormalGcdMs(frame)) && fillerReady)
            return filler;

        var tool = PickTool(frame, attack, coverage, forecastMs, reassembled);
        if (fullMetal && (tool is null || (tool == MachinistActions.Drill && !reassembled
            && FrameQuery.Action(frame, MachinistActions.Drill.Key)?.CurrentCharges is not >= 2)))
            return MachinistActions.FullMetal;
        if (tool is not null)
            return tool;

        if (coverage.IsPack && ReadyForGcd(frame, MachinistActions.Spread, attack.NativeTarget, forecastMs))
            return MachinistActions.Spread;

        return fillerReady ? filler : null;
    }

    private static ActionCatalogEntry? PickOverheatGcd(ICombatFrame frame, in AttackContext attack,
        in MachinistConeCoverage coverage, ReadOnlySpan<EntitySnapshot> enemies, long? forecastMs)
    {
        var nativeTarget = attack.NativeTarget;
        var beforeOverheat = frame.JobGauge?.Machinist is { IsOverheated: false };
        // 真机在超荷前会报告过热战技资源不足。预估超荷后的战技时，过热层数由这次超荷提供。
        bool Available(ActionCatalogEntry entry) => beforeOverheat && forecastMs is { } at
            ? ReadyBy(frame, entry, at, nativeTarget, requireResources: false)
            : ReadyForGcd(frame, entry, nativeTarget, forecastMs);

        var heatReady = Available(MachinistActions.HeatShot);
        if (coverage.IsPack && Available(MachinistActions.Crossbow)
            && (!heatReady || MachinistAoe.PreferCrossbow(frame, attack.Target, enemies, attack.Level, coverage.Hits, nativeTarget)))
            return MachinistActions.Crossbow;
        return heatReady ? MachinistActions.HeatShot : null;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        var window = frame.ExecutionWindow;
        if (window.PrePullOpenMs is > 0 || !TryReadAttackContext(frame, out var attack))
            return ResolverResult.NoDecision;

        var burst = !frame.BurstDisabled;
        var nativeTarget = attack.NativeTarget;
        var gauge = frame.JobGauge?.Machinist;
        var overheated = gauge is { IsOverheated: true };
        var freeHeatRemainingMs = FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.Hypercharged) ?? 0;
        var freeHeat = freeHeatRemainingMs > 0;
        var fullMetal = !frame.AoeDisabled && HasSelfStatus(frame, MachinistJobFacts.FullMetalMachinist);
        var canHeat = gauge is { IsOverheated: false } heat && (freeHeat || heat.Heat >= MachinistJobFacts.HeatCost)
            && Ready(frame, MachinistActions.Hypercharge);
        var target = attack.Target.ObjectId;
        var wildfireUp = (_wildfireTarget == target && _wildfireUntilMs > frame.Header.SampledAtMs)
            || FrameQuery.OwnedStatusRemaining(frame, target, MachinistJobFacts.WildfireStatus) > 0;
        var allowWildfire = burst && (attack.Target.IsBoss == true || !context.ReadBool(MachinistSettings.WildfireBossOnly));
        var wildfire = FrameQuery.Action(frame, MachinistActions.Wildfire.Key);
        var wildfireReady = allowWildfire && Ready(wildfire, MachinistActions.Wildfire, nativeTarget);
        var wildfireCooldownMs = wildfire?.CooldownRemainingMs ?? 0;
        var wildfireSoon = allowWildfire && wildfireCooldownMs is > 0 and <= WildfireHeatReserveMs
            && wildfire is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: MachinistJobFacts.Wildfire }
            && AcceptsTarget(wildfire, nativeTarget);
        // 给野火转好后的插槽留一拍。免费超荷若会让野火等超荷复唱或缺热，也留到野火使用。
        var reserveHeat = wildfireSoon && (freeHeat
            ? freeHeatRemainingMs > wildfireCooldownMs + NormalGcdMs(frame)
                && (wildfireCooldownMs < MachinistJobFacts.HyperchargeRecastMs || gauge is { Heat: < MachinistJobFacts.HeatCost })
            : gauge is { Heat: < 2 * MachinistJobFacts.HeatCost });
        var poolForWildfire = wildfireSoon && !overheated && !wildfireUp && !freeHeat && !fullMetal;
        // 野火一经确认，下一格必须接超荷；不能让刚退场的人偶或其他能力技拆开这对插入。
        if (canHeat && wildfireUp)
            return Self(MachinistActions.Hypercharge);

        if (burst && !freeHeat && !fullMetal && Ready(frame, MachinistActions.Barrel))
            return Self(MachinistActions.Barrel);

        var battery = gauge?.Battery ?? 0;
        var canSummon = gauge is { IsRobotActive: false }
            && battery >= MachinistJobFacts.RobotMinimumBattery && Ready(frame, MachinistActions.Robot);
        var preventBatteryOvercap = false;
        if (canSummon)
        {
            var summonBattery = context.ReadOption(MachinistSettings.RobotBattery);
            preventBatteryOvercap = summonBattery == MachinistSettings.AutomaticRobotBattery;
            // 自动模式为爆发预留进场时间；固定档位只看设定电能。
            var summonNow = preventBatteryOvercap
                ? battery == MachinistJobFacts.GaugeMax || burst && (freeHeat || fullMetal || wildfireReady || wildfireUp)
                : battery >= int.Parse(summonBattery, CultureInfo.InvariantCulture);
            if (summonNow)
                return Self(MachinistActions.Robot);
        }

        var reassembled = HasSelfStatus(frame, MachinistJobFacts.Reassembled);
        var reassemble = FrameQuery.Action(frame, MachinistActions.Reassemble.Key);
        var holdReassemble = poolForWildfire && reassemble is
            { CurrentCharges: 1, MaximumCharges: > 1, NextChargeRemainingMs: { } nextReassembleMs }
            && nextReassembleMs > wildfireCooldownMs;
        var canReassemble = burst && !overheated && !reassembled && Ready(reassemble, MachinistActions.Reassemble)
            && frame.Header.SampledAtMs >= _countdownReassembleHoldUntilMs && !holdReassemble;
        var canStartHeat = canHeat && !fullMetal && !reassembled;
        var pairWithWildfire = canStartHeat && wildfireReady && !wildfireUp
            && (window.RemainingWeaveCapacity >= 2 || window.SecondHalfOpen);
        var standaloneHeat = canStartHeat && !wildfireReady && !reserveHeat;
        var forecastNextGcd = preventBatteryOvercap || canReassemble || standaloneHeat;
        var enemies = frame.Entities.Span;
        var coverage = forecastNextGcd || pairWithWildfire
            ? MeasureCurrentCone(frame, attack, enemies) : default;
        var nextGcdMs = window.GcdRemainingMs ?? MachinistJobFacts.BaseGcdMs;
        var nextGcd = forecastNextGcd ? SelectGcd(frame, attack, coverage, enemies, nextGcdMs) : null;
        if (preventBatteryOvercap && battery + BatteryGain(nextGcd) > MachinistJobFacts.GaugeMax)
            return Self(MachinistActions.Robot);

        // 五发短 GCD 会占满 7.5 秒；从下一发战技开始计算，不能只看当前插槽前的工具状态。
        var heatDeadlineMs = nextGcdMs + HeatSequenceMs
            + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
        var comboDuringHeat = !coverage.IsPack && ComboExpiresBy(frame, heatDeadlineMs);
        // 野火可把一层钻头留作第六发，但不能把空气锚、飞锯和掘地预备压到过热之后。
        if (pairWithWildfire && !comboDuringHeat && !FixedToolReadyBy(frame, nativeTarget, coverage.IsPack, heatDeadlineMs))
            return IntentBuild.Ogcd(MachinistActions.Wildfire.Key);

        var first = FrameQuery.Action(frame, MachinistActions.Gauss.Key);
        var second = FrameQuery.Action(frame, MachinistActions.Ricochet.Key);
        var firstReady = Ready(first, MachinistActions.Gauss, nativeTarget, frame.AoeDisabled);
        var secondReady = Ready(second, MachinistActions.Ricochet, nativeTarget, frame.AoeDisabled);
        if (standaloneHeat && !IsTool(nextGcd) && !comboDuringHeat)
        {
            var nextHeatGcd = PickOverheatGcd(frame, attack, coverage, enemies, nextGcdMs);
            var needsChargeDrain = nextHeatGcd == MachinistActions.HeatShot
                && (firstReady && first?.CurrentCharges > 1 || secondReady && second?.CurrentCharges > 1);
            if (!needsChargeDrain && (nextHeatGcd is null || PickTool(frame, attack, coverage, heatDeadlineMs, reassembled: false) is null))
                return Self(MachinistActions.Hypercharge);
        }

        if (canReassemble && (!coverage.IsPack || !fullMetal) && ReassembleTargetReady(frame, attack, coverage, nextGcd))
            return Self(MachinistActions.Reassemble);

        // 临近野火保留各一层能力技，超过一层仍照常花掉，给自然复唱和过热回转留位置。
        firstReady &= !poolForWildfire || first?.CurrentCharges is not 1;
        secondReady &= !poolForWildfire || second?.CurrentCharges is not 1;
        if (firstReady && (!secondReady || CompareCharge(first!.Value, second!.Value) >= 0))
            return IntentBuild.Ogcd(MachinistActions.Gauss.Key);
        return secondReady ? IntentBuild.Ogcd(MachinistActions.Ricochet.Key) : ResolverResult.NoDecision;
    }

    private void ResetExecutionMemory()
    {
        _wildfireTarget = null;
        _wildfireUntilMs = 0;
        _countdownReassembleHoldUntilMs = 0;
    }

    public bool CanPreparePull(ICombatFrame frame)
        => TryReadAttackContext(frame, out _)
            && frame.JobGauge?.Machinist is not { IsOverheated: true }
            && (frame.AoeDisabled || !HasSelfStatus(frame, MachinistJobFacts.FullMetalMachinist));

    public void BeginCountdownPull(ICombatFrame frame)
        => _countdownReassembleHoldUntilMs = frame.Header.SampledAtMs + 2 * NormalGcdMs(frame);

    private static ActionCatalogEntry? Filler(ICombatFrame frame, long gcdRemainingMs, ulong? nativeTarget)
    {
        if (frame.Player.Combo is not { } combo)
            return null;

        var lastActionId = combo.RemainingMs > gcdRemainingMs ? combo.LastActionId : 0;
        return lastActionId switch
        {
            MachinistJobFacts.SplitShot or MachinistJobFacts.HeatedSplitShot
                when Unlocked(frame, MachinistActions.Slug, nativeTarget) => MachinistActions.Slug,
            MachinistJobFacts.SlugShot or MachinistJobFacts.HeatedSlugShot
                when Unlocked(frame, MachinistActions.Clean, nativeTarget) => MachinistActions.Clean,
            _ => MachinistActions.Split,
        };
    }

    private static bool ComboExpiresBy(ICombatFrame frame, long deadlineMs)
        => frame.Player.Combo is { LastActionId: MachinistJobFacts.SplitShot or MachinistJobFacts.HeatedSplitShot
            or MachinistJobFacts.SlugShot or MachinistJobFacts.HeatedSlugShot, RemainingMs: var remainingMs }
            && remainingMs > Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0) && remainingMs <= deadlineMs;

    private static long NormalGcdMs(ICombatFrame frame)
        => Math.Max(MachinistJobFacts.BaseGcdMs, frame.ExecutionWindow.GcdDurationMs ?? 0);

    private static int BatteryGain(ActionCatalogEntry? action)
        => action == MachinistActions.Anchor || action == MachinistActions.ChainSaw || action == MachinistActions.Excavator
            ? MachinistJobFacts.ToolBattery
            : action == MachinistActions.Clean ? MachinistJobFacts.ComboBattery : 0;

    private static bool IsTool(ActionCatalogEntry? action)
        => action == MachinistActions.Anchor || action == MachinistActions.ChainSaw || action == MachinistActions.Excavator
            || action == MachinistActions.Drill || action == MachinistActions.Bioblaster;

    private static bool FixedToolReadyBy(ICombatFrame frame, ulong? nativeTarget, bool aoe, long deadlineMs)
        => (ReadyBy(frame, MachinistActions.Anchor, deadlineMs, nativeTarget)
                && (!aoe || FrameQuery.Action(frame, MachinistActions.Anchor.Key)?.ResolvedId == MachinistJobFacts.AirAnchor))
            || ReadyBy(frame, MachinistActions.ChainSaw, deadlineMs, nativeTarget)
            || (HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady) && ReadyBy(frame, MachinistActions.Excavator, deadlineMs, nativeTarget));

    // 选招前复用宿主目标准入；另读机工的等级、模式、射程和逐技能目标校验。
    private static bool TryReadAttackContext(ICombatFrame frame, out AttackContext attack)
    {
        attack = default;
        if (!TryReadLevel(frame, out var level)
            || !FrameQuery.TryCurrentEntity(frame, out var target)
            || TargetSelection.Admit(frame, target.ObjectId) != TargetAdmission.Admitted
            || !InWeaponRange(frame, target))
            return false;

        if (target.IsHostile == true)
        {
            attack = new(target, level, null);
            return true;
        }
        if (target.Category != CombatEntityCategory.Friendly)
            return false;

        // 一条原生接受结果可建立攻击上下文；每个候选技能仍须有它自己的结果。
        foreach (ref readonly var action in frame.ActionStates.Span)
        {
            if (action.NativeAcceptedTargetObjectId != target.ObjectId)
                continue;
            attack = new(target, level, target.ObjectId);
            return true;
        }
        return false;
    }

    public static bool TryReadLevel(ICombatFrame frame, out byte level)
    {
        var encounter = frame.Encounter;
        level = (encounter.IsLevelSynced == true ? encounter.SyncedLevel : frame.Player.Level) ?? 0;
        return encounter.IsPvp != true && level is >= MachinistJobFacts.MinLevel and <= MachinistJobFacts.MaxLevel;
    }

    private static bool InWeaponRange(ICombatFrame frame, in EntitySnapshot target)
        => FrameQuery.HitboxDistanceYalms(frame.Player, target) is not > MachinistJobFacts.WeaponRangeYalms;

    private static bool CanDeferFullMetal(in ExecutionWindow window, long remainingMs, long nextGcdMs)
    {
        // 上一拍可能是烈焰弹的短 GCD；工具技之后仍按常规复唱预留时间。
        var gcdMs = Math.Max(MachinistJobFacts.BaseGcdMs, window.GcdDurationMs ?? 0);
        return remainingMs > nextGcdMs + gcdMs
            + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
    }

    private static MachinistConeCoverage MeasureCurrentCone(ICombatFrame frame,
        in AttackContext attack, ReadOnlySpan<EntitySnapshot> enemies)
        => !frame.AoeDisabled && MachinistAoe.TryAim(frame.Player, attack.Target, out var cone)
            ? MeasureCone(frame, attack.Target, enemies, cone, attack.NativeTarget) : default;

    public static MachinistConeCoverage MeasureCone(ICombatFrame frame, in EntitySnapshot target,
        ReadOnlySpan<EntitySnapshot> enemies, in AoeCone cone, ulong? nativeTarget = null)
        => Unlocked(frame, MachinistActions.Spread)
            ? MachinistAoe.MeasureCone(frame, target, enemies, cone, Unlocked(frame, MachinistActions.Bioblaster, nativeTarget))
            : default;

    private static ActionCatalogEntry? PickTool(ICombatFrame frame, in AttackContext attack,
        in MachinistConeCoverage coverage, long? forecastMs, bool reassembled)
    {
        if (coverage.IsPack)
            return PickAoeTool(frame, attack, coverage, forecastMs, reassembled);

        var anchorReady = ReadyForGcd(frame, MachinistActions.Anchor, attack.NativeTarget, forecastMs);
        var drillReady = ReadyForGcd(frame, MachinistActions.Drill, attack.NativeTarget, forecastMs);
        // 空气锚先开启 40 秒复唱并获取电能；未升级的热弹仍排在钻头之后。
        if (anchorReady && attack.Level >= MachinistJobFacts.AirAnchorLevel)
            return MachinistActions.Anchor;
        if (drillReady && (attack.Level < MachinistJobFacts.AirAnchorLevel
            || FrameQuery.Action(frame, MachinistActions.Drill.Key)?.CurrentCharges >= 2))
            return MachinistActions.Drill;
        if (anchorReady)
            return MachinistActions.Anchor;
        if (ReadyForGcd(frame, MachinistActions.Excavator, attack.NativeTarget, forecastMs)
            && HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady, forecastMs ?? 0))
            return MachinistActions.Excavator;
        if (ReadyForGcd(frame, MachinistActions.ChainSaw, attack.NativeTarget, forecastMs))
            return MachinistActions.ChainSaw;
        return drillReady ? MachinistActions.Drill : null;
    }

    private static ActionCatalogEntry? PickAoeTool(ICombatFrame frame, in AttackContext attack,
        in MachinistConeCoverage coverage, long? forecastMs, bool reassembled)
    {
        var nativeTarget = attack.NativeTarget;
        bool Available(ActionCatalogEntry entry) => ReadyForGcd(frame, entry, nativeTarget, forecastMs);

        if (HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady, forecastMs ?? 0) && Available(MachinistActions.Excavator))
            return MachinistActions.Excavator;
        if (Available(MachinistActions.ChainSaw))
            return MachinistActions.ChainSaw;

        if (!reassembled && coverage.NeedsBioblaster(forecastMs ?? 0) && Available(MachinistActions.Bioblaster))
            return MachinistActions.Bioblaster;

        // 空气锚提供 20 电能并开启下一轮 40 秒复唱，AoE也排在填充之前。
        if (Available(MachinistActions.Anchor)
            && FrameQuery.Action(frame, MachinistActions.Anchor.Key)?.ResolvedId == MachinistJobFacts.AirAnchor)
            return MachinistActions.Anchor;

        var fillerPotency = coverage.Hits * (attack.Level >= MachinistJobFacts.ScattergunLevel
            ? MachinistJobFacts.ScattergunPotency : MachinistJobFacts.SpreadPotency);
        // 毒菌仍在跳时保留共享充能，避免钻头把下一轮毒菌的充能花掉。
        // 已有整备时用其他工具或AoE 填充消耗，不借用毒菌的共享充能。
        return !Unlocked(frame, MachinistActions.Bioblaster)
            && MachinistJobFacts.ToolPotency >= fillerPotency && Available(MachinistActions.Drill)
                ? MachinistActions.Drill : null;
    }

    private static bool ReassembleTargetReady(ICombatFrame frame, in AttackContext attack,
        in MachinistConeCoverage coverage, ActionCatalogEntry? nextGcd)
    {
        if (coverage.IsPack)
            return nextGcd == MachinistActions.Spread || (IsTool(nextGcd) && nextGcd != MachinistActions.Bioblaster);
        if (attack.Level < MachinistJobFacts.AirAnchorLevel && Unlocked(frame, MachinistActions.Drill))
            return nextGcd == MachinistActions.Drill;
        return IsTool(nextGcd) || (attack.Level < MachinistJobFacts.AirAnchorLevel && nextGcd == MachinistActions.Clean);
    }

    private static bool ReadyForGcd(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget, long? forecastMs)
        => forecastMs is { } at ? ReadyBy(frame, entry, at, nativeTarget) : Ready(frame, entry, nativeTarget);

    private static bool ReadyBy(ICombatFrame frame, ActionCatalogEntry entry, long deadlineMs, ulong? nativeTarget,
        bool requireResources = true)
        => FrameQuery.Action(frame, entry.Key) is
            { Availability: Availability.Available, IsUnlocked: true,
                ResolvedId: { } actual, CooldownRemainingMs: >= 0 and { } wait } state
            && (!requireResources || state.IsResourceSufficient is not false)
            && (!frame.AoeDisabled || !entry.HasOffensiveAoe(actual))
            && MachinistActions.Accepts(entry, actual) && wait <= deadlineMs && AcceptsTarget(state, nativeTarget);

    private static bool Unlocked(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget = null)
        => FrameQuery.Action(frame, entry.Key) is
            { Availability: Availability.Available, IsUnlocked: true, ResolvedId: { } actual } state
            && MachinistActions.Accepts(entry, actual) && AcceptsTarget(state, nativeTarget);

    // 提交前按当前帧重查动作，预测窗口不会把复唱或资源状态当成已就绪。
    private static bool IsAoeDecisionReady(ICombatFrame frame, ActionCatalogKey key)
    {
        var entries = MachinistActions.Catalog.Entries;
        for (var i = 0; i < entries.Count; i++)
            if (entries[i].Key == key)
                return entries[i].Kind == ActionKind.Gcd && Ready(frame, entries[i]);
        return false;
    }

    private static bool Ready(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget = null)
        => Ready(FrameQuery.Action(frame, entry.Key), entry, nativeTarget, frame.AoeDisabled);

    private static bool Ready(ActionStateSnapshot? state, ActionCatalogEntry entry, ulong? nativeTarget = null, bool aoeDisabled = false)
        => state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: { } actual }
            && (!aoeDisabled || !entry.HasOffensiveAoe(actual))
            && MachinistActions.Accepts(entry, actual) && AcceptsTarget(state, nativeTarget);

    private static bool AcceptsTarget(ActionStateSnapshot? state, ulong? nativeTarget)
        => nativeTarget is null || state?.NativeAcceptedTargetObjectId == nativeTarget;

    private static int CompareCharge(in ActionStateSnapshot a, in ActionStateSnapshot b)
    {
        var charge = (a.CurrentCharges ?? 0).CompareTo(b.CurrentCharges ?? 0);
        return charge != 0 ? charge : (b.NextChargeRemainingMs ?? long.MaxValue).CompareTo(a.NextChargeRemainingMs ?? long.MaxValue);
    }

    private static bool HasSelfStatus(ICombatFrame frame, uint status, long afterMs = 0)
        => FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) > afterMs;

    private static ResolverResult Self(ActionCatalogEntry entry)
        => IntentBuild.Ogcd(entry.Key, target: ActionTarget.Self);

    // 当前目标和按技能查询原生准入时使用的实体 ID。
    private readonly record struct AttackContext(EntitySnapshot Target, byte Level, ulong? NativeTarget);
}
