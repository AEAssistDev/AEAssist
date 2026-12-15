using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Dancer.DancerActions;
using static AEAssist4.Jobs.Dancer.DancerJobFacts;

namespace AEAssist.ACR.DancerAI;

/// <summary>按舞步状态机、灵光/幻扇蓄能、技巧爆发窗口与时间轴前瞻选择零分配舞者动作。</summary>
internal sealed class DancerPolicy(ICombatTimeline? timelineSource = null)
{
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 5_000;
    private const long DowntimeDanceHoldMs = 14_000;
    private const long UrgentProcMs = 4_500;
    private const long ComboUrgentMs = 4_500;
    private const long StandardHoldBeforeTechMs = 6_500;
    private const byte EspritSpendOutsideBurst = 80;
    private const long ImprovisedFinishBeforeExpireMs = 1_800;
    private const long ImprovisationDoubleWeaveGcdMs = 1_300;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private long _packMetricsSampledAtMs = long.MinValue;
    private ulong _packMetricsSessionId;
    private ReadOnlyMemory<EntitySnapshot> _packMetricsEntities;
    private ulong _packMetricsTargetId;
    private DungeonPackMetrics _packMetrics;
    private long _raidCacheSampledAtMs = long.MinValue;
    private ulong _raidCacheSessionId;
    private ReadOnlyMemory<StatusSnapshot> _raidCacheStatuses;
    private ulong _raidCacheTargetId;
    private long _raidCacheRemainingMs;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte Esprit { get; private set; }
    public byte Feathers { get; private set; }
    public byte CompletedSteps { get; private set; }
    public bool IsDancing { get; private set; }
    public uint NextStepActionId { get; private set; }
    public bool HasDancePartner { get; private set; }
    public long StandardFinishRemainingMs { get; private set; }
    public long TechnicalFinishRemainingMs { get; private set; }
    public long TechnicalStepCooldownMs { get; private set; }
    public long DevilmentRemainingMs { get; private set; }
    public long DevilmentCooldownMs { get; private set; }
    public long FlourishCooldownMs { get; private set; }

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _packMetricsSampledAtMs = long.MinValue;
        _packMetricsSessionId = 0;
        _packMetricsEntities = default;
        _packMetricsTargetId = 0;
        _packMetrics = default;
        _raidCacheSampledAtMs = long.MinValue;
        _raidCacheSessionId = 0;
        _raidCacheStatuses = default;
        _raidCacheTargetId = 0;
        _raidCacheRemainingMs = 0;
        Esprit = 0;
        Feathers = 0;
        CompletedSteps = 0;
        IsDancing = false;
        NextStepActionId = 0;
        HasDancePartner = false;
        StandardFinishRemainingMs = 0;
        TechnicalFinishRemainingMs = 0;
        TechnicalStepCooldownMs = 0;
        DevilmentRemainingMs = 0;
        DevilmentCooldownMs = 0;
        FlourishCooldownMs = 0;
        Trace.Clear();
    }

    public void Observe(ICombatFrame frame)
    {
        _timeline.Refresh(timelineSource);
        var inCombat = frame.Encounter.InCombat == true;
        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;

        var gauge = frame.JobGauge?.Dancer;
        Esprit = gauge?.Esprit ?? 0;
        Feathers = gauge?.Feathers ?? 0;
        CompletedSteps = gauge?.CompletedSteps ?? 0;
        IsDancing = gauge?.IsDancing ?? false;
        NextStepActionId = gauge?.NextStepActionId ?? 0;
        HasDancePartner = HasStatus(frame, ClosedPositionStatus);
        StandardFinishRemainingMs = Math.Max(0, Remaining(frame, StandardFinishStatus));
        TechnicalFinishRemainingMs = Math.Max(0, Remaining(frame, TechnicalFinishStatus));
        TechnicalStepCooldownMs = Math.Max(0, FrameQuery.Action(frame, TechnicalStep.Key)?.CooldownRemainingMs ?? 0);
        DevilmentRemainingMs = Math.Max(0, Remaining(frame, DevilmentStatus));
        DevilmentCooldownMs = Math.Max(0, FrameQuery.Action(frame, Devilment.Key)?.CooldownRemainingMs ?? 0);
        FlourishCooldownMs = Math.Max(0, FrameQuery.Action(frame, Flourish.Key)?.CooldownRemainingMs ?? 0);
    }

    public ResolverResult Pull(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = PickPull(frame, context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Pull, "dnc-pull", in result);
        return result;
    }

    public ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var autoPartner = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoPartner, true);
        var autoImprovisation = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoImprovisation, true);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DancerSettings.DungeonSaveBurst, true);
        var result = PickOgcd(frame, autoPartner: autoPartner, autoImprovisation: autoImprovisation, autoInterrupt: false, allowIdle: true, saveBurst: saveBurst);
        if (result.Outcome != ResolverOutcome.Execute || !result.Intent.AllowIdleOgcd)
            return ResolverResult.NoDecision;

        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Always, "dnc-idle-ogcd", in result);
        return result;
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var autoPartner = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoPartner, true);
        var autoImprovisation = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoImprovisation, true);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DancerSettings.DungeonSaveBurst, true);
        var result = TrySuggested(frame, ActionKind.Gcd, autoPartner, autoImprovisation, autoInterrupt: false, saveBurst, out var suggested)
            ? suggested
            : PickGcd(frame, saveBurst: saveBurst);
        if (result.Outcome == ResolverOutcome.NoDecision
            && frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
        {
            var idle = PickOgcd(frame, autoPartner: autoPartner, autoImprovisation: autoImprovisation, autoInterrupt: false, allowIdle: true, saveBurst: saveBurst);
            if (idle.Outcome == ResolverOutcome.Execute)
                result = ResolverResult.Execute(idle.Intent with { AllowIdleOgcd = true });
        }

        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "dnc-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var autoPartner = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoPartner, true);
        var autoImprovisation = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoImprovisation, true);
        var autoInterrupt = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoInterrupt, true);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DancerSettings.DungeonSaveBurst, true);
        var result = TrySuggested(frame, ActionKind.Ogcd, autoPartner, autoImprovisation, autoInterrupt, saveBurst, out var suggested)
            ? suggested
            : PickOgcd(frame, autoPartner: autoPartner, autoImprovisation: autoImprovisation, autoInterrupt: autoInterrupt, saveBurst: saveBurst);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "dnc-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, bool autoPartner, bool autoImprovisation, bool autoInterrupt, bool saveBurst, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !DancerTargeting.CanAim(frame, candidate, advice.ActionKey))
        {
            return false;
        }

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, candidate, saveBurst: saveBurst)
            : PickOgcd(frame, candidate, autoPartner, autoImprovisation, autoInterrupt, saveBurst: saveBurst);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    private static ResolverResult PickPull(ICombatFrame frame, IResolverContext? context)
    {
        if (!TryState(frame, out var level, out var gauge)
            || frame.Encounter.InCombat == true
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || frame.Player.IsDead == true
            || frame.Encounter.IsBetweenAreas == true
            || frame.Encounter.DutyState == DutyState.Complete)
        {
            return ResolverResult.NoDecision;
        }

        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.DancerImprovisationStatus) is { } channelHold)
            return channelHold;

        if (SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoPartner, true)
            && level >= ClosedPositionLevel
            && !gauge.IsDancing
            && !HasStatus(frame, ClosedPositionStatus)
            && (frame.ExecutionWindow.CanSubmitOgcd || frame.ExecutionWindow.CanSubmitIdleOgcd)
            && Ready(frame, ClosedPosition)
            && BestPartner(frame) is { } partnerId)
        {
            return ResolverResult.Execute(
                IntentBuild.Ogcd(ClosedPosition.Key, target: ActionTarget.ForObjectId(partnerId)).Intent with { AllowIdleOgcd = true });
        }

        if (gauge.IsDancing && frame.ExecutionWindow.CanSubmitGcd)
        {
            var isTechnical = HasStatus(frame, TechnicalStepStatus) || gauge.CompletedSteps > StandardStepsRequired;
            var requiredSteps = isTechnical ? TechnicalStepsRequired : StandardStepsRequired;
            if (gauge.CompletedSteps < requiredSteps
                && StepAction(gauge.NextStepActionId) is { } step
                && Ready(frame, step))
            {
                return SelfGcd(step);
            }
        }

        if (SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoPreDance, false)
            && !gauge.IsDancing
            && !frame.AoeDisabled
            && level >= StandardStepLevel
            && Remaining(frame, StandardFinishStatus) <= 15_000
            && frame.ExecutionWindow.CanSubmitGcd
            && CanStartStandardStep(frame))
        {
            return SelfGcd(StandardStep);
        }

        return ResolverResult.NoDecision;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null, bool forecast = false, bool saveBurst = true)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack && !FrameQuery.IsCurrentTargetInCombat(frame))
            return ResolverResult.NoDecision;

        // 1. 起舞状态机优先于一切普通战技：跳舞中绝对禁止插出普通战技。
        if (gauge.IsDancing)
            return PickDanceGcd(frame, gauge, forecast);

        // 即兴表演通道引导期间：若可经空闲能力技收尾则让位 IdleOgcd；否则阻断常规战技避免打断引导。
        if (!forecast && ChannelGuard.HoldIfChanneling(frame, ChannelGuard.DancerImprovisationStatus) is { } channelHold)
        {
            return PickImprovisedFinish(frame) is not null
                && frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false }
                    ? ResolverResult.NoDecision
                    : channelHold;
        }

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
        var downtimeDanceHold = nextDowntimeInMs is > 0 and <= DowntimeDanceHoldMs;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);

        var nextGcdMs = Math.Max(0, forecast ? frame.ExecutionWindow.GcdRemainingMs ?? 0 : 0);
        var techBuffLeft = Remaining(frame, TechnicalFinishStatus);
        var devilmentLeft = Remaining(frame, DevilmentStatus);
        var allyRaidBuffLeft = ReadRaidBuffRemainingCached(frame, target.ObjectId);
        var inBurst = techBuffLeft > nextGcdMs || devilmentLeft > nextGcdMs || allyRaidBuffLeft > nextGcdMs;

        var rawTechCd = TechnicalCooldown(frame);
        var techCd = EffectiveTechnicalCooldown(rawTechCd, nowMs, fightRemainingMs);
        var targetInFinishRange = IsInFinishRange(frame, in target);
        var selfHits = frame.AoeDisabled ? 1 : TargetQuery.CountHostileInCircle(frame.Entities.Span, frame.Player.PositionYalms, AoeSelfRadius);
        var aoeFiller = !frame.AoeDisabled && level >= WindmillLevel && selfHits >= 2;
        var pack = MeasurePack(frame, in target);
        var saveDying = IsDyingDungeonPackOrBoss(frame, in target, in pack, saveBurst, fightRemainingMs);

        // 2. 临期高威预备抢救（防止 proc 过期）
        var starfallLeft = Remaining(frame, FlourishingStarfallStatus);
        if (starfallLeft > nextGcdMs && starfallLeft <= UrgentProcMs && ReadyOnTarget(frame, StarfallDance, in target, native, forecast))
            return Hit(StarfallDance);

        var tillanaLeft = Remaining(frame, FlourishingFinishStatus);
        if (tillanaLeft > nextGcdMs && tillanaLeft <= UrgentProcMs && targetInFinishRange
            && PickTillana(frame, forecast) is { } urgentTillana)
            return SelfGcd(urgentTillana);

        var dawnLeft = DanceOfTheDawnRemaining(frame);
        if (level >= DanceOfTheDawnLevel && gauge.Esprit >= EspritCost
            && dawnLeft > nextGcdMs && dawnLeft <= UrgentProcMs
            && PickDanceOfTheDawn(frame, in target, native, forecast) is { } urgentDawn)
            return Hit(urgentDawn);

        var finishingMoveLeft = Remaining(frame, FinishingMoveReadyStatus);
        if (finishingMoveLeft > nextGcdMs && finishingMoveLeft <= UrgentProcMs && targetInFinishRange
            && PickFinishingMove(frame, forecast) is { } urgentFinishing)
            return SelfGcd(urgentFinishing);

        var lastDanceLeft = Remaining(frame, LastDanceReadyStatus);
        if (lastDanceLeft > nextGcdMs && lastDanceLeft <= UrgentProcMs && ReadyOnTarget(frame, LastDance, in target, native, forecast))
            return Hit(LastDance);

        // 3. 技巧舞步（120s 团辅）：存在可用目标、场上无同职技巧舞步结束覆盖且未受时间轴/停手/残血小怪抑制时优先开启
        if (!frame.BurstDisabled && !frame.AoeDisabled && !timelineBurstHold && !downtimeDanceHold && !saveDying
            && fightRemainingMs > 12_000 && targetInFinishRange
            && !HasActivePartyTechnicalFinish(frame)
            && CanStartTechnicalStep(frame, forecast))
            return SelfGcd(TechnicalStep);

        // 4. 满级爆发期核心循环：拂晓舞 -> 提拉纳（防灵光溢出） -> 流星舞 -> 结束动作 -> 剑舞 -> 落幕舞
        if (level >= DanceOfTheDawnLevel && gauge.Esprit >= EspritCost && dawnLeft > nextGcdMs
            && PickDanceOfTheDawn(frame, in target, native, forecast) is { } dawn)
            return Hit(dawn);

        if (tillanaLeft > nextGcdMs && targetInFinishRange
            && (gauge.Esprit <= EspritCap - TillanaEspritGain || fightEnding || downtimeImminent)
            && PickTillana(frame, forecast) is { } tillana)
            return SelfGcd(tillana);

        if (starfallLeft > nextGcdMs && ReadyOnTarget(frame, StarfallDance, in target, native, forecast))
            return Hit(StarfallDance);

        if (tillanaLeft > nextGcdMs && gauge.Esprit >= EspritCost && PickSaberDance(frame, in target, native, forecast) is { } preTillanaSaber)
            return Hit(preTillanaSaber);

        if (tillanaLeft > nextGcdMs && targetInFinishRange && PickTillana(frame, forecast) is { } tillanaFallback)
            return SelfGcd(tillanaFallback);

        if (finishingMoveLeft > nextGcdMs && targetInFinishRange && !saveDying
            && (inBurst || fightEnding || downtimeImminent || techCd > StandardHoldBeforeTechMs || frame.BurstDisabled)
            && PickFinishingMove(frame, forecast) is { } finishingMove)
        {
            // 结束动作会重新授予落幕舞。先消耗上一次标准舞步留下的预备，临期抢救仍走上方分支。
            if (lastDanceLeft > nextGcdMs && Math.Min(fightRemainingMs, nextDowntimeInMs) > nextGcdMs + BaseGcdMs
                && ReadyOnTarget(frame, LastDance, in target, native, forecast))
                return Hit(LastDance);
            return SelfGcd(finishingMove);
        }

        // 5. 剑舞：防溢出（>= 80）、爆发期内（>= 50）或终战/停手倾泻
        if (level >= SaberDanceLevel && gauge.Esprit >= EspritCost
            && (gauge.Esprit >= EspritSpendOutsideBurst || inBurst || fightEnding || downtimeImminent
                || frame.BurstDisabled && gauge.Esprit >= 70)
            && PickSaberDance(frame, in target, native, forecast) is { } saber)
            return Hit(saber);

        // 6. 落幕舞：优先留在团辅内，或不覆盖下次标准舞步/结束动作
        if (lastDanceLeft > nextGcdMs
            && (inBurst || fightEnding || downtimeImminent || frame.BurstDisabled
                || techCd > StandardHoldBeforeTechMs + 2_500 || lastDanceLeft <= techCd + 7_000)
            && ReadyOnTarget(frame, LastDance, in target, native, forecast))
            return Hit(LastDance);

        // 7. 标准舞步（30s）：不挤占即将到来的技巧舞步、不砸在残血小怪/极残血四人本 Boss 上且终战前有足够时间跳完时使用
        if (!frame.AoeDisabled && targetInFinishRange && finishingMoveLeft <= nextGcdMs && !saveDying
            && fightRemainingMs > 6_500 && (nextDowntimeInMs == long.MaxValue || nextDowntimeInMs > 6_500)
            && (frame.BurstDisabled || techCd > StandardHoldBeforeTechMs || fightRemainingMs <= 12_000)
            && CanStartStandardStep(frame, forecast))
            return SelfGcd(StandardStep);

        // 8. 临期对称/非对称触发与连击续段
        var flowLeft = MaxStatusRemaining(frame, SilkenFlowStatus, FlourishingFlowStatus);
        var symmetryLeft = MaxStatusRemaining(frame, SilkenSymmetryStatus, FlourishingSymmetryStatus);
        if (flowLeft > nextGcdMs && flowLeft <= UrgentProcMs)
        {
            if (aoeFiller && Ready(frame, Bloodshower, null, forecast))
                return SelfGcd(Bloodshower);
            if (ReadyOnTarget(frame, Fountainfall, in target, native, forecast))
                return Hit(Fountainfall);
        }

        if (symmetryLeft > nextGcdMs && symmetryLeft <= UrgentProcMs)
        {
            if (aoeFiller && Ready(frame, RisingWindmill, null, forecast))
                return SelfGcd(RisingWindmill);
            if (ReadyOnTarget(frame, ReverseCascade, in target, native, forecast))
                return Hit(ReverseCascade);
        }

        if (ComboRemainingMs(frame, nextGcdMs) is > 0 and <= ComboUrgentMs
            && PickComboFinisher(frame, aoeFiller, selfHits, in target, native, forecast) is { } urgentCombo)
            return urgentCombo.TargetCompatibility == ActionTargetCompatibility.Self ? SelfGcd(urgentCombo) : Hit(urgentCombo);

        // 9. 常规触发（高威力优先）与 1-2 连击填充
        if (flowLeft > nextGcdMs)
        {
            if (aoeFiller && Ready(frame, Bloodshower, null, forecast))
                return SelfGcd(Bloodshower);
            if (ReadyOnTarget(frame, Fountainfall, in target, native, forecast))
                return Hit(Fountainfall);
        }

        if (symmetryLeft > nextGcdMs)
        {
            if (aoeFiller && Ready(frame, RisingWindmill, null, forecast))
                return SelfGcd(RisingWindmill);
            if (ReadyOnTarget(frame, ReverseCascade, in target, native, forecast))
                return Hit(ReverseCascade);
        }

        if (PickComboFinisher(frame, aoeFiller, selfHits, in target, native, forecast) is { } combo)
            return combo.TargetCompatibility == ActionTargetCompatibility.Self ? SelfGcd(combo) : Hit(combo);

        if (aoeFiller && Ready(frame, Windmill, null, forecast))
            return SelfGcd(Windmill);

        return ReadyOnTarget(frame, Cascade, in target, native, forecast) ? Hit(Cascade) : ResolverResult.NoDecision;
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        bool autoPartner = true, bool autoImprovisation = true, bool autoInterrupt = true, bool allowIdle = false, bool saveBurst = true)
    {
        if (!TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack && !FrameQuery.IsCurrentTargetInCombat(frame))
            return ResolverResult.NoDecision;

        // 跳舞中禁止穿插进攻型能力技（只允许减伤/职能命令）。
        if (gauge.IsDancing)
            return ResolverResult.NoDecision;

        var improvisationLeft = Remaining(frame, ImprovisationStatus);
        var hasTarget = TryAttackTarget(frame, aimedAt, out var target, out var native);

        // 即兴表演生效期间：有可攻击目标时立即转即兴表演结束套盾；停手空窗期则持续引导至临期再结束。
        if (improvisationLeft > 0
            && (hasTarget || improvisationLeft <= ImprovisedFinishBeforeExpireMs)
            && PickImprovisedFinish(frame) is { } improvisedFinish)
        {
            return ResolverResult.Execute(
                IntentBuild.Ogcd(improvisedFinish.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
        }

        // 仍处于即兴表演引导中且尚不能/尚未决定收尾时，阻断其他能力技防止打断引导。
        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.DancerImprovisationStatus) is { } channelHold)
            return channelHold;

        // 1. 战斗中未指定舞伴时优先补上闭式舞姿
        if (autoPartner && level >= ClosedPositionLevel && !HasStatus(frame, ClosedPositionStatus)
            && FrameQuery.ActionReadyForExplicitTarget(frame, ClosedPosition.Key) && BestPartner(frame) is { } partnerId)
        {
            return ResolverResult.Execute(
                IntentBuild.Ogcd(ClosedPosition.Key, target: ActionTarget.ForObjectId(partnerId)).Intent with { AllowIdleOgcd = true });
        }

        // 2. 自动打断敌对可打断读条（25m 伤头）
        if (autoInterrupt
            && (!allowIdle || frame.ExecutionWindow.CanSubmitOgcd)
            && level >= HeadGrazeLevel
            && InterruptQuery.TryInterrupt(frame, HeadGraze, AttackRange) is { } interrupt)
        {
            return interrupt;
        }

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);

        if (!hasTarget)
        {
            if (frame.Encounter.InCombat == true
                && autoImprovisation && !frame.BurstDisabled && level >= ImprovisationLevel
                && frame.Player.IsMoving != true
                && improvisationLeft <= 0
                && Remaining(frame, ImprovisedFinishStatus) <= 0
                && fightRemainingMs > 3_000
                && CanStartImprovisation(frame))
            {
                return ResolverResult.Execute(
                    IntentBuild.Ogcd(Improvisation.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
            }

            return ResolverResult.NoDecision;
        }

        if (allowIdle && !frame.ExecutionWindow.CanSubmitOgcd)
            return ResolverResult.NoDecision;

        var pack = MeasurePack(frame, in target);
        var saveDying = IsDyingDungeonPackOrBoss(frame, in target, in pack, saveBurst, fightRemainingMs);

        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
        var downtimeBurstHold = nextDowntimeInMs is > 0 and <= 12_000;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);

        var techBuffLeft = Remaining(frame, TechnicalFinishStatus);
        var rawTechCd = TechnicalCooldown(frame);
        var techCd = EffectiveTechnicalCooldown(rawTechCd, nowMs, fightRemainingMs);
        var techReadySoon = level >= TechnicalStepLevel && !frame.BurstDisabled && !frame.AoeDisabled
            && !timelineBurstHold && !downtimeBurstHold && !saveDying && rawTechCd <= 4_500 && fightRemainingMs > 12_000;

        // 3. 进攻之探戈：70 级以上严格绑定在技巧舞步结束后的爆发窗内使用
        if (!frame.BurstDisabled && !downtimeBurstHold && !timelineBurstHold && !saveDying && fightRemainingMs > 10_000
            && Ready(frame, Devilment))
        {
            var canDevilment = level < TechnicalStepLevel || frame.AoeDisabled || techBuffLeft > 0 || rawTechCd > 95_000;
            if (canDevilment)
                return SelfOgcd(Devilment);
        }

        // 4. 百花争艳会覆盖已有的扇舞·急预备，先消耗可用的触发。
        var fanDanceReady = Remaining(frame, ThreefoldFanDanceStatus) > 0
            && TargetQuery.CanReach(frame, FanDanceIII.Key, in target, AttackRange)
            && Ready(frame, FanDanceIII, native);
        if (!frame.BurstDisabled && !downtimeImminent && !timelineBurstHold && !saveDying && fightRemainingMs > 8_000
            && !techReadySoon && Ready(frame, Flourish))
            return fanDanceReady ? StrikeOgcd(FanDanceIII) : SelfOgcd(Flourish);

        // 5. 扇舞·终：临期抢救优先；高威扇形（15m），超距或原生不可达时跳过。
        var inBurst = techBuffLeft > 0 || Remaining(frame, DevilmentStatus) > 0
            || ReadRaidBuffRemainingCached(frame, target.ObjectId) > 0;
        var fourfoldLeft = Remaining(frame, FourfoldFanDanceStatus);
        var fanDanceFourReady = fourfoldLeft > 0 && !frame.AoeDisabled
            && (inBurst || fightEnding || downtimeImminent || fourfoldLeft <= UrgentProcMs
                || frame.BurstDisabled || techCd > 10_000 || fourfoldLeft <= techCd + 7_000)
            && TargetQuery.CanReach(frame, FanDanceIV.Key, in target, FanDanceIVRange)
            && Ready(frame, FanDanceIV, native);
        if (fanDanceFourReady && fourfoldLeft <= UrgentProcMs)
            return StrikeOgcd(FanDanceIV);

        // 6. 扇舞·急：先于扇舞·序/破消耗，防止后续幻扇覆盖预备状态
        if (fanDanceReady)
            return StrikeOgcd(FanDanceIII);

        // 7. 4 羽毛防溢出优先倾泻：避免下一发触发战技浪费 50% 幻扇概率
        if (gauge.Feathers >= FeatherCap && PickFeatherSpender(frame, level, in target, native) is { } overcapFan)
            return overcapFan;

        // 8. 常规扇舞·终
        if (fanDanceFourReady)
            return StrikeOgcd(FanDanceIV);

        // 9. 扇舞·序 / 扇舞·破：爆发期或低等级消耗（技巧舞步解锁后平稳期留三扇）
        if (gauge.Feathers > 0 && (inBurst || fightEnding || downtimeImminent
            || frame.BurstDisabled || frame.AoeDisabled || level < TechnicalStepLevel)
            && PickFeatherSpender(frame, level, in target, native) is { } fanSpender)
            return fanSpender;

        // 10. 即兴表演（120s）：在非爆发且静止的干净双插填充窗自动开启，随后由第 2 插槽立刻转为即兴表演结束套团盾
        if (autoImprovisation && !frame.BurstDisabled && level >= ImprovisationLevel
            && frame.Player.IsMoving != true
            && !inBurst && !techReadySoon && techCd > 8_000 && !fightEnding && !downtimeImminent && !saveDying
            && improvisationLeft <= 0 && Remaining(frame, ImprovisedFinishStatus) <= 0
            && frame.ExecutionWindow is
            {
                CanSubmitOgcd: true,
                ConfirmedWeaveCount: 0,
                SubmittedWeaveReservations: 0,
                RemainingWeaveCapacity: >= 2,
                GcdRemainingMs: >= ImprovisationDoubleWeaveGcdMs
            }
            && CanStartImprovisation(frame))
        {
            return SelfOgcd(Improvisation);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult? PickFeatherSpender(ICombatFrame frame, byte level, in EntitySnapshot target, ulong? native)
    {
        if (!frame.AoeDisabled && level >= FanDanceIILevel
            && TargetQuery.CountHostileInCircle(frame.Entities.Span, frame.Player.PositionYalms, AoeSelfRadius) >= 2
            && Ready(frame, FanDanceII))
        {
            return SelfOgcd(FanDanceII);
        }

        if (TargetQuery.CanReach(frame, FanDance.Key, in target, AttackRange)
            && Ready(frame, FanDance, native))
        {
            return StrikeOgcd(FanDance);
        }

        return null;
    }

    private static bool IsDyingDungeonPackOrBoss(
        ICombatFrame frame, in EntitySnapshot target, in DungeonPackMetrics pack, bool saveBurst, long fightRemainingMs)
    {
        if (!saveBurst)
            return false;

        if (pack.IsDungeonTrash)
            return pack.IsDyingPack();

        return frame.Encounter.IsDungeon == true
            && fightRemainingMs == long.MaxValue
            && target.IsDummy != true
            && target.CurrentHp is { } hp
            && target.MaxHp is > 0 and var maxHp
            && hp * 100L <= maxHp * 5L;
    }

    private static ResolverResult PickDanceGcd(ICombatFrame frame, DancerGauge gauge, bool forecast)
    {
        var isTechnical = HasStatus(frame, TechnicalStepStatus) || gauge.CompletedSteps > StandardStepsRequired;
        if (isTechnical)
        {
            if (gauge.CompletedSteps >= TechnicalStepsRequired)
            {
                return (CanFinishDanceInRange(frame) || DanceBuffExpiring(frame, isTechnical: true))
                    && PickTechnicalFinish(frame, forecast) is { } techFinish
                        ? SelfGcd(techFinish) : ResolverResult.NoDecision;
            }
        }
        else if (gauge.CompletedSteps >= StandardStepsRequired)
        {
            return (CanFinishDanceInRange(frame) || DanceBuffExpiring(frame, isTechnical: false))
                && PickStandardFinish(frame, forecast) is { } stdFinish
                    ? SelfGcd(stdFinish) : ResolverResult.NoDecision;
        }

        if (StepAction(gauge.NextStepActionId) is { } step && Ready(frame, step, forecast: forecast))
            return SelfGcd(step);

        return ResolverResult.NoDecision;
    }

    private static bool IsInFinishRange(ICombatFrame frame, in EntitySnapshot target) =>
        frame.Player.PositionYalms is { } playerPos && target.PositionYalms is not null
            ? new AoeCircle(playerPos, FinishRadius).Contains(target)
            : FrameQuery.HitboxDistanceYalms(frame.Player, target) is not > FinishRadius;

    private static bool CanFinishDanceInRange(ICombatFrame frame)
    {
        if (TryAttackTarget(frame, null, out var target, out _) && IsInFinishRange(frame, in target))
            return true;

        return frame.Player.PositionYalms is { } playerPos
            && TargetQuery.CountHostileInCircle(frame.Entities.Span, playerPos, FinishRadius) > 0;
    }

    private static bool DanceBuffExpiring(ICombatFrame frame, bool isTechnical) =>
        Remaining(frame, isTechnical ? TechnicalStepStatus : StandardStepStatus) is > 0 and <= 2_500;

    internal static ActionCatalogEntry? StepAction(uint nextStepActionId) => nextStepActionId switch
    {
        EmboiteId => Emboite,
        EntrechatId => Entrechat,
        JeteId => Jete,
        PirouetteId => Pirouette,
        _ => null
    };

    internal static ActionCatalogEntry? PickStandardFinish(ICombatFrame frame, bool forecast = false)
    {
        if (Ready(frame, DoubleStandardFinish, forecast: forecast))
            return DoubleStandardFinish;
        if (Ready(frame, SingleStandardFinish, forecast: forecast))
            return SingleStandardFinish;
        if (Ready(frame, StandardFinish, forecast: forecast))
            return StandardFinish;

        var state = FrameQuery.Action(frame, StandardStep.Key);
        if (state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true,
                ResolvedId: StandardFinishId or SingleStandardFinishId or DoubleStandardFinishId })
            return StandardStep;

        return null;
    }

    internal static ActionCatalogEntry? PickTechnicalFinish(ICombatFrame frame, bool forecast = false)
    {
        if (Ready(frame, QuadrupleTechnicalFinish, forecast: forecast))
            return QuadrupleTechnicalFinish;
        if (Ready(frame, TripleTechnicalFinish, forecast: forecast))
            return TripleTechnicalFinish;
        if (Ready(frame, DoubleTechnicalFinish, forecast: forecast))
            return DoubleTechnicalFinish;
        if (Ready(frame, SingleTechnicalFinish, forecast: forecast))
            return SingleTechnicalFinish;
        if (Ready(frame, TechnicalFinish, forecast: forecast))
            return TechnicalFinish;

        var state = FrameQuery.Action(frame, TechnicalStep.Key);
        if (state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true,
                ResolvedId: TechnicalFinishId or SingleTechnicalFinishId or DoubleTechnicalFinishId or TripleTechnicalFinishId or QuadrupleTechnicalFinishId })
            return TechnicalStep;

        return null;
    }

    internal static bool CanStartStandardStep(ICombatFrame frame, bool forecast = false) =>
        Ready(frame, StandardStep, forecast: forecast)
        && FrameQuery.Action(frame, StandardStep.Key)?.ResolvedId == StandardStepId;

    internal static bool CanStartTechnicalStep(ICombatFrame frame, bool forecast = false) =>
        Ready(frame, TechnicalStep, forecast: forecast)
        && FrameQuery.Action(frame, TechnicalStep.Key)?.ResolvedId == TechnicalStepId;

    internal static bool CanStartImprovisation(ICombatFrame frame) =>
        Ready(frame, Improvisation)
        && FrameQuery.Action(frame, Improvisation.Key)?.ResolvedId == ImprovisationId;

    internal static ActionCatalogEntry? PickImprovisedFinish(ICombatFrame frame)
    {
        if (Ready(frame, ImprovisedFinish))
            return ImprovisedFinish;
        var state = FrameQuery.Action(frame, Improvisation.Key);
        return state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: ImprovisedFinishId }
            ? Improvisation
            : null;
    }

    private static ActionCatalogEntry? PickTillana(ICombatFrame frame, bool forecast)
    {
        if (Ready(frame, Tillana, forecast: forecast))
            return Tillana;
        var state = FrameQuery.Action(frame, TechnicalStep.Key);
        return state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: TillanaId }
            ? TechnicalStep
            : null;
    }

    private static ActionCatalogEntry? PickFinishingMove(ICombatFrame frame, bool forecast)
    {
        if (Ready(frame, FinishingMove, forecast: forecast))
            return FinishingMove;
        var state = FrameQuery.Action(frame, StandardStep.Key);
        return state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: FinishingMoveId }
            ? StandardStep
            : null;
    }

    private static ActionCatalogEntry? PickDanceOfTheDawn(ICombatFrame frame, in EntitySnapshot target, ulong? native, bool forecast)
    {
        if (ReadyOnTarget(frame, DanceOfTheDawn, in target, native, forecast))
            return DanceOfTheDawn;
        var state = FrameQuery.Action(frame, SaberDance.Key);
        return state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: DanceOfTheDawnId }
            && ActionReadyQuery.AcceptsNativeTarget(state, native)
            && TargetQuery.CanReach(frame, SaberDance.Key, target.ObjectId, FrameQuery.HitboxDistanceYalms(frame.Player, target) is not > AttackRange)
            ? SaberDance
            : null;
    }

    private static ActionCatalogEntry? PickSaberDance(ICombatFrame frame, in EntitySnapshot target, ulong? native, bool forecast)
    {
        if (!ReadyOnTarget(frame, SaberDance, in target, native, forecast))
            return null;
        return FrameQuery.Action(frame, SaberDance.Key)?.ResolvedId is SaberDanceId or DanceOfTheDawnId
            ? SaberDance
            : null;
    }

    private static ActionCatalogEntry? PickComboFinisher(ICombatFrame frame, bool aoeFiller, int selfHits, in EntitySnapshot target, ulong? native, bool forecast)
    {
        if (frame.Player.Combo is not { RemainingMs: > 0, LastActionId: var lastActionId })
            return null;

        if (aoeFiller && lastActionId == WindmillId && Ready(frame, Bladeshower, null, forecast))
            return Bladeshower;
        if (lastActionId == CascadeId && (!aoeFiller || selfHits < 3) && ReadyOnTarget(frame, Fountain, in target, native, forecast))
            return Fountain;

        return null;
    }

    private static long ComboRemainingMs(ICombatFrame frame, long nextGcdMs) =>
        frame.Player.Combo is { LastActionId: CascadeId or WindmillId, RemainingMs: var remaining }
        && remaining > nextGcdMs
            ? remaining
            : 0;

    internal static ulong? BestPartner(ICombatFrame frame)
    {
        ulong? bestId = null;
        var bestScore = int.MinValue;
        byte bestSlot = byte.MaxValue;

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!PartyQuery.IsAllyReachable(frame, member, ClosedPositionRange))
                continue;

            var role = EffectiveRole(in member);
            var score = role switch
            {
                JobRole.MeleeDps => 400,
                JobRole.RangedDps => member.JobId == JobId.Dancer ? 250 : 300,
                JobRole.MagicDps => 200,
                JobRole.Tank => 100,
                JobRole.Healer => 10,
                _ => 50
            };

            if (score > bestScore || (score == bestScore && member.Slot < bestSlot))
            {
                bestScore = score;
                bestSlot = member.Slot;
                bestId = member.ObjectId;
            }
        }

        return bestId;
    }

    private static JobRole EffectiveRole(in PartyMemberSnapshot member)
    {
        if (member.Role is { } role && role != JobRole.None)
            return role;

        return member.JobId switch
        {
            JobId.Paladin or JobId.Warrior or JobId.DarkKnight or JobId.Gunbreaker => JobRole.Tank,
            JobId.WhiteMage or JobId.Scholar or JobId.Astrologian or JobId.Sage => JobRole.Healer,
            JobId.Monk or JobId.Dragoon or JobId.Ninja or JobId.Samurai or JobId.Reaper or JobId.Viper => JobRole.MeleeDps,
            JobId.Bard or JobId.Machinist or JobId.Dancer => JobRole.RangedDps,
            JobId.BlackMage or JobId.Summoner or JobId.RedMage or JobId.Pictomancer or JobId.BlueMage => JobRole.MagicDps,
            _ => JobRole.None
        };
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
            return _packMetrics;

        _packMetrics = DungeonTrashQuery.Measure(frame, in target);
        _packMetricsSampledAtMs = sampledAtMs;
        _packMetricsSessionId = sessionId;
        _packMetricsEntities = frame.Entities;
        _packMetricsTargetId = target.ObjectId;
        return _packMetrics;
    }

    private long ReadRaidBuffRemainingCached(ICombatFrame frame, ulong targetObjectId)
    {
        if (_raidCacheSampledAtMs == frame.Header.SampledAtMs
            && _raidCacheSessionId == frame.Header.RuntimeSessionId
            && _raidCacheTargetId == targetObjectId
            && _raidCacheStatuses.Equals(frame.Statuses))
        {
            return _raidCacheRemainingMs;
        }

        var remaining = RaidBuffQuery.ActiveRemainingMs(frame, targetObjectId, excludePlayerSource: true);
        _raidCacheSampledAtMs = frame.Header.SampledAtMs;
        _raidCacheSessionId = frame.Header.RuntimeSessionId;
        _raidCacheTargetId = targetObjectId;
        _raidCacheStatuses = frame.Statuses;
        _raidCacheRemainingMs = remaining;
        return remaining;
    }

    internal static bool TryState(ICombatFrame frame, out byte level, out DancerGauge gauge)
    {
        gauge = frame.JobGauge?.Dancer ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Dancer, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Dancer is not null;
    }

    internal static bool ReadyOnTarget(
        ICombatFrame frame, in ActionCatalogEntry action, in EntitySnapshot target, ulong? native = null, bool forecast = false, float maxRange = AttackRange) =>
        TargetQuery.CanReach(frame, action.Key, target.ObjectId,
            FrameQuery.HitboxDistanceYalms(frame.Player, target) is not { } distance || distance <= maxRange)
        && Ready(frame, action, native, forecast);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && (action.RequiresReplacementResolution || current == action.CanonicalId)
            && ActionReadyQuery.AcceptsNativeTarget(state, native))
        {
            return true;
        }

        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && (action.RequiresReplacementResolution || future == action.CanonicalId);
    }

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
            return TargetQuery.TryAttackTarget(frame, out target, out native, AttackRange);

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return true;
    }

    private long TimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;
        if (frame.Encounter.CombatElapsedMs is { } elapsed)
            return Math.Max(0, elapsed);
        return _combatStartSampledAtMs != long.MinValue
            ? Math.Max(0, frame.Header.SampledAtMs - _combatStartSampledAtMs)
            : 0;
    }

    private bool IsTimelineBurstHeld(long nowMs, long fightRemainingMs)
    {
        if (!_timeline.HasBurstWindows || _timeline.IsBurstAllowed(nowMs))
            return false;

        var nextIn = _timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= 35_000 && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    private long EffectiveTechnicalCooldown(long rawTechCd, long nowMs, long fightRemainingMs)
    {
        if (!IsTimelineBurstHeld(nowMs, fightRemainingMs))
            return rawTechCd;
        return Math.Max(rawTechCd, _timeline.NextAllowedBurstInMs(nowMs));
    }

    private static long TechnicalCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, TechnicalStep.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms
            : TechnicalStepRecastMs;

    private static long DanceOfTheDawnRemaining(ICombatFrame frame) =>
        MaxStatusRemaining(frame, DanceOfTheDawnAffinityStatus, DanceOfTheDawnReadyStatus);

    private static long MaxStatusRemaining(ICombatFrame frame, uint first, uint second) =>
        Math.Max(Remaining(frame, first), Remaining(frame, second));

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    private static bool HasActivePartyTechnicalFinish(ICombatFrame frame, long minRemainingMs = 2_000) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, TechnicalFinishStatus) is { } status
        && (status.RemainingMs is null || status.RemainingMs > minRemainingMs);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0, SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    private static ResolverResult Hit(in ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
    private static ResolverResult SelfGcd(in ActionCatalogEntry action) => IntentBuild.Gcd(action.Key, ActionTarget.Self);
    private static ResolverResult SelfOgcd(in ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);
    private static ResolverResult StrikeOgcd(in ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}
