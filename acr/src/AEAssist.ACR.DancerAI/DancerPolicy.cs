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
    private const long ImprovisedFinishBeforeExpireMs = 1_800;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _packMemo;
    private FrameSliceMemo<StatusSnapshot, long> _raidMemo;

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _packMemo.Reset();
        _raidMemo.Reset();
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
    }

    public ResolverResult Pull(ICombatFrame frame, IResolverContext? context = null) =>
        PickPull(frame, context);

    public ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext? context = null) =>
        IdleOgcd(frame, context, out _);

    public ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        var autoPartner = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoPartner, true);
        var autoImprovisation = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoImprovisation, true);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DancerSettings.DungeonSaveBurst, true);
        var result = PickOgcd(frame, aimedAt: null, autoPartner: autoPartner, autoImprovisation: autoImprovisation,
            autoInterrupt: false, allowIdle: true, saveBurst: saveBurst, out matchedRuleId);
        if (result.Outcome == ResolverOutcome.Execute && result.Intent.AllowIdleOgcd)
            return result;

        matchedRuleId = null;
        return ResolverResult.NoDecision;
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context = null) =>
        Gcd(frame, context, out _);

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        var autoPartner = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoPartner, true);
        var autoImprovisation = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoImprovisation, true);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DancerSettings.DungeonSaveBurst, true);
        var result = TrySuggested(frame, ActionKind.Gcd, autoPartner, autoImprovisation, autoInterrupt: false, saveBurst, out var suggested, out matchedRuleId)
            ? suggested
            : PickGcd(frame, aimedAt: null, forecast: false, saveBurst: saveBurst, out matchedRuleId);
        if (result.Outcome == ResolverOutcome.NoDecision
            && frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
        {
            var idle = PickOgcd(frame, aimedAt: null, autoPartner: autoPartner, autoImprovisation: autoImprovisation,
                autoInterrupt: false, allowIdle: true, saveBurst: saveBurst, out var idleRuleId);
            if (idle.Outcome == ResolverOutcome.Execute)
            {
                matchedRuleId = idleRuleId;
                result = ResolverResult.Execute(idle.Intent with { AllowIdleOgcd = true });
            }
        }

        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context = null) =>
        Ogcd(frame, context, out _);

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        var autoPartner = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoPartner, true);
        var autoImprovisation = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoImprovisation, true);
        var autoInterrupt = SettingQuery.ReadBoolOrDefault(context, DancerSettings.AutoInterrupt, true);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DancerSettings.DungeonSaveBurst, true);
        return TrySuggested(frame, ActionKind.Ogcd, autoPartner, autoImprovisation, autoInterrupt, saveBurst, out var suggested, out matchedRuleId)
            ? suggested
            : PickOgcd(frame, aimedAt: null, autoPartner: autoPartner, autoImprovisation: autoImprovisation,
                autoInterrupt: autoInterrupt, allowIdle: false, saveBurst: saveBurst, out matchedRuleId);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, bool autoPartner, bool autoImprovisation,
        bool autoInterrupt, bool saveBurst, out ResolverResult result, out string? matchedRuleId)
    {
        result = ResolverResult.NoDecision;
        matchedRuleId = null;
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
            ? PickGcd(frame, candidate, forecast: false, saveBurst: saveBurst, out matchedRuleId)
            : PickOgcd(frame, candidate, autoPartner, autoImprovisation, autoInterrupt, allowIdle: false, saveBurst: saveBurst, out matchedRuleId);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
        {
            matchedRuleId = null;
            return false;
        }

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

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null, bool forecast = false, bool saveBurst = true) =>
        PickGcd(frame, aimedAt, forecast, saveBurst, out _);

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt, bool forecast, bool saveBurst, out string? matchedRuleId)
    {
        matchedRuleId = null;
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack && !FrameQuery.IsCurrentTargetInCombat(frame))
            return ResolverResult.NoDecision;

        // 起舞状态机优先于一切普通战技：跳舞中绝对禁止插出普通战技。
        if (gauge.IsDancing)
        {
            var danceResult = PickDanceGcd(frame, gauge, forecast);
            if (danceResult.Outcome == ResolverOutcome.Execute)
                matchedRuleId = "dnc.gcd.dance";
            return danceResult;
        }

        // 即兴表演通道引导期间：若可经空闲能力技收尾则让位 IdleOgcd；否则阻断常规战技避免打断引导。
        if (!forecast && ChannelGuard.HoldIfChanneling(frame, ChannelGuard.DancerImprovisationStatus) is { } channelHold)
        {
            if (PickImprovisedFinish(frame) is not null
                && frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
            {
                return ResolverResult.NoDecision;
            }

            matchedRuleId = "dnc.gcd.channel-guard";
            return channelHold;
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
        var allyRaidBuffLeft = FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, target.ObjectId, excludePlayerSource: true);
        var inBurst = techBuffLeft > nextGcdMs || devilmentLeft > nextGcdMs || allyRaidBuffLeft > nextGcdMs;

        var rawTechCd = TechnicalCooldown(frame);
        var techCd = EffectiveTechnicalCooldown(rawTechCd, nowMs, fightRemainingMs);
        var targetInFinishRange = IsInFinishRange(frame, in target);
        var selfHits = frame.AoeDisabled ? 1 : TargetQuery.CountHostileInCircle(frame.Entities.Span, frame.Player.PositionYalms, AoeSelfRadius);
        var aoeFiller = !frame.AoeDisabled && level >= WindmillLevel && selfHits >= 2;
        var pack = MeasurePack(frame, in target);
        var saveDying = IsDyingDungeonPackOrBoss(frame, in target, in pack, saveBurst, fightRemainingMs);

        var ctx = new DancerGcdContext(
            frame,
            level,
            gauge,
            in target,
            native,
            forecast,
            nextGcdMs,
            fightRemainingMs,
            nextDowntimeInMs,
            fightEnding,
            downtimeImminent,
            downtimeDanceHold,
            timelineBurstHold,
            inBurst,
            techCd,
            targetInFinishRange,
            selfHits,
            aoeFiller,
            saveDying,
            Remaining(frame, FlourishingStarfallStatus),
            Remaining(frame, FlourishingFinishStatus),
            DanceOfTheDawnRemaining(frame),
            Remaining(frame, FinishingMoveReadyStatus),
            Remaining(frame, LastDanceReadyStatus),
            MaxStatusRemaining(frame, SilkenFlowStatus, FlourishingFlowStatus),
            MaxStatusRemaining(frame, SilkenSymmetryStatus, FlourishingSymmetryStatus),
            ComboRemainingMs(frame, nextGcdMs));

        return DancerGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        bool autoPartner = true, bool autoImprovisation = true, bool autoInterrupt = true, bool allowIdle = false, bool saveBurst = true) =>
        PickOgcd(frame, aimedAt, autoPartner, autoImprovisation, autoInterrupt, allowIdle, saveBurst, out _);

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt,
        bool autoPartner, bool autoImprovisation, bool autoInterrupt, bool allowIdle, bool saveBurst, out string? matchedRuleId)
    {
        matchedRuleId = null;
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
            matchedRuleId = "dnc.ogcd.improvised-finish";
            return ResolverResult.Execute(
                IntentBuild.Ogcd(improvisedFinish.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
        }

        // 仍处于即兴表演引导中且尚不能/尚未决定收尾时，阻断其他能力技防止打断引导。
        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.DancerImprovisationStatus) is { } channelHold)
        {
            matchedRuleId = "dnc.ogcd.channel-guard";
            return channelHold;
        }

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var canRunCombatTargetOgcd = hasTarget && (!allowIdle || frame.ExecutionWindow.CanSubmitOgcd);

        var saveDying = false;
        var fightEnding = false;
        var downtimeImminent = false;
        var downtimeBurstHold = false;
        var timelineBurstHold = false;
        var techBuffLeft = 0L;
        var rawTechCd = 0L;
        var techCd = 0L;
        var techReadySoon = false;
        var inBurst = false;
        var fanDanceReady = false;
        var fourfoldLeft = 0L;
        var fanDanceFourReady = false;

        if (canRunCombatTargetOgcd)
        {
            var pack = MeasurePack(frame, in target);
            saveDying = IsDyingDungeonPackOrBoss(frame, in target, in pack, saveBurst, fightRemainingMs);

            var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
            fightEnding = fightRemainingMs <= FightEndDumpMs;
            downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
            downtimeBurstHold = nextDowntimeInMs is > 0 and <= 12_000;
            timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);

            techBuffLeft = Remaining(frame, TechnicalFinishStatus);
            rawTechCd = TechnicalCooldown(frame);
            techCd = EffectiveTechnicalCooldown(rawTechCd, nowMs, fightRemainingMs);
            techReadySoon = level >= TechnicalStepLevel && !frame.BurstDisabled && !frame.AoeDisabled
                && !timelineBurstHold && !downtimeBurstHold && !saveDying && rawTechCd <= 4_500 && fightRemainingMs > 12_000;

            fanDanceReady = Remaining(frame, ThreefoldFanDanceStatus) > 0
                && TargetQuery.CanReach(frame, FanDanceIII.Key, in target, AttackRange)
                && Ready(frame, FanDanceIII, native);

            inBurst = techBuffLeft > 0 || Remaining(frame, DevilmentStatus) > 0
                || FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, target.ObjectId, excludePlayerSource: true) > 0;
            fourfoldLeft = Remaining(frame, FourfoldFanDanceStatus);
            fanDanceFourReady = fourfoldLeft > 0 && !frame.AoeDisabled
                && (inBurst || fightEnding || downtimeImminent || fourfoldLeft <= 4_500
                    || frame.BurstDisabled || techCd > 10_000 || fourfoldLeft <= techCd + 7_000)
                && TargetQuery.CanReach(frame, FanDanceIV.Key, in target, FanDanceIVRange)
                && Ready(frame, FanDanceIV, native);
        }

        var ctx = new DancerOgcdContext(
            frame,
            level,
            gauge,
            autoPartner,
            autoImprovisation,
            autoInterrupt,
            allowIdle,
            improvisationLeft,
            hasTarget,
            in target,
            native,
            canRunCombatTargetOgcd,
            fightRemainingMs,
            saveDying,
            fightEnding,
            downtimeImminent,
            downtimeBurstHold,
            timelineBurstHold,
            techBuffLeft,
            rawTechCd,
            techCd,
            techReadySoon,
            inBurst,
            fanDanceReady,
            fourfoldLeft,
            fanDanceFourReady);

        return DancerOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal static ResolverResult? PickFeatherSpender(ICombatFrame frame, byte level, in EntitySnapshot target, ulong? native)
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

    internal static ActionCatalogEntry? PickTillana(ICombatFrame frame, bool forecast)
    {
        if (Ready(frame, Tillana, forecast: forecast))
            return Tillana;
        var state = FrameQuery.Action(frame, TechnicalStep.Key);
        return state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: TillanaId }
            ? TechnicalStep
            : null;
    }

    internal static ActionCatalogEntry? PickFinishingMove(ICombatFrame frame, bool forecast)
    {
        if (Ready(frame, FinishingMove, forecast: forecast))
            return FinishingMove;
        var state = FrameQuery.Action(frame, StandardStep.Key);
        return state is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: FinishingMoveId }
            ? StandardStep
            : null;
    }

    internal static ActionCatalogEntry? PickDanceOfTheDawn(ICombatFrame frame, in EntitySnapshot target, ulong? native, bool forecast)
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

    internal static ActionCatalogEntry? PickSaberDance(ICombatFrame frame, in EntitySnapshot target, ulong? native, bool forecast)
    {
        if (!ReadyOnTarget(frame, SaberDance, in target, native, forecast))
            return null;
        return FrameQuery.Action(frame, SaberDance.Key)?.ResolvedId is SaberDanceId or DanceOfTheDawnId
            ? SaberDance
            : null;
    }

    internal static ActionCatalogEntry? PickComboFinisher(ICombatFrame frame, bool aoeFiller, int selfHits, in EntitySnapshot target, ulong? native, bool forecast)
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

        return FrameMemo.GetDungeonPack(ref _packMemo, frame, in target);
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

    internal static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    internal static bool HasActivePartyTechnicalFinish(ICombatFrame frame, long minRemainingMs = 2_000) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, TechnicalFinishStatus) is { } status
        && (status.RemainingMs is null || status.RemainingMs > minRemainingMs);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0, SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    internal static ResolverResult Hit(in ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
    internal static ResolverResult SelfGcd(in ActionCatalogEntry action) => IntentBuild.Gcd(action.Key, ActionTarget.Self);
    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);
    internal static ResolverResult StrikeOgcd(in ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}
