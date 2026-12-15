using System.Globalization;
using AEAssist4.ACR.Common;
using AEAssist4.Jobs.Machinist;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>单体与AoE手写基线：按帧读取游戏连击，挑一发战技或能力技。</summary>
internal sealed class MachinistPolicy(ICombatTimeline? timelineSource = null)
{
    private const long WildfireHeatReserveMs = 20_000;
    private const long HeatSequenceMs = MachinistJobFacts.OverheatStacks * MachinistJobFacts.BlazingGcdMs;
    private const long DowntimeQueenDumpMs = 14_000;
    private const long DowntimeAbilityDumpMs = 10_000;
    private const long DowntimeBioblasterSkipMs = 9_000;
    private const long DowntimeWildfireMinMs = 10_000;
    private const long DowntimeBarrelMinMs = 6_000;
    private const long DowntimeFullMetalDumpMs = 6_000;
    private const long DowntimeHeatMinMs = 3_500;
    private const long ChargeShotNearCapMs = 3_500;
    private const long ChargeShotPoolWindowMs = 30_000;
    private const long DrillNearCapMs = 4_000;
    private const long DrillPoolWindowMs = 22_000;
    private const long ReassembleDungeonNearCapMs = 10_000;
    private const long SupportLeadDeferMs = 5_000;

    private readonly AcrTimelineView _timeline = new();
    private long _seenSequence;
    private long? _lastEpoch;
    private ulong? _wildfireTarget;
    private long _wildfireUntilMs;
    private long _countdownReassembleHoldUntilMs;
    private long _combatStartSampledAtMs = long.MinValue;
    private long _packMetricsSampledAtMs = long.MinValue;
    private ulong _packMetricsSessionId;
    private ReadOnlyMemory<EntitySnapshot> _packMetricsEntities;
    private ulong _packMetricsTargetId;
    private DungeonPackMetrics _packMetrics;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Heat { get; private set; }
    public byte Battery { get; private set; }
    public long OverheatRemainingMs { get; private set; }
    public long QueenRemainingMs { get; private set; }
    public long WildfireRemainingMs { get; private set; }
    public long WildfireCooldownMs { get; private set; }
    public long DrillCooldownMs { get; private set; }

    public void Reset()
    {
        _seenSequence = 0;
        _lastEpoch = null;
        _timeline.Reset();
        _timeline.Refresh(timelineSource);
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

        _timeline.Refresh(timelineSource);
        if (frame.Encounter.InCombat == true)
        {
            if (_combatStartSampledAtMs == long.MinValue)
                _combatStartSampledAtMs = frame.Header.SampledAtMs;
        }
        else
        {
            _combatStartSampledAtMs = long.MinValue;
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

        UpdateDebugTelemetry(frame);
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context = null, bool recordTrace = true)
    {
        var result = ResolveGcdCore(frame, context, out var ruleId);
        if (recordTrace && ruleId is not null)
            RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId, in result);
        return result;
    }

    internal ResolverResult PreviewGcd(ICombatFrame frame, ICallbackContext? context = null) =>
        ResolveGcdCore(frame, context, out _);

