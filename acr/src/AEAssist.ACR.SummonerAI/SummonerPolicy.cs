using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Summoner.SummonerActions;
using static AEAssist4.Jobs.Summoner.SummonerJobFacts;

namespace AEAssist.ACR.SummonerAI;

/// <summary>按亚灵神周期、三蛮神以太、奥义、以太超流与时间轴窗口选择国服 7.58 召唤师动作。</summary>
internal sealed class SummonerPolicy(ICombatTimeline? timelineSource = null)
{
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 5_000;
    private const long UrgentProcMs = 4_500;
    private const long UrgentAttunementMs = 3_500;
    private const long DemiDowntimeHoldMs = 8_500;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private long _packMetricsSampledAtMs = long.MinValue;
    private ulong _packMetricsTargetId;
    private int _packMetricsEntityCount = -1;
    private DungeonPackMetrics _packMetrics;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte AetherflowStacks { get; private set; }
    public byte AttunementStacks { get; private set; }
    public SummonerAttunement AttunementType { get; private set; }
    public long SummonRemainingMs { get; private set; }
    public long SearingLightRemainingMs { get; private set; }
    public long SearingLightCooldownMs { get; private set; }
    public long DemiCooldownMs { get; private set; }
    public bool HasCarbuncle { get; private set; }
    public bool IsIfritReady { get; private set; }
    public bool IsTitanReady { get; private set; }
    public bool IsGarudaReady { get; private set; }
    public bool IsBahamutReady { get; private set; }
    public bool IsPhoenixReady { get; private set; }
    public bool IsSolarBahamutActive { get; private set; }

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _packMetricsSampledAtMs = long.MinValue;
        _packMetricsTargetId = 0;
        _packMetricsEntityCount = -1;
        _packMetrics = default;
        AetherflowStacks = 0;
        AttunementStacks = 0;
        AttunementType = SummonerAttunement.None;
        SummonRemainingMs = 0;
        SearingLightRemainingMs = 0;
        SearingLightCooldownMs = 0;
        DemiCooldownMs = 0;
        HasCarbuncle = false;
        IsIfritReady = false;
        IsTitanReady = false;
        IsGarudaReady = false;
        IsBahamutReady = false;
        IsPhoenixReady = false;
        IsSolarBahamutActive = false;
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