    private ResolverResult ResolveGcdCore(ICombatFrame frame, ICallbackContext? context, out string? ruleId)
    {
        ruleId = null;
        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.MachinistFlamethrowerStatus) is { } channelHold)
        {
            ruleId = "mch-channel-guard";
            return channelHold;
        }

        if (frame.ExecutionWindow.PrePullOpenMs is > 0
            || !frame.ExecutionWindow.CanSubmitGcd)
            return ResolverResult.NoDecision;

        var saveBurst = SettingQuery.ReadBoolOrDefault(context, MachinistSettings.DungeonSaveBurst, true);
        var wildfireBossOnly = SettingQuery.ReadBoolOrDefault(context, MachinistSettings.WildfireBossOnly, false);
        var aoe = frame.AoeTargeting;
        if (!frame.AoeDisabled && aoe.IsValid
            && TargetSelection.Admit(frame, aoe.ObjectId) == TargetAdmission.Admitted
            && IsAoeDecisionReady(frame, aoe, saveBurst))
        {
            ruleId = "mch-aoe-target";
            return IntentBuild.Gcd(aoe.ActionKey, ActionTarget.ForObjectId(aoe.ObjectId));
        }

        if (!TryReadAttackContext(frame, out var attack))
            return ResolverResult.NoDecision;

        var enemies = frame.Entities.Span;
        var coverage = MeasureCurrentCone(frame, attack, enemies);
        var strategy = CreateStrategyContext(frame, attack, Math.Max(0L, frame.ExecutionWindow.GcdRemainingMs ?? 0));
        var pack = MeasurePack(frame, attack.Target);
        ruleId = "mch-gcd";
        return SelectGcd(frame, attack, coverage, enemies, in strategy, in pack, saveBurst, wildfireBossOnly) is { } action
            ? IntentBuild.Gcd(action.Key) : ResolverResult.NoDecision;
    }

    private static ActionCatalogEntry? SelectGcd(ICombatFrame frame, in AttackContext attack,
        in MachinistConeCoverage coverage, ReadOnlySpan<EntitySnapshot> enemies,
        in MachinistStrategyContext strategy, in DungeonPackMetrics pack, bool saveBurst, bool wildfireBossOnly,
        long? forecastMs = null)
    {
        if (frame.JobGauge?.Machinist is { IsOverheated: true }
            && PickOverheatGcd(frame, attack, coverage, enemies, forecastMs) is { } heatGcd)
            return heatGcd;

        var nextGcdMs = Math.Max(0, forecastMs ?? frame.ExecutionWindow.GcdRemainingMs ?? 0);
        var filler = Filler(frame, nextGcdMs, attack.NativeTarget);
        var reassembleRemainingMs = FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.Reassembled) ?? 0;
        var reassembled = reassembleRemainingMs > (forecastMs ?? 0);
        var remainingMs = FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.FullMetalMachinist) ?? 0;
        var fullMetal = remainingMs > (forecastMs ?? 0)
            && ReadyForGcd(frame, MachinistActions.FullMetal, attack.NativeTarget, forecastMs);
        // 全金属预备允许先开空气锚／飞锯的复唱，满层钻头也先消耗；最后一层留作野火第六发。
        var endDumpFullMetal = strategy.EffectiveRemainingMs <= DowntimeFullMetalDumpMs;
        var holdFullMetalForSupport = !endDumpFullMetal
            && strategy.HasPartyCoordination
            && !strategy.InSupportWindow
            && strategy.TimeToNextSupportMs is > 0 and <= SupportLeadDeferMs
            && remainingMs > strategy.TimeToNextSupportMs + NormalGcdMs(frame);
        if (fullMetal && !holdFullMetalForSupport
            && (coverage.IsPack || endDumpFullMetal || !CanDeferFullMetal(frame.ExecutionWindow, remainingMs, nextGcdMs)))
            return MachinistActions.FullMetal;

        var fillerReady = filler is { } entry && ReadyForGcd(frame, entry, attack.NativeTarget, forecastMs);
        var comboDeadlineMs = nextGcdMs + NormalGcdMs(frame)
            + (frame.ExecutionWindow.EstimatedLatencyMs ?? 0)
            + (frame.ExecutionWindow.SafetyMarginMs ?? 0);
        if (!coverage.IsPack && !reassembled && ComboExpiresBy(frame, comboDeadlineMs) && fillerReady)
            return filler;

        var tool = PickTool(frame, attack, coverage, in strategy, in pack, saveBurst, wildfireBossOnly, forecastMs, reassembled);
        if (fullMetal && !holdFullMetalForSupport && (tool is null || (tool == MachinistActions.Drill && !reassembled
            && FrameQuery.Action(frame, MachinistActions.Drill.Key)?.CurrentCharges is not >= 2)))
            return MachinistActions.FullMetal;
        if (tool is not null)
            return tool;

        if (coverage.IsPack && CanUseSpread(frame, reassembled)
            && TargetQuery.CanReach(frame, MachinistActions.Spread.Key, attack.Target, MachinistJobFacts.AoeRangeYalms)
            && ReadyForGcd(frame, MachinistActions.Spread, attack.NativeTarget, forecastMs))
            return MachinistActions.Spread;

        // 群攻覆盖变化后，只有能在整备到期前打出工具技时才延后填充。
        var toolDeadlineMs = reassembleRemainingMs - (frame.ExecutionWindow.EstimatedLatencyMs ?? 0)
            - (frame.ExecutionWindow.SafetyMarginMs ?? 0);
        if (fillerReady && frame.Encounter.InCombat == true && toolDeadlineMs > nextGcdMs
            && PickTool(frame, attack, coverage, in strategy, in pack, saveBurst, wildfireBossOnly, toolDeadlineMs, reassembled: true) is { } upcomingTool
            && FrameQuery.Action(frame, upcomingTool.Key)?.CooldownRemainingMs is > 0)
            return null;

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
        if (coverage.IsPack
            && TargetQuery.CanReach(frame, MachinistActions.Crossbow.Key, attack.Target, MachinistJobFacts.AoeRangeYalms)
            && Available(MachinistActions.Crossbow)
            && (!heatReady || MachinistAoe.PreferCrossbow(frame, attack.Target, enemies, attack.Level, coverage.Hits, nativeTarget)))
            return MachinistActions.Crossbow;
        return heatReady ? MachinistActions.HeatShot : null;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context = null)
    {
        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.MachinistFlamethrowerStatus) is { } channelHold)
            return channelHold;

        var window = frame.ExecutionWindow;
        if (window.PrePullOpenMs is > 0)
            return ResolverResult.NoDecision;

        if (TryReadLevel(frame, out _)
            && SettingQuery.ReadBoolOrDefault(context, MachinistSettings.AutoInterrupt, true)
            && InterruptQuery.TryInterrupt(frame, MachinistActions.HeadGraze, MachinistJobFacts.WeaponRangeYalms) is { } interrupt)
            return interrupt;

        if (!TryReadAttackContext(frame, out var attack))
            return ResolverResult.NoDecision;

        var strategy = CreateStrategyContext(frame, attack);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, MachinistSettings.DungeonSaveBurst, true);
        var wildfireBossOnly = SettingQuery.ReadBoolOrDefault(context, MachinistSettings.WildfireBossOnly, false);
        var pack = MeasurePack(frame, attack.Target);
        var isDungeonTrash = pack.IsDungeonTrash && saveBurst;
        var saveDyingTrash = isDungeonTrash && pack.IsDyingPack();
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
        var allowWildfire = burst
            && !saveDyingTrash
            && strategy.TimelineBurstAllowed
            && strategy.EffectiveRemainingMs >= DowntimeWildfireMinMs
            && (attack.Target.IsBoss == true || !wildfireBossOnly);
        var wildfire = FrameQuery.Action(frame, MachinistActions.Wildfire.Key);
        var wildfireReady = allowWildfire && Ready(wildfire, MachinistActions.Wildfire, nativeTarget);
        var wildfireCooldownMs = wildfire?.CooldownRemainingMs ?? 0;
        var dumpingAtEnd = strategy.EffectiveRemainingMs is >= DowntimeHeatMinMs and <= DowntimeAbilityDumpMs;
        var wildfireSoon = allowWildfire && !dumpingAtEnd && wildfireCooldownMs is > 0 and <= WildfireHeatReserveMs
            && wildfireCooldownMs + DowntimeWildfireMinMs <= strategy.EffectiveRemainingMs
            && wildfire is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: MachinistJobFacts.Wildfire }
            && AcceptsTarget(wildfire, nativeTarget);
        // 给野火转好后的插槽留一拍。免费超荷若会让野火等超荷复唱或缺热，也留到野火使用。
        var reserveHeat = wildfireSoon && (freeHeat
            ? freeHeatRemainingMs > wildfireCooldownMs + NormalGcdMs(frame)
                && (wildfireCooldownMs < MachinistJobFacts.HyperchargeRecastMs || gauge is { Heat: < MachinistJobFacts.HeatCost })
            : wildfireCooldownMs < MachinistJobFacts.HyperchargeRecastMs
                || gauge is { Heat: < 2 * MachinistJobFacts.HeatCost });
        var poolForWildfire = wildfireSoon && !overheated && !wildfireUp && !freeHeat && !fullMetal
            && strategy.EffectiveRemainingMs > DowntimeAbilityDumpMs;
        // 野火一经确认，下一格必须接超荷，不能让刚退场的人偶或其他能力技拆开这对插入；
        // 但爆发关闭时不得借残留野火抢在清层与工具之前，否则会从这条旁路开新一轮过热。
        if (burst && !saveDyingTrash && canHeat && wildfireUp)
            return Self(MachinistActions.Hypercharge);

        if (burst && !saveDyingTrash && strategy.TimelineBurstAllowed && strategy.EffectiveRemainingMs >= DowntimeBarrelMinMs
            && !freeHeat && !fullMetal && Ready(frame, MachinistActions.Barrel))
            return Self(MachinistActions.Barrel);

        var first = FrameQuery.Action(frame, MachinistActions.Gauss.Key);
        var second = FrameQuery.Action(frame, MachinistActions.Ricochet.Key);
        var firstReady = Ready(first, MachinistActions.Gauss, nativeTarget, frame.AoeDisabled);
        var secondReady = Ready(second, MachinistActions.Ricochet, nativeTarget, frame.AoeDisabled);

        var battery = gauge?.Battery ?? 0;
        var canSummon = gauge is { IsRobotActive: false }
            && battery >= MachinistJobFacts.RobotMinimumBattery && Ready(frame, MachinistActions.Robot);
        var preventBatteryOvercap = false;
        if (canSummon && !saveDyingTrash)
        {
            var summonBattery = SettingQuery.ReadOptionOrDefault(context, MachinistSettings.RobotBattery, MachinistSettings.AutomaticRobotBattery);
            var threshold = 0;
            var useAutomatic = summonBattery == MachinistSettings.AutomaticRobotBattery
                || !int.TryParse(summonBattery, CultureInfo.InvariantCulture, out threshold);
            preventBatteryOvercap = useAutomatic;
            // 自动模式（含非法配置安全回退）：有团辅／时间轴爆发窗时对齐团辅窗召唤，仅在即将满溢或停手／终战前提前释放；固定档位只看设定电能。
            var burstWindowReady = strategy.HasPartyCoordination
                ? (strategy.InSupportWindow || wildfireUp) && (freeHeat || fullMetal || wildfireReady || wildfireUp)
                : burst && (freeHeat || fullMetal || wildfireReady || wildfireUp);
            var holdCapForImminentSupport = strategy.HasPartyCoordination
                && !strategy.InSupportWindow
                && strategy.TimeToNextSupportMs is > 0 and <= 5_000;
            var summonNow = useAutomatic
                ? (!holdCapForImminentSupport && battery == MachinistJobFacts.GaugeMax)
                  || strategy.EffectiveRemainingMs <= DowntimeQueenDumpMs
                  || (burst && burstWindowReady)
                : battery >= threshold;
            if (summonNow)
                return Self(MachinistActions.Robot);
        }

        var reassembled = HasSelfStatus(frame, MachinistJobFacts.Reassembled);
        var reassemble = FrameQuery.Action(frame, MachinistActions.Reassemble.Key);
        var holdReassemble = poolForWildfire && reassemble is
            { CurrentCharges: 1, MaximumCharges: > 1, NextChargeRemainingMs: { } nextReassembleMs }
            && nextReassembleMs > wildfireCooldownMs;
        var holdReassembleForDungeon = isDungeonTrash
            && (reassemble is { MaximumCharges: >= 2 } reassembleState
                ? !(reassembleState.CurrentCharges >= 2
                    || (reassembleState.CurrentCharges == 1
                        && (reassembleState.NextChargeRemainingMs ?? long.MaxValue) <= ReassembleDungeonNearCapMs))
                : saveDyingTrash);
        var canReassemble = burst && !overheated && !reassembled && Ready(reassemble, MachinistActions.Reassemble)
            && frame.Header.SampledAtMs >= _countdownReassembleHoldUntilMs && !holdReassemble && !holdReassembleForDungeon;
        var canStartHeat = canHeat && !fullMetal && !reassembled && !saveDyingTrash;
        var pairWithWildfire = canStartHeat && wildfireReady && !wildfireUp
            && (window.RemainingWeaveCapacity >= 2 || window.SecondHalfOpen);
        var standaloneHeat = canStartHeat && !wildfireReady && !reserveHeat;
        var forecastNextGcd = preventBatteryOvercap || canReassemble || standaloneHeat;
        var enemies = frame.Entities.Span;
        var coverage = forecastNextGcd || pairWithWildfire
            ? MeasureCurrentCone(frame, attack, enemies) : default;
        var nextGcdMs = window.GcdRemainingMs ?? MachinistJobFacts.BaseGcdMs;
        var nextGcd = forecastNextGcd ? SelectGcd(frame, attack, coverage, enemies, in strategy, in pack, saveBurst, wildfireBossOnly, nextGcdMs) : null;
        if (preventBatteryOvercap && !saveDyingTrash && battery + BatteryGain(nextGcd) > MachinistJobFacts.GaugeMax)
            return Self(MachinistActions.Robot);

        // 五发短 GCD 会占满 7.5 秒；从下一发战技开始计算，不能只看当前插槽前的工具状态。
        var heatDeadlineMs = nextGcdMs + HeatSequenceMs
            + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
        var comboDuringHeat = !coverage.IsPack && ComboExpiresBy(frame, heatDeadlineMs);
        // 野火可把一层钻头留作第六发，但不能把空气锚、飞锯和掘地预备压到过热之后。
        if (pairWithWildfire && !comboDuringHeat && !FixedToolReadyBy(frame, nativeTarget, coverage.IsPack, heatDeadlineMs))
            return IntentBuild.Ogcd(MachinistActions.Wildfire.Key);

        var willStandaloneHeat = false;
        if (standaloneHeat && !IsTool(nextGcd) && !comboDuringHeat)
        {
            var nextHeatGcd = PickOverheatGcd(frame, attack, coverage, enemies, nextGcdMs);
            var needsChargeDrain = nextHeatGcd == MachinistActions.HeatShot
                && ((firstReady && ShouldDrainBeforeOverheat(first))
                    || (secondReady && ShouldDrainBeforeOverheat(second)));
            willStandaloneHeat = nextHeatGcd == MachinistActions.HeatShot;
            if (!needsChargeDrain && (nextHeatGcd is null || PickTool(frame, attack, coverage, in strategy, in pack, saveBurst, wildfireBossOnly, heatDeadlineMs, reassembled: false) is null))
                return Self(MachinistActions.Hypercharge);
        }

        if (canReassemble && (!coverage.IsPack || !fullMetal) && ReassembleTargetReady(frame, attack, coverage, nextGcd))
            return Self(MachinistActions.Reassemble);

        firstReady &= CanSpendChargeShot(first, in strategy, wildfireUp, overheated, poolForWildfire, willStandaloneHeat);
        secondReady &= CanSpendChargeShot(second, in strategy, wildfireUp, overheated, poolForWildfire, willStandaloneHeat);
        if (firstReady && (!secondReady || CompareCharge(first!.Value, second!.Value) >= 0))
            return IntentBuild.Ogcd(MachinistActions.Gauss.Key);
        return secondReady ? IntentBuild.Ogcd(MachinistActions.Ricochet.Key) : ResolverResult.NoDecision;
    }

    private void ResetExecutionMemory()
    {
        _wildfireTarget = null;
        _wildfireUntilMs = 0;
        _countdownReassembleHoldUntilMs = 0;
        _combatStartSampledAtMs = long.MinValue;
        _packMetricsSampledAtMs = long.MinValue;
        _packMetricsSessionId = 0;
        _packMetricsEntities = default;
        _packMetricsTargetId = 0;
        _packMetrics = default;
        Heat = 0;
        Battery = 0;
        OverheatRemainingMs = 0;
        QueenRemainingMs = 0;
        WildfireRemainingMs = 0;
        WildfireCooldownMs = 0;
        DrillCooldownMs = 0;
        Trace.Clear();
    }

    private void UpdateDebugTelemetry(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Machinist;
        Heat = gauge?.Heat ?? 0;
        Battery = gauge?.Battery ?? 0;
        OverheatRemainingMs = gauge is { IsOverheated: true } ? Math.Max(0, gauge.Value.OverheatRemainingMs) : 0;
        QueenRemainingMs = gauge is { IsRobotActive: true } ? Math.Max(0, gauge.Value.RobotRemainingMs) : 0;
        WildfireRemainingMs = frame.Header.SampledAtMs < _wildfireUntilMs
            ? _wildfireUntilMs - frame.Header.SampledAtMs
            : 0;
        WildfireCooldownMs = Math.Max(0, FrameQuery.Action(frame, MachinistActions.Wildfire.Key)?.CooldownRemainingMs ?? 0);
        DrillCooldownMs = Math.Max(0, FrameQuery.Action(frame, MachinistActions.Drill.Key)?.CooldownRemainingMs ?? 0);
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private MachinistStrategyContext CreateStrategyContext(ICombatFrame frame, in AttackContext attack, long forecastLeadMs = 0)
        => new(frame, _timeline, GetTimelineNowMs(frame), attack.Target.ObjectId, attack.Target.DataId, forecastLeadMs);

    private long GetTimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;
        if (frame.Encounter.CombatElapsedMs is { } elapsed)
            return Math.Max(0, elapsed);
        return _combatStartSampledAtMs == long.MinValue
            ? 0
            : Math.Max(0, frame.Header.SampledAtMs - _combatStartSampledAtMs);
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

    // 选招前复用统一守卫与目标准入；友好机制目标靠原生准入回退建立上下文，具体技能再逐项复核。
    private static bool TryReadAttackContext(ICombatFrame frame, out AttackContext attack)
    {
        attack = default;
        if (!TryReadLevel(frame, out var level)
            || !TargetQuery.TryAttackTarget(frame, out var target, out var nativeTarget, MachinistJobFacts.WeaponRangeYalms))
            return false;

        attack = new(target, level, nativeTarget);
        return true;
    }

    public static bool TryReadLevel(ICombatFrame frame, out byte level)
        => RoutineGuard.TryActiveLevel(frame, JobId.Machinist, MachinistJobFacts.MinLevel, MachinistJobFacts.MaxLevel, out level);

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
        in MachinistConeCoverage coverage, in MachinistStrategyContext strategy,
        in DungeonPackMetrics pack, bool saveBurst, bool wildfireBossOnly, long? forecastMs, bool reassembled)
    {
        if (coverage.IsPack)
            return PickAoeTool(frame, attack, coverage, in strategy, in pack, saveBurst, forecastMs, reassembled);

        var anchorReady = ReadyForGcd(frame, MachinistActions.Anchor, attack.NativeTarget, forecastMs);
        var drillState = FrameQuery.Action(frame, MachinistActions.Drill.Key);
        var drillReady = ReadyForGcd(frame, MachinistActions.Drill, attack.NativeTarget, forecastMs);
        var holdDrillForDungeon = IsDrillHeldForDungeon(pack, saveBurst, attack.Level, reassembled, drillState, forecastMs);
        var deferForImminentSupport = strategy.HasPartyCoordination
            && !reassembled
            && !strategy.InSupportWindow
            && strategy.EffectiveRemainingMs > DowntimeAbilityDumpMs
            && strategy.TimeToNextSupportMs is > 0 and <= SupportLeadDeferMs;
        // 空气锚先开启 40 秒复唱并获取电能；未升级的热弹仍排在钻头之后。
        if (anchorReady && attack.Level >= MachinistJobFacts.AirAnchorLevel
            && !(deferForImminentSupport && strategy.TimeToNextSupportMs <= 3_500))
            return MachinistActions.Anchor;
        if (drillReady && !holdDrillForDungeon && !deferForImminentSupport
            && (attack.Level < MachinistJobFacts.AirAnchorLevel || drillState?.CurrentCharges >= 2))
            return MachinistActions.Drill;
        if (anchorReady && !(deferForImminentSupport && strategy.TimeToNextSupportMs <= 3_500))
            return MachinistActions.Anchor;
        if (ReadyForGcd(frame, MachinistActions.Excavator, attack.NativeTarget, forecastMs)
            && HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady, forecastMs ?? 0)
            && !(deferForImminentSupport
                && (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.ExcavatorReady) ?? 0)
                    > (forecastMs ?? 0) + strategy.TimeToNextSupportMs + NormalGcdMs(frame)))
            return MachinistActions.Excavator;
        if (ReadyForGcd(frame, MachinistActions.ChainSaw, attack.NativeTarget, forecastMs)
            && !(deferForImminentSupport && strategy.TimeToNextSupportMs <= 3_500))
            return MachinistActions.ChainSaw;
        if (!drillReady || holdDrillForDungeon)
            return null;

        // 钻头在不影响开场或即将溢出大段复唱的前提下，顺延进即将到来的 2m 团辅窗。
        if (deferForImminentSupport)
            return null;

        // 2 层钻头在不触及满层溢出的前提下，将第 1 层顺延进即将到来的 2m 团辅窗。
        if (strategy.HasPartyCoordination
            && attack.Level >= MachinistJobFacts.EnhancedDrillLevel
            && !reassembled
            && !strategy.InSupportWindow
            && strategy.EffectiveRemainingMs > DowntimeAbilityDumpMs
            && strategy.TimeToNextSupportMs is > 0 and <= DrillPoolWindowMs
            && drillState is { CurrentCharges: 1, NextChargeRemainingMs: { } nextDrillMs }
            && nextDrillMs > (forecastMs ?? 0) + DrillNearCapMs)
        {
            return null;
        }

        // 无团辅配合（单人／四人本 Boss）时，若野火即将转好且不会引发钻头充能溢出，保留最后 1 层钻头进野火。
        if (!strategy.HasPartyCoordination
            && !frame.BurstDisabled
            && !(pack.IsDungeonTrash && saveBurst && pack.IsDyingPack())
            && attack.Level >= MachinistJobFacts.EnhancedDrillLevel
            && !reassembled
            && strategy.TimelineBurstAllowed
            && strategy.EffectiveRemainingMs > DowntimeAbilityDumpMs
            && (attack.Target.IsBoss == true || !wildfireBossOnly)
            && drillState is { CurrentCharges: 1, NextChargeRemainingMs: { } nextWildfireDrillMs }
            && FrameQuery.Action(frame, MachinistActions.Wildfire.Key) is
                { Availability: Availability.Available, IsUnlocked: true, ResolvedId: MachinistJobFacts.Wildfire, CooldownRemainingMs: > 0 and <= 15_000 } wildfireState
            && AcceptsTarget(wildfireState, attack.NativeTarget)
            && wildfireState.CooldownRemainingMs.Value + DowntimeWildfireMinMs <= strategy.EffectiveRemainingMs
            && nextWildfireDrillMs > (forecastMs ?? 0) + wildfireState.CooldownRemainingMs.Value + HeatSequenceMs)
        {
            return null;
        }

        return MachinistActions.Drill;
    }

    private static ActionCatalogEntry? PickAoeTool(ICombatFrame frame, in AttackContext attack,
        in MachinistConeCoverage coverage, in MachinistStrategyContext strategy,
        in DungeonPackMetrics pack, bool saveBurst, long? forecastMs, bool reassembled)
    {
        var nativeTarget = attack.NativeTarget;
        bool Available(ActionCatalogEntry entry) => ReadyForGcd(frame, entry, nativeTarget, forecastMs);

        if (HasSelfStatus(frame, MachinistJobFacts.ExcavatorReady, forecastMs ?? 0) && Available(MachinistActions.Excavator))
            return MachinistActions.Excavator;
        if (Available(MachinistActions.ChainSaw))
            return MachinistActions.ChainSaw;

        var saveDyingTrash = pack.IsDungeonTrash && saveBurst && pack.IsDyingPack();
        var skipBioblaster = strategy.IsDotBlacklisted
            || strategy.EffectiveRemainingMs <= DowntimeBioblasterSkipMs
            || saveDyingTrash
            || (pack.IsDungeonTrash && saveBurst && pack.IsDyingPack(maxSingleHp: 30f, maxPackAvgHp: 35f));
        if (!reassembled && !skipBioblaster
            && TargetQuery.CanReach(frame, MachinistActions.Bioblaster.Key, attack.Target, MachinistJobFacts.AoeRangeYalms)
            && coverage.NeedsBioblaster(forecastMs ?? 0)
            && Available(MachinistActions.Bioblaster))
            return MachinistActions.Bioblaster;

        // 空气锚提供 20 电能并开启下一轮 40 秒复唱，AoE也排在填充之前。
        if (Available(MachinistActions.Anchor)
            && FrameQuery.Action(frame, MachinistActions.Anchor.Key)?.ResolvedId == MachinistJobFacts.AirAnchor)
            return MachinistActions.Anchor;

        var drillState = FrameQuery.Action(frame, MachinistActions.Drill.Key);
        if (IsDrillHeldForDungeon(pack, saveBurst, attack.Level, reassembled, drillState, forecastMs))
            return null;

        var fillerPotency = coverage.Hits * (attack.Level >= MachinistJobFacts.ScattergunLevel
            ? MachinistJobFacts.ScattergunPotency : MachinistJobFacts.SpreadPotency);
        // 时间轴禁止毒菌或即将停手时，不再为毒菌保留共享充能。
        return (reassembled && !IsBaseSpread(frame)
            || (skipBioblaster || !Unlocked(frame, MachinistActions.Bioblaster)) && MachinistJobFacts.ToolPotency >= fillerPotency)
            && Available(MachinistActions.Drill)
                ? MachinistActions.Drill : null;
    }

    private static bool IsDrillHeldForDungeon(in DungeonPackMetrics pack, bool saveBurst, byte level,
        bool reassembled, ActionStateSnapshot? drillState, long? forecastMs) =>
        pack.IsDungeonTrash
        && saveBurst
        && level >= MachinistJobFacts.EnhancedDrillLevel
        && !reassembled
        && drillState is { MaximumCharges: >= 2, CurrentCharges: < 2 } drill
        && (drill.NextChargeRemainingMs ?? long.MaxValue) > (forecastMs ?? 0) + DrillNearCapMs;

    private static bool ReassembleTargetReady(ICombatFrame frame, in AttackContext attack,
        in MachinistConeCoverage coverage, ActionCatalogEntry? nextGcd)
    {
        if (coverage.IsPack)
            return (nextGcd == MachinistActions.Spread && IsBaseSpread(frame))
                || (IsTool(nextGcd) && nextGcd != MachinistActions.Bioblaster);
        if (attack.Level < MachinistJobFacts.AirAnchorLevel && Unlocked(frame, MachinistActions.Drill))
            return nextGcd == MachinistActions.Drill;
        return IsTool(nextGcd) || (attack.Level < MachinistJobFacts.AirAnchorLevel && nextGcd == MachinistActions.Clean);
    }

    private static bool ReadyForGcd(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget, long? forecastMs)
        => forecastMs is { } at ? ReadyBy(frame, entry, at, nativeTarget) : Ready(frame, entry, nativeTarget);

    private static bool ReadyBy(ICombatFrame frame, ActionCatalogEntry entry, long deadlineMs, ulong? nativeTarget,
        bool requireResources = true)
        => ActionReadyQuery.TryReadyByResolved(
                FrameQuery.Action(frame, entry.Key), entry, deadlineMs, frame.AoeDisabled,
                out var actual, nativeTarget, requireResources)
            && MachinistActions.Accepts(entry, actual);

    private static bool Unlocked(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget = null)
        => ActionReadyQuery.TryUnlockedResolved(FrameQuery.Action(frame, entry.Key), out var actual, nativeTarget)
            && MachinistActions.Accepts(entry, actual);

    private static bool IsBaseSpread(ICombatFrame frame) =>
        FrameQuery.Action(frame, MachinistActions.Spread.Key)?.ResolvedId == MachinistJobFacts.SpreadShot;

    private static bool CanUseSpread(ICombatFrame frame, bool reassembled)
    {
        if (IsBaseSpread(frame))
            return true;

        // 整备请求到状态出现之间也先拦住霰弹枪。
        var applicationWindowMs = (frame.ExecutionWindow.WeaveLockBudgetMs ?? 600)
            + (frame.ExecutionWindow.EstimatedLatencyMs ?? 0) + (frame.ExecutionWindow.SafetyMarginMs ?? 0);
        return !reassembled && !FrameQuery.RecentlyUsedAction(frame, MachinistActions.Reassemble.Key, applicationWindowMs);
    }

    private DungeonPackMetrics MeasurePack(ICombatFrame frame, in EntitySnapshot target)
    {
        if (!DungeonTrashQuery.IsDungeonTrash(frame, in target))
            return new(false, 0, 100f, 100f);

        var sampledAtMs = frame.Header.SampledAtMs;
        var sessionId = frame.Header.RuntimeSessionId;
        if (sampledAtMs == _packMetricsSampledAtMs
            && sessionId == _packMetricsSessionId
            && target.ObjectId == _packMetricsTargetId
            && _packMetricsEntities.Equals(frame.Entities))
        {
            return _packMetrics;
        }

        _packMetrics = DungeonTrashQuery.Measure(frame, in target);
        _packMetricsSampledAtMs = sampledAtMs;
        _packMetricsSessionId = sessionId;
        _packMetricsEntities = frame.Entities;
        _packMetricsTargetId = target.ObjectId;
        return _packMetrics;
    }

    // 提交前按当前帧重查动作，预测窗口不会把复唱或资源状态当成已就绪；12m 扇形技能必须复核射程与原生可达性。
    private bool IsAoeDecisionReady(ICombatFrame frame, in AoeTargetingDecision decision, bool saveBurst)
    {
        var key = decision.ActionKey;
        if (!FrameQuery.TryFindEntity(frame, decision.ObjectId, out var target))
            return false;

        var isCone = key == MachinistActions.Spread.Key
            || key == MachinistActions.Bioblaster.Key
            || key == MachinistActions.Crossbow.Key;
        var maxRange = isCone ? MachinistJobFacts.AoeRangeYalms : MachinistJobFacts.WeaponRangeYalms;
        if (!TargetQuery.CanReach(frame, key, in target, maxRange))
            return false;

        if (key == MachinistActions.Bioblaster.Key && saveBurst)
        {
            var pack = MeasurePack(frame, in target);
            if (pack.IsDungeonTrash && pack.IsDyingPack(maxSingleHp: 30f, maxPackAvgHp: 35f))
                return false;
        }

        var reassembled = HasSelfStatus(frame, MachinistJobFacts.Reassembled);
        if (key == MachinistActions.Spread.Key && !CanUseSpread(frame, reassembled))
            return false;
        if (reassembled)
        {
            if (key == MachinistActions.Bioblaster.Key)
                return false;

            // 选优建议有缓存，整备期间提交低等级散射前重新检查候选方向的覆盖。
            if (key == MachinistActions.Spread.Key
                && (!MachinistAoe.TryAim(frame.Player, target, out var cone)
                    || !MachinistAoe.MeasureCone(frame, target, frame.Entities.Span, cone, measureDots: false).IsPack))
                return false;
        }

        var nativeTarget = target.IsHostile == true ? null : (ulong?)target.ObjectId;
        var entries = MachinistActions.Catalog.Entries;
        for (var i = 0; i < entries.Count; i++)
            if (entries[i].Key == key)
                return entries[i].Kind == ActionKind.Gcd && Ready(frame, entries[i], nativeTarget);
        return false;
    }

    private static bool Ready(ICombatFrame frame, ActionCatalogEntry entry, ulong? nativeTarget = null)
        => Ready(FrameQuery.Action(frame, entry.Key), entry, nativeTarget, frame.AoeDisabled);

    private static bool Ready(ActionStateSnapshot? state, ActionCatalogEntry entry, ulong? nativeTarget = null, bool aoeDisabled = false)
        => ActionReadyQuery.TryReadyResolved(state, entry, aoeDisabled, out var actual)
            && MachinistActions.Accepts(entry, actual)
            && AcceptsTarget(state, nativeTarget);

    private static bool AcceptsTarget(ActionStateSnapshot? state, ulong? nativeTarget)
        => ActionReadyQuery.AcceptsNativeTarget(state, nativeTarget);

    private static bool ShouldDrainBeforeOverheat(ActionStateSnapshot? state)
        => state is { CurrentCharges: > 1 };

    private static bool CanSpendChargeShot(
        ActionStateSnapshot? state,
        in MachinistStrategyContext strategy,
        bool wildfireUp,
        bool overheated,
        bool poolForWildfire,
        bool willStandaloneHeat)
    {
        if (state is not { CurrentCharges: { } charges, MaximumCharges: { } maxCharges } snapshot)
            return !poolForWildfire;

        if (!strategy.HasPartyCoordination)
            return !poolForWildfire || charges is not 1;

        if (wildfireUp || overheated || strategy.InSupportWindow
            || strategy.TimeToNextSupportMs > ChargeShotPoolWindowMs
            || strategy.EffectiveRemainingMs <= DowntimeAbilityDumpMs)
            return true;

        if (charges >= maxCharges || (charges >= maxCharges - 1 && (snapshot.NextChargeRemainingMs ?? long.MaxValue) <= ChargeShotNearCapMs))
            return true;

        return willStandaloneHeat && ShouldDrainBeforeOverheat(state);
    }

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