        var gauge = frame.JobGauge?.Summoner;
        AetherflowStacks = (byte)Math.Clamp(gauge?.AetherflowStacks ?? 0, 0, AetherflowCap);
        AttunementStacks = gauge?.Attunement ?? 0;
        AttunementType = gauge?.AttunementType ?? SummonerAttunement.None;
        SummonRemainingMs = Math.Max(0, gauge?.SummonRemainingMs ?? 0);
        HasCarbuncle = gauge?.HasCarbuncle == true;
        IsIfritReady = gauge?.IsIfritReady == true;
        IsTitanReady = gauge?.IsTitanReady == true;
        IsGarudaReady = gauge?.IsGarudaReady == true;
        IsBahamutReady = gauge?.IsBahamutReady == true;
        IsPhoenixReady = gauge?.IsPhoenixReady == true;
        IsSolarBahamutActive = SummonRemainingMs > 0
            && (FrameQuery.Action(frame, UmbralImpulse.Key)?.IsUsable == true
                || FrameQuery.Action(frame, UmbralFlare.Key)?.IsUsable == true);
        SearingLightRemainingMs = Math.Max(0, Remaining(frame, SearingLightStatus));
        SearingLightCooldownMs = Math.Max(0, FrameQuery.Action(frame, SearingLight.Key)?.CooldownRemainingMs ?? 0);
        DemiCooldownMs = DemiCooldown(frame);
    }

    public ResolverResult Gcd(ICombatFrame frame, ICallbackContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Gcd, context, out var suggested)
            ? suggested
            : PickGcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "smn-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, ICallbackContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Ogcd, context, out var suggested)
            ? suggested
            : PickOgcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "smn-ogcd", in result);
        return result;
    }

    public ResolverResult IdleOgcd(ICombatFrame frame, ICallbackContext? context = null)
    {
        var result = PickOgcd(frame, context: context);
        if (result.Outcome != ResolverOutcome.Execute || !result.Intent.AllowIdleOgcd)
            return ResolverResult.NoDecision;

        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Always, "smn-idle-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, ICallbackContext? context, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !SummonerTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, candidate, context: context)
            : PickOgcd(frame, candidate, context: context);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits5 = null, int? circleHits8 = null, bool forecast = false, ICallbackContext? context = null)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack)
            return PickPrecombatGcd(frame, level, gauge, context);

        // 宝石兽未同行时优先补召。
        if (!gauge.HasCarbuncle && gauge.SummonRemainingMs <= 0 && gauge.Attunement == 0
            && (!FrameQuery.CannotHardcast(frame) || Remaining(frame, SwiftcastStatus) > 0)
            && Ready(frame, SummonCarbuncle, forecast: forecast))
            return SelfGcd(SummonCarbuncle);

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var moving = frame.Player.IsMoving == true;
        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var swift = Remaining(frame, SwiftcastStatus) > 0;
        var canCast = !cannotHardcast || swift;

        var hits5 = CircleHits(frame, target, SplashRadius, circleHits5);
        var hits8 = CircleHits(frame, target, UmbralFlareRadius, circleHits8);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, SummonerSettings.DungeonSaveBurst, true);
        var pack = MeasurePack(frame, in target);
        var holdDungeonBurst = pack.IsDungeonTrash && saveBurst && !pack.HasHealthyPack();
        var holdLongBurst = holdDungeonBurst || IsDyingDungeonBoss(frame, target, pack, fightRemainingMs, saveBurst);

        // 1. 亚灵神显现期间：优先打出全部亚灵神脉冲/核爆。
        if (gauge.SummonRemainingMs > 0 && level >= DreadwyrmTranceLevel)
        {
            if (PickDemiGcd(frame, hits5, hits8, native, forecast) is { Outcome: ResolverOutcome.Execute } demiGcd)
                return demiGcd;
        }

        // 2. 临期毁绝（含即将在停机期间过期），避免超时浪费。
        var furtherRuinLeft = Remaining(frame, FurtherRuinStatus);
        var procUrgentBeforeDowntime = nextDowntimeInMs is > 0 and <= DowntimeDumpMs && furtherRuinLeft is > 0 and <= 18_000;
        if ((furtherRuinLeft is > 0 and <= UrgentProcMs || procUrgentBeforeDowntime)
            && Ready(frame, RuinIV, native, forecast))
            return Hit(RuinIV);

        var nextGcdMs = Math.Max(0, forecast ? frame.ExecutionWindow.GcdRemainingMs ?? 0 : 0);
        var slipstreamWindowValid = !holdDungeonBurst
            && (fightRemainingMs >= 6_000 || fightRemainingMs == long.MaxValue)
            && (nextDowntimeInMs == long.MaxValue || nextDowntimeInMs >= 6_000);
        var slipstreamSafe = swift || (!cannotHardcast && slipstreamWindowValid);
        var garudaFavorLeft = Remaining(frame, GarudasFavorStatus);
        var holdForSlipstream = garudaFavorLeft > nextGcdMs + 2_500
            && slipstreamWindowValid
            && (HasStatus(frame, GarudasFavorStatus) || Ready(frame, Slipstream, native, forecast));
        var crimsonStrikeLeft = Remaining(frame, CrimsonStrikeReadyStatus);
        var canSpendCrimsonStrikeNow = Ready(frame, CrimsonStrike, native, forecast) && CanReachMelee(frame, target);
        var holdForCrimsonStrike = canSpendCrimsonStrikeNow
            || (crimsonStrikeLeft > nextGcdMs + 2_500 && crimsonStrikeLeft <= 30_000);

        // 3. 60 秒亚灵神就绪：不因未打完的三神奥义或属性以太延后，仅在停手/时间轴爆发窗/副本残血时让位。
        var holdDemiForDowntime = nextDowntimeInMs is > 0 and <= DemiDowntimeHoldMs;
        var timelineHold = IsTimelineBurstHeld(nowMs, fightRemainingMs)
            && !frame.BurstDisabled
            && _timeline.NextAllowedBurstInMs(nowMs) <= 6_000;
        if (!frame.IsProactiveAttack
            && gauge.SummonRemainingMs <= 0
            && !holdDemiForDowntime
            && !timelineHold
            && !holdLongBurst
            && fightRemainingMs > 3_000)
        {
            if (PickDemiSummon(frame, level, native, forecast) is { Outcome: ResolverOutcome.Execute } summonDemi)
                return summonDemi;
        }

        // 3b. 亚灵神未就绪时抢救临期属性以太，避免超时浪费。
        if (gauge.Attunement > 0 && gauge.AttunementRemainingMs is > 0 and <= UrgentAttunementMs)
        {
            if (PickAttunedGemGcd(frame, level, gauge.AttunementType, hits5, cannotHardcast, swift, native, forecast) is { Outcome: ResolverOutcome.Execute } urgentGem)
                return urgentGem;
        }

        // 4. 蛮神奥义与属性以太消耗（在召唤下一位蛮神前兑现，避免覆写）。
        if (canSpendCrimsonStrikeNow)
            return Hit(CrimsonStrike);

        if (CanUseCrimsonCyclone(frame, target, gauge, native, forecast, moving, context))
            return Hit(CrimsonCyclone);

        if (slipstreamSafe && Ready(frame, Slipstream, native, forecast))
            return Hit(Slipstream);

        if (gauge.Attunement > 0)
        {
            if (PickAttunedGemGcd(frame, level, gauge.AttunementType, hits5, cannotHardcast, swift, native, forecast) is { Outcome: ResolverOutcome.Execute } gemGcd)
                return gemGcd;
        }

        // 5. 召唤下一位蛮神（常规顺序：泰坦 -> 迦楼罗 -> 伊弗利特；仍持有未消费螺旋气流或深红强袭预备时暂缓召唤）。
        if (gauge.Attunement == 0 && gauge.SummonRemainingMs <= 0 && !holdForSlipstream && !holdForCrimsonStrike)
        {
            if (PickPrimalSummon(frame, native, forecast) is { Outcome: ResolverOutcome.Execute } primalSummon)
                return primalSummon;
        }

        // 6. 毁绝（移动垫步、团辅期、终战/停手倾泻，或在下次能量吸收前防溢出）。
        var searingLeft = Remaining(frame, SearingLightStatus);
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inBuff = searingLeft > 0 || raidBuffLeft > 0;
        var edCooldown = FrameQuery.Action(frame, EnergyDrain.Key)?.CooldownRemainingMs ?? 0;
        var demiCd = DemiCooldown(frame);
        if (Ready(frame, RuinIV, native, forecast)
            && (cannotHardcast || inBuff || fightEnding || nextDowntimeInMs is > 0 and <= DowntimeDumpMs
                || demiCd <= 3_000 || edCooldown <= 6_000
                || gauge is { IsTitanReady: false, IsGarudaReady: false, IsIfritReady: false, Attunement: 0 }))
        {
            return Hit(RuinIV);
        }

        // 7. 移动或禁读条时尽量把风神螺旋气流留在安全读条时机再放。
        if (cannotHardcast && !swift && slipstreamWindowValid && Ready(frame, Slipstream, native, forecast))
            return ResolverResult.NoDecision;

        // 8. 基础填充：毁灭系 vs 迸裂/三重灾祸。
        // 74–93 级三重灾祸三目标合计 360，超过毁荡的 300/310；94 级毁荡升至 400。
        var aoeFiller = hits5 >= (level is >= RuinIIILevel and < TriDisasterLevel or >= EnhancedPotencyLevel ? 4 : 3);
        if (aoeFiller && canCast && TryReadyResolvedAny(frame, Outburst, native, forecast, out _))
            return Hit(Outburst);

        if (canCast && TryReadyResolvedAny(frame, Ruin, native, forecast, out _))
            return Hit(Ruin);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult PickPrecombatGcd(ICombatFrame frame, byte level, SummonerGauge gauge, ICallbackContext? context)
    {
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
            return ResolverResult.NoDecision;

        if (!gauge.HasCarbuncle && gauge.SummonRemainingMs <= 0
            && frame.Encounter.DutyState != DutyState.Complete
            && frame.Encounter.IsBetweenAreas != true
            && SettingQuery.ReadBoolOrDefault(context, SummonerSettings.AutoCarbuncle, true)
            && !FrameQuery.CannotHardcast(frame) && Ready(frame, SummonCarbuncle))
            return SelfGcd(SummonCarbuncle);

        // 脱战跟随已开怪的目标；Pull 队列只保留补召，主动攻击走常规循环。
        return OpeningAttack(frame, level, gauge);
    }

    private static ResolverResult OpeningAttack(ICombatFrame frame, byte level, SummonerGauge gauge)
    {
        if (!TryAttackTarget(frame, null, out var target, out var native))
            return ResolverResult.NoDecision;

        var hits5 = CircleHits(frame, target, SplashRadius, null);
        var aoeFiller = hits5 >= (level is >= RuinIIILevel and < TriDisasterLevel or >= EnhancedPotencyLevel ? 4 : 3);
        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var swift = Remaining(frame, SwiftcastStatus) > 0;

        if (!cannotHardcast || swift)
        {
            if (aoeFiller && TryReadyResolvedAny(frame, Outburst, native, forecast: false, out _))
                return Hit(Outburst);
            if (TryReadyResolvedAny(frame, Ruin, native, forecast: false, out _))
                return Hit(Ruin);
        }

        if (gauge.Attunement > 0
            && PickAttunedGemGcd(frame, level, gauge.AttunementType, hits5, cannotHardcast, swift, native, forecast: false) is { Outcome: ResolverOutcome.Execute } gem)
            return gem;

        if (gauge.Attunement == 0 && gauge.SummonRemainingMs <= 0)
        {
            if (TryReadyResolvedAny(frame, SummonTopaz, native, forecast: false, out _))
                return Hit(SummonTopaz);
            if (TryReadyResolvedAny(frame, SummonEmerald, native, forecast: false, out _))
                return Hit(SummonEmerald);
            if (TryReadyResolvedAny(frame, SummonRuby, native, forecast: false, out _))
                return Hit(SummonRuby);
        }

        if (Ready(frame, RuinIV, native))
            return Hit(RuinIV);

        if (target.InCombat == true && level >= SummonBahamutLevel)
        {
            if (PickDemiSummon(frame, level, native, forecast: false) is { Outcome: ResolverOutcome.Execute } demi)
                return demi;
        }

        if (FrameQuery.Action(frame, Ruin.Key)?.CastTimeMs is 0
            && TryReadyResolvedAny(frame, Ruin, native, forecast: false, out _))
            return Hit(Ruin);

        return ResolverResult.NoDecision;
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits5 = null, int? circleHits8 = null, ICallbackContext? context = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var downtimeBurstHold = nextDowntimeInMs is > 0 and <= 10_000;
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, SummonerSettings.DungeonSaveBurst, true);
        var pack = MeasurePack(frame, in target);
        var holdDungeonBurst = pack.IsDungeonTrash && saveBurst && !pack.HasHealthyPack();
        var holdDyingBossBurst = IsDyingDungeonBoss(frame, target, pack, fightRemainingMs, saveBurst);
        var holdLongBurst = holdDungeonBurst || holdDyingBossBurst;

        var rawSearingCd = SearingLightCooldown(frame);
        var searingCd = EffectiveSearingLightCooldown(rawSearingCd, nowMs, fightRemainingMs);
        var searingReady = !frame.BurstDisabled && level >= SearingLightLevel && Ready(frame, SearingLight);
        var waitForAllySearing = !frame.BurstDisabled
            && PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, SearingLightStatus, searingReady ? 0 : rawSearingCd);

        // 1. 灼热之光（120 秒团辅）：遵守时间轴爆发窗、停手与双召唤避让；副本残血小怪及极残血 Boss 保留。
        if (searingReady && !holdLongBurst && !waitForAllySearing && !timelineBurstHold && !downtimeBurstHold
            && fightRemainingMs > 8_000
            && (gauge.SummonRemainingMs > 0 || DemiCooldown(frame) <= 2_500 || rawSearingCd == 0)
            && (frame.ExecutionWindow.SecondHalfOpen || frame.ExecutionWindow.CanSubmitIdleOgcd))
        {
            return SelfOgcd(SearingLight, allowIdle: true);
        }

        var hits5 = CircleHits(frame, target, SplashRadius, circleHits5);

        // 2. 亚灵神迸发与核爆 / 苏生之炎。
        if (gauge.SummonRemainingMs > 0)
        {
            if (Ready(frame, EnkindleSolarBahamut, native))
                return Strike(EnkindleSolarBahamut);
            if (Ready(frame, EnkindleBahamut, native))
                return Strike(EnkindleBahamut);
            if (Ready(frame, EnkindlePhoenix, native))
                return Strike(EnkindlePhoenix);
            if (Ready(frame, Sunflare, native))
                return Strike(Sunflare);
            if (Ready(frame, Deathflare, native))
                return Strike(Deathflare);
            if (PickRekindleTarget(frame, gauge.SummonRemainingMs) is { } rekindleTarget)
                return IntentBuild.Ogcd(Rekindle.Key, target: rekindleTarget);
        }

        // 3. 灼热之闪（Lv96+）。
        if (Ready(frame, SearingFlash, native))
            return Strike(SearingFlash);

        // 4. 山崩（泰坦奥义，即发避免被下一发黄宝石覆盖）。
        if (Ready(frame, MountainBuster, native))
            return Strike(MountainBuster);

        // 5. 能量吸收 / 能量抽取（60 秒填充以太超流；副本残血小怪及极残血 Boss 保留）。
        if (gauge.AetherflowStacks <= 0 && !holdLongBurst)
        {
            if (hits5 >= 3 && Ready(frame, EnergySiphon, native))
                return Strike(EnergySiphon);
            if (Ready(frame, EnergyDrain, native))
                return Strike(EnergyDrain);
        }

        // 6. 以太超流消耗：坏死爆发 / 溃烂爆发 / 痛苦核爆（灼热之光临近或二段窗待发时留豆，且防能量吸收溢出）。
        if (gauge.AetherflowStacks > 0)
        {
            var searingLeft = Remaining(frame, SearingLightStatus);
            var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
            var inBuff = searingLeft > 0 || raidBuffLeft > 0;
            var edCd = FrameQuery.Action(frame, EnergyDrain.Key)?.CooldownRemainingMs ?? 0;
            var searingPending = !frame.BurstDisabled
                && !holdLongBurst
                && !downtimeBurstHold
                && fightRemainingMs > 8_000
                && level >= SearingLightLevel
                && (searingCd is > 0 and <= 16_000 || (searingReady && !waitForAllySearing && !timelineBurstHold));
            var shouldPool = !frame.BurstDisabled
                && !fightEnding
                && !downtimeImminent
                && !inBuff
                && searingPending
                && edCd > searingCd + 3_000;

            if (!shouldPool)
            {
                var usePainflare = level >= PainflareLevel && hits5 >= (level >= NecrotizeLevel ? 3 : 2);
                if (usePainflare && Ready(frame, Painflare, native))
                    return Strike(Painflare);
                if (TryReadyResolvedAny(frame, Fester, native, forecast: false, out _))
                    return Strike(Fester);
            }
        }

        // 7. 日光普照（Lv100 烈日巴哈附赠群体治疗能力技，有治疗需求或临期时施放）。
        if (level >= LuxSolarisLevel && Ready(frame, LuxSolaris)
            && (Remaining(frame, LuxSolarisReadyStatus) is > 0 and <= 6_000 || AnyAllyInjured(frame, LuxSolarisRadius)))
        {
            return SelfOgcd(LuxSolaris);
        }

        // 8. 即刻咏唱：非移动/条件安全时优先配合螺旋气流读条，移动时前瞻核验不抢占已有无损瞬发（P-06/P-13）。
        var moving = frame.Player.IsMoving == true;
        var hits8 = CircleHits(frame, target, UmbralFlareRadius, circleHits8);
        var nextGcd = PickGcd(frame, target, hits5, hits8, forecast: true, context: context);
        var nextGcdInstant = nextGcd.Outcome == ResolverOutcome.Execute
            && FrameQuery.Action(frame, nextGcd.Intent.ActionKey)?.CastTimeMs is 0;
        var slipstreamWindowSafe = !holdDungeonBurst
            && (fightRemainingMs >= 6_000 || fightRemainingMs == long.MaxValue)
            && (nextDowntimeInMs == long.MaxValue || nextDowntimeInMs >= 6_000);
        var holdDemiForDowntime = nextDowntimeInMs is > 0 and <= DemiDowntimeHoldMs;
        var timelineHoldDemi = IsTimelineBurstHeld(nowMs, fightRemainingMs)
            && !frame.BurstDisabled
            && _timeline.NextAllowedBurstInMs(nowMs) <= 6_000;
        var hasReadyDemiForMovement = !frame.IsProactiveAttack
            && gauge.SummonRemainingMs <= 0
            && !holdDemiForDowntime && !timelineHoldDemi && !holdLongBurst && fightRemainingMs > 3_000
            && PickDemiSummon(frame, level, native, forecast: true) is not null;
        var swiftForGaruda = !frame.HoldCasts
            && HasStatus(frame, GarudasFavorStatus)
            && slipstreamWindowSafe
            && !hasReadyDemiForMovement
            && (FrameQuery.Action(frame, Slipstream.Key)?.CastTimeMs ?? SlipstreamCastMs) > 0
            && Ready(frame, Slipstream, native, forecast: true);
        var hasReadyPrimalForMovement = gauge.Attunement == 0 && gauge.SummonRemainingMs <= 0
            && (TryReadyResolvedAny(frame, SummonTopaz, native, forecast: true, out _)
                || TryReadyResolvedAny(frame, SummonEmerald, native, forecast: true, out _)
                || TryReadyResolvedAny(frame, SummonRuby, native, forecast: true, out _));
        var hasReadyInstantForMovement = nextGcdInstant
            || gauge.SummonRemainingMs > 0
            || (Remaining(frame, FurtherRuinStatus) > 0 && Ready(frame, RuinIV, native, forecast: true))
            || (gauge.Attunement > 0 && gauge.AttunementType is SummonerAttunement.Titan or SummonerAttunement.Garuda)
            || CanUseCrimsonCyclone(frame, target, gauge, native, forecast: true, moving, context)
            || (Ready(frame, CrimsonStrike, native, forecast: true) && CanReachMelee(frame, target))
            || hasReadyDemiForMovement
            || hasReadyPrimalForMovement
            || (FrameQuery.Action(frame, Ruin.Key)?.CastTimeMs is 0
                && TryReadyResolvedAny(frame, Ruin, native, forecast: true, out _));
        var hasCastableGcdWithSwift = (slipstreamWindowSafe && Ready(frame, Slipstream, native, forecast: true))
            || (gauge.Attunement > 0 && gauge.AttunementType == SummonerAttunement.Ifrit
                && PickAttunedGemGcd(frame, level, SummonerAttunement.Ifrit, hits5, cannotHardcast: false, swift: true, native, forecast: true) is not null)
            || TryReadyResolvedAny(frame, Outburst, native, forecast: true, out _)
            || TryReadyResolvedAny(frame, Ruin, native, forecast: true, out _);
        var movingWithoutInstant = moving
            && !hasReadyInstantForMovement
            && hasCastableGcdWithSwift
            && !(pack.IsDungeonTrash && saveBurst && pack.IsDyingPack())
            && !holdDyingBossBurst;
        if ((swiftForGaruda || movingWithoutInstant)
            && Remaining(frame, SwiftcastStatus) == 0
            && Ready(frame, Swiftcast))
        {
            return SelfOgcd(Swiftcast, allowIdle: movingWithoutInstant);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult? PickDemiGcd(ICombatFrame frame, int hits5, int hits8, ulong? native, bool forecast)
    {
        if (hits8 >= 3 && Ready(frame, UmbralFlare, native, forecast))
            return Hit(UmbralFlare);
        if (Ready(frame, UmbralImpulse, native, forecast))
            return Hit(UmbralImpulse);

        if (hits8 >= 3 && Ready(frame, BrandOfPurgatory, native, forecast))
            return Hit(BrandOfPurgatory);
        if (Ready(frame, FountainOfFire, native, forecast))
            return Hit(FountainOfFire);

        if (hits5 >= 3 && Ready(frame, AstralFlare, native, forecast))
            return Hit(AstralFlare);
        if (Ready(frame, AstralImpulse, native, forecast))
            return Hit(AstralImpulse);

        return null;
    }

    private static ResolverResult? PickDemiSummon(ICombatFrame frame, byte level, ulong? native, bool forecast)
    {
        if (level >= SolarBahamutLevel && Ready(frame, SummonSolarBahamut, native, forecast))
            return Hit(SummonSolarBahamut);
        if (level >= SummonPhoenixLevel && Ready(frame, SummonPhoenix, native, forecast))
            return Hit(SummonPhoenix);
        if (level >= SummonBahamutLevel && Ready(frame, SummonBahamut, native, forecast))
            return Hit(SummonBahamut);
        if (level >= DreadwyrmTranceLevel && Ready(frame, DreadwyrmTrance, forecast: forecast))
            return SelfGcd(DreadwyrmTrance);
        if (level >= AetherchargeLevel && Ready(frame, Aethercharge, forecast: forecast))
            return SelfGcd(Aethercharge);
        return null;
    }

    private static ResolverResult? PickPrimalSummon(ICombatFrame frame, ulong? native, bool forecast)
    {
        // 泰坦全瞬发且自带山崩；常规顺序泰坦 -> 迦楼罗 -> 伊弗利特。
        if (TryReadyResolvedAny(frame, SummonTopaz, native, forecast, out _))
            return Hit(SummonTopaz);
        if (TryReadyResolvedAny(frame, SummonEmerald, native, forecast, out _))
            return Hit(SummonEmerald);
        if (TryReadyResolvedAny(frame, SummonRuby, native, forecast, out _))
            return Hit(SummonRuby);
        return null;
    }

    private static ResolverResult? PickAttunedGemGcd(ICombatFrame frame, byte level, SummonerAttunement type,
        int hits5, bool cannotHardcast, bool swift, ulong? native, bool forecast)
    {
        // 两目标迸裂弱于对应单体。72–73 级绿宝石仪式 220 仍高于三目标迸裂 210。
        var emeraldRiteOnly = type == SummonerAttunement.Garuda && level is >= RiteLevel and < TriDisasterLevel;
        var aoe = hits5 >= (emeraldRiteOnly ? 4 : 3);
        switch (type)
        {
            case SummonerAttunement.Titan:
                if (aoe)
                {
                    if (Ready(frame, TopazCatastrophe, native, forecast)) return Hit(TopazCatastrophe);
                    if (Ready(frame, TopazDisaster, native, forecast)) return Hit(TopazDisaster);
                    if (Ready(frame, TopazOutburst, native, forecast)) return Hit(TopazOutburst);
                }
                if (Ready(frame, TopazRite, native, forecast)) return Hit(TopazRite);
                if (Ready(frame, TopazRuinIII, native, forecast)) return Hit(TopazRuinIII);
                if (Ready(frame, TopazRuinII, native, forecast)) return Hit(TopazRuinII);
                if (Ready(frame, TopazRuin, native, forecast)) return Hit(TopazRuin);
                return null;

            case SummonerAttunement.Garuda:
                if (aoe)
                {
                    if (Ready(frame, EmeraldCatastrophe, native, forecast)) return Hit(EmeraldCatastrophe);
                    if (Ready(frame, EmeraldDisaster, native, forecast)) return Hit(EmeraldDisaster);
                    if (Ready(frame, EmeraldOutburst, native, forecast)) return Hit(EmeraldOutburst);
                }
                if (Ready(frame, EmeraldRite, native, forecast)) return Hit(EmeraldRite);
                if (Ready(frame, EmeraldRuinIII, native, forecast)) return Hit(EmeraldRuinIII);
                if (Ready(frame, EmeraldRuinII, native, forecast)) return Hit(EmeraldRuinII);
                if (Ready(frame, EmeraldRuin, native, forecast)) return Hit(EmeraldRuin);
                return null;

            case SummonerAttunement.Ifrit:
                if (cannotHardcast && !swift)
                {
                    if (Ready(frame, RuinIV, native, forecast))
                        return Hit(RuinIV);
                    return null;
                }
                if (aoe)
                {
                    if (Ready(frame, RubyCatastrophe, native, forecast)) return Hit(RubyCatastrophe);
                    if (Ready(frame, RubyDisaster, native, forecast)) return Hit(RubyDisaster);
                    if (Ready(frame, RubyOutburst, native, forecast)) return Hit(RubyOutburst);
                }
                if (Ready(frame, RubyRite, native, forecast)) return Hit(RubyRite);
                if (Ready(frame, RubyRuinIII, native, forecast)) return Hit(RubyRuinIII);
                if (Ready(frame, RubyRuinII, native, forecast)) return Hit(RubyRuinII);
                if (Ready(frame, RubyRuin, native, forecast)) return Hit(RubyRuin);
                return null;

            default:
                return null;
        }
    }

    private static ActionTarget? PickRekindleTarget(ICombatFrame frame, long summonRemainingMs)
    {
        if (!Ready(frame, Rekindle))
            return null;

        PartyMemberSnapshot? lowest = null;
        var lowestPct = int.MaxValue;
        foreach (ref readonly var ally in frame.Party.Span)
        {
            if (ally.ObjectId == 0 || ally.IsDead == true)
                continue;
            if (ally.ObjectId != frame.Player.ObjectId
                && !TargetQuery.CanReach(frame, Rekindle.Key, ally.ObjectId,
                    ally.PositionYalms is null || FrameQuery.HitboxDistanceYalms(frame.Player, ally) is <= SupportRange))
                continue;
            var pct = FrameQuery.HpPercent(ally) ?? 100;
            if (pct < lowestPct)
            {
                lowestPct = pct;
                lowest = ally;
            }
        }

        if (lowest is { } allyTarget && lowestPct < 95)
        {
            return allyTarget.ObjectId == frame.Player.ObjectId
                ? ActionTarget.Self
                : ActionTarget.ForObjectId(allyTarget.ObjectId);
        }

        // 不死鸟即将结束时即使全员满血也及时消耗苏生之炎，避免浪费治疗/护盾效果。
        if (summonRemainingMs <= 6_000)
        {
            return lowest is { ObjectId: var id } && id != frame.Player.ObjectId
                ? ActionTarget.ForObjectId(id)
                : ActionTarget.Self;
        }

        return null;
    }

    private static bool AnyAllyInjured(ICombatFrame frame, float radius)
    {
        if (FrameQuery.HpPercent(frame.Player) is < 95)
            return true;
        foreach (ref readonly var ally in frame.Party.Span)
        {
            if (ally.ObjectId == 0 || ally.IsDead == true)
                continue;
            if (FrameQuery.HpPercent(ally) is < 95
                && (ally.PositionYalms is null || FrameQuery.HitboxDistanceYalms(frame.Player, ally) <= radius))
                return true;
        }
        return false;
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

    private long EffectiveSearingLightCooldown(long rawSearingCd, long nowMs, long fightRemainingMs)
    {
        if (!IsTimelineBurstHeld(nowMs, fightRemainingMs))
            return rawSearingCd;
        return Math.Max(rawSearingCd, _timeline.NextAllowedBurstInMs(nowMs));
    }

    internal static bool TryState(ICombatFrame frame, out byte level, out SummonerGauge gauge)
    {
        gauge = frame.JobGauge?.Summoner ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Summoner, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Summoner is not null;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && current == action.CanonicalId && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;
        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && future == action.CanonicalId;
    }

    private static bool TryReadyResolvedAny(ICombatFrame frame, in ActionCatalogEntry action, ulong? native, bool forecast, out uint resolvedId)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out resolvedId)
            && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;
        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out resolvedId, native);
    }

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
        {
            if (!TargetQuery.TryAttackTarget(frame, out target, out native, AttackRange)
                || !TargetQuery.CanReach(frame, Ruin.Key, target.ObjectId,
                    FrameQuery.HitboxDistanceYalms(frame.Player, target) is not > AttackRange))
            {
                target = default;
                native = null;
                return false;
            }

            return true;
        }

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return TargetQuery.CanReach(frame, Ruin.Key, target.ObjectId,
            FrameQuery.HitboxDistanceYalms(frame.Player, target) is not > AttackRange);
    }

    private static bool CanUseCrimsonCyclone(ICombatFrame frame, in EntitySnapshot target, in SummonerGauge gauge,
        ulong? native, bool forecast, bool moving, ICallbackContext? context)
    {
        if (frame.IsProactiveAttack
            || frame.WorldHints.IsDashSafe == false
            || frame.WorldHints.ImminentSpecialMode == WorldSpecialMode.NoMovement
            || !SettingQuery.ReadBoolOrDefault(context, SummonerSettings.AutoCrimsonCyclone, true))
            return false;

        if (moving && SettingQuery.ReadBoolOrDefault(context, SummonerSettings.HoldCrimsonCycloneWhileMoving, true))
        {
            var ifritFavorLeft = Remaining(frame, IfritsFavorStatus);
            var urgent = (ifritFavorLeft is > 0 and <= UrgentProcMs)
                || (gauge.Attunement > 0 && gauge.AttunementType == SummonerAttunement.Ifrit
                    && gauge.AttunementRemainingMs is > 0 and <= UrgentAttunementMs);
            if (!urgent)
                return false;
        }

        if (SettingQuery.ReadBoolOrDefault(context, SummonerSettings.CrimsonCycloneMeleeOnly, false)
            && !CanReachMelee(frame, target))
            return false;

        return TargetQuery.CanReach(frame, CrimsonCyclone.Key, target.ObjectId,
                FrameQuery.HitboxDistanceYalms(frame.Player, target) is not > AttackRange)
            && Ready(frame, CrimsonCyclone, native, forecast);
    }

    private static bool IsDyingDungeonBoss(ICombatFrame frame, in EntitySnapshot target, in DungeonPackMetrics pack,
        long fightRemainingMs, bool saveBurst) =>
        saveBurst
        && frame.Encounter.IsDungeon == true
        && fightRemainingMs == long.MaxValue
        && target.IsDummy != true
        && !pack.IsDungeonTrash
        && FrameQuery.HpPercent(target) is <= 5;

    private static bool CanReachMelee(ICombatFrame frame, in EntitySnapshot target) =>
        TargetQuery.CanReach(frame, CrimsonStrike.Key, target, MeleeRange);

    private static int CircleHits(ICombatFrame frame, in EntitySnapshot target, float radius, int? presetHits) =>
        frame.AoeDisabled ? 1 : presetHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, radius);

    private static long DemiCooldown(ICombatFrame frame)
    {
        if (FrameQuery.Action(frame, SummonSolarBahamut.Key) is { IsUnlocked: true, CooldownRemainingMs: { } solarMs })
            return Math.Max(0, solarMs);
        if (FrameQuery.Action(frame, SummonBahamut.Key) is { IsUnlocked: true, CooldownRemainingMs: { } bahamutMs })
            return Math.Max(0, bahamutMs);
        if (FrameQuery.Action(frame, DreadwyrmTrance.Key) is { IsUnlocked: true, CooldownRemainingMs: { } tranceMs })
            return Math.Max(0, tranceMs);
        if (FrameQuery.Action(frame, Aethercharge.Key) is { IsUnlocked: true, CooldownRemainingMs: { } chargeMs })
            return Math.Max(0, chargeMs);
        return DemiRecastMs;
    }

    private static long SearingLightCooldown(ICombatFrame frame) =>
        FrameQuery.Action(frame, SearingLight.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? ms : SearingLightRecastMs;

    private static long Remaining(ICombatFrame frame, uint status) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) ?? 0;

    private static bool HasStatus(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    private DungeonPackMetrics MeasurePack(ICombatFrame frame, in EntitySnapshot target)
    {
        if (!DungeonTrashQuery.IsDungeonTrash(frame, in target))
            return new(false, 0, 100f, 100f);

        var sampledAtMs = frame.Header.SampledAtMs;
        var entityCount = frame.Entities.Length;
        if (sampledAtMs == _packMetricsSampledAtMs
            && target.ObjectId == _packMetricsTargetId
            && entityCount == _packMetricsEntityCount)
            return _packMetrics;

        _packMetrics = DungeonTrashQuery.Measure(frame, in target);
        _packMetricsSampledAtMs = sampledAtMs;
        _packMetricsTargetId = target.ObjectId;
        _packMetricsEntityCount = entityCount;
        return _packMetrics;
    }

    private static ResolverResult SelfGcd(in ActionCatalogEntry action) => IntentBuild.Gcd(action.Key, ActionTarget.Self);
    private static ResolverResult Hit(in ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
    private static ResolverResult SelfOgcd(in ActionCatalogEntry action, bool allowIdle = false) =>
        ResolverResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = allowIdle });
    private static ResolverResult Strike(in ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}
