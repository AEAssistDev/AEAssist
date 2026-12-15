using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Viper;
using static AEAssist4.Jobs.Viper.ViperActions;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist.ACR.ViperAI;

/// <summary>蝰蛇剑士（7.58 国服）纯优先级决策：1-2-3 锐牙连击、双刃充能连段、祖灵降临爆发、飞蛇之尾囤积与时间轴对齐。</summary>
internal static class ViperPolicy
{
    private const long ProcMarginMs = 250;
    private const long CountdownLeadMs = 500;
    private const long BuffRefreshHorizonMs = 15_000;
    private const long ReawakenBuffMinMs = 12_000;
    private const long ReawakenBurstBuffMinMs = 9_500;
    private const long FightEndDumpMs = 10_000;
    private const long DowntimeDumpMs = 5_000;
    private const long TimelineBurstHoldMaxWaitMs = 35_000;
    private const int AoeThreshold = 3;

    internal sealed class FrameCache
    {
        private long _trashSampledAtMs = long.MinValue;
        private ulong _trashSessionId;
        private ReadOnlyMemory<EntitySnapshot> _trashEntities;
        private ulong _trashTargetId;
        private DungeonPackMetrics _trashMetrics;
        private long _raidSampledAtMs = long.MinValue;
        private ulong _raidSessionId;
        private ReadOnlyMemory<StatusSnapshot> _raidStatuses;
        private ulong _raidTargetId;
        private long _raidRemainingMs;

        public void Reset()
        {
            _trashSampledAtMs = long.MinValue;
            _trashSessionId = 0;
            _trashEntities = default;
            _trashTargetId = 0;
            _trashMetrics = default;
            _raidSampledAtMs = long.MinValue;
            _raidSessionId = 0;
            _raidStatuses = default;
            _raidTargetId = 0;
            _raidRemainingMs = 0;
        }

        public DungeonPackMetrics MeasureTrash(ICombatFrame frame, in EntitySnapshot target)
        {
            if (_trashSampledAtMs == frame.Header.SampledAtMs
                && _trashSessionId == frame.Header.RuntimeSessionId
                && _trashTargetId == target.ObjectId
                && _trashEntities.Equals(frame.Entities))
            {
                return _trashMetrics;
            }

            var metrics = DungeonTrashQuery.Measure(frame, target);
            _trashSampledAtMs = frame.Header.SampledAtMs;
            _trashSessionId = frame.Header.RuntimeSessionId;
            _trashTargetId = target.ObjectId;
            _trashEntities = frame.Entities;
            _trashMetrics = metrics;
            return metrics;
        }

        public long ReadRaidBuffRemaining(ICombatFrame frame, ulong? targetObjectId)
        {
            var targetId = targetObjectId is > 0 ? targetObjectId.Value : 0UL;
            if (_raidSampledAtMs == frame.Header.SampledAtMs
                && _raidSessionId == frame.Header.RuntimeSessionId
                && _raidTargetId == targetId
                && _raidStatuses.Equals(frame.Statuses))
            {
                return _raidRemainingMs;
            }

            var remaining = RaidBuffQuery.ActiveRemainingMs(frame, targetObjectId);
            _raidSampledAtMs = frame.Header.SampledAtMs;
            _raidSessionId = frame.Header.RuntimeSessionId;
            _raidTargetId = targetId;
            _raidStatuses = frame.Statuses;
            _raidRemainingMs = remaining;
            return remaining;
        }
    }

    public static byte EvaluateDesiredPositional(
        ICombatFrame frame,
        ICallbackContext? context,
        AcrTimelineView? timeline = null,
        FrameCache? cache = null)
    {
        if (frame.Encounter.InCombat != true
            || frame.Encounter.IsPvp == true
            || frame.Player.IsDead == true
            || !TryState(frame, out var level, out var gauge)
            || HasStatus(frame, TrueNorthStatus)
            || !TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach)
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            return JobActionPositional.None;
        }

        var predicted = PickCombatGcd(frame, context, timeline, cache, level, in gauge, true, in target, native, forecast: true);
        if (predicted.Outcome != ResolverOutcome.Execute || predicted.Intent.Kind != ActionKind.Gcd)
            return JobActionPositional.None;

        return FrameQuery.Action(frame, predicted.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    private static ResolverResult CountdownPull(ICombatFrame frame, IResolverContext? context, long countdown)
    {
        if (countdown > CountdownLeadMs || !TryLevel(frame, out var level) || level < WrithingSnapLevel)
            return ResolverResult.NoDecision;

        if (SettingQuery.ReadBoolOrDefault(context, ViperSettings.CountdownPull, false)
            && TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && ReadyOnTarget(frame, WrithingSnap, target, FrameQuery.HitboxDistanceYalms(frame.Player, target) is <= RangedReach, native))
        {
            return IntentBuild.Gcd(WrithingSnap.Key, ActionTarget.ForObjectId(target.ObjectId), prePull: true);
        }

        return ResolverResult.NoDecision;
    }

    public static ResolverResult Gcd(ICombatFrame frame, IResolverContext? context, AcrTimelineView? timeline = null, FrameCache? cache = null)
    {
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
            return CountdownPull(frame, context, countdown);

        if (!TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        var hasTarget = TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach);
        var allowCountdownZeroPull = hasTarget
            && SettingQuery.ReadBoolOrDefault(context, ViperSettings.CountdownPull, false)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && frame.Encounter.CountdownRemainingMs is >= 0 and <= CountdownLeadMs;
        var bypassedOutOfCombatForPull = frame.Encounter.InCombat != true
            && !frame.IsProactiveAttack
            && !FrameQuery.IsCurrentTargetInCombat(frame);
        if (bypassedOutOfCombatForPull && !allowCountdownZeroPull)
            return ResolverResult.NoDecision;

        var result = PickCombatGcd(frame, context, timeline, cache, level, in gauge, hasTarget, in target, native, forecast: false);
        return bypassedOutOfCombatForPull && result.Outcome == ResolverOutcome.Execute
            ? ResolverResult.Execute(result.Intent with { PrePull = true })
            : result;
    }

    private static ResolverResult PickCombatGcd(
        ICombatFrame frame,
        ICallbackContext? context,
        AcrTimelineView? timeline,
        FrameCache? cache,
        byte level,
        in ViperGauge gauge,
        bool hasTarget,
        in EntitySnapshot target,
        ulong? native,
        bool forecast)
    {
        var aoeHits = CountAoeHits(frame);
        if (!hasTarget && aoeHits == 0)
            return ResolverResult.NoDecision;

        var distance = hasTarget ? FrameQuery.HitboxDistanceYalms(frame.Player, target) : null;
        var withinMelee = hasTarget && distance is <= MeleeRange;
        var withinFollowup = hasTarget && distance is <= FollowupRange;
        var withinRanged = hasTarget && distance is <= RangedReach;
        var hostile = hasTarget ? ActionTarget.ForObjectId(target.ObjectId) : default;
        var meleeReach = hasTarget && CanReach(frame, SteelFangs, target, withinMelee);
        var nativeMeleeBlocked = hasTarget && withinMelee && frame.IsActionTargetReachable(SteelFangs.Key, target.ObjectId) == false;

        var aoe = aoeHits >= AoeThreshold || (!nativeMeleeBlocked && !meleeReach && aoeHits > 0);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, ViperSettings.DungeonSaveBurst, true);
        var pack = hasTarget
            ? (cache is not null ? cache.MeasureTrash(frame, target) : DungeonTrashQuery.Measure(frame, target))
            : default;
        var saveTrashBurst = hasTarget && pack.IsDungeonTrash && saveBurst;
        var packDying = saveTrashBurst && pack.IsDyingPack();
        var gcdMs = GcdDuration(frame);
        var gcdLeadMs = frame.Encounter.InCombat == true && frame.ExecutionWindow.GcdRemainingMs is > 0 and { } rem ? rem : 0L;
        var nowMs = TimelineNowMs(frame);
        var effectiveNowMs = nowMs + gcdLeadMs;
        var fightRemainingMs = timeline?.FightRemainingMs(effectiveNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(effectiveNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= FightEndDumpMs;
        var downtimeSoon = downtimeInMs <= DowntimeDumpMs;
        var timelineBurstHold = IsTimelineBurstHeld(timeline, effectiveNowMs, fightRemainingMs);

        var huntersInstinctMs = Remaining(frame, HuntersInstinctStatus);
        var swiftscaledMs = Remaining(frame, SwiftscaledStatus);
        var needHuntersInstinct = level >= HuntersStingLevel && huntersInstinctMs == 0;
        var needSwiftscaled = level >= SwiftskinsStingLevel && swiftscaledMs == 0;

        var reawakenedMs = Remaining(frame, ReawakenedStatus);
        var readyToReawakenMs = Remaining(frame, ReadyToReawakenStatus);
        var inOwnBurst = reawakenedMs > 0
            || readyToReawakenMs > 0
            || FrameQuery.RecentlyUsedAction(frame, SerpentsIre.Key, 20_000);
        var raid = ViperPartyBurst.Read(frame, hasTarget ? target : null, timeline, effectiveNowMs, inOwnBurst, gcdLeadMs,
            cache?.ReadRaidBuffRemaining(frame, hasTarget ? target.ObjectId : null));
        var coilCap = level >= EnhancedRattleLevel ? RattlingCoilCap : BaseRattlingCoilCap;

        // 追击仍显示就绪，不代表宿主还有插槽。GCD 已转好时即使 0/0 空闲窗允许能力技，也要先推进战技。
        var canWeaveFollowup = !forecast
            && frame.Encounter.InCombat == true
            && frame.ExecutionWindow is { GcdRemainingMs: > 0, CanSubmitOgcd: true };

        // 1. 祖灵降临期间：只推进灵牙一式~四式与祖灵大蛇牙，并让每发传承能力技先落地；
        //    不可达时只在分支内降级远程技能或等待，严禁穿透到强碎灵蝰/蛇灵咬破坏祖灵连段。
        if (reawakenedMs > 0 && gauge.AnguineTribute > 0)
        {
            if (canWeaveFollowup && reawakenedMs > gcdMs + ProcMarginMs
                && HasPendingLegacyReady(frame, level, gauge, target, withinFollowup, native))
                return ResolverResult.NoDecision;

            var reawakenGcd = PickReawakenedGcd(frame, level, gauge, target, withinMelee, native, forecast);
            if (reawakenGcd is { } gen)
                return WeaponSkill(gen, hostile);

            return hasTarget
                ? PickRangedFallback(frame, level, target, withinRanged, gauge, native, allowUncoiled: !packDying, forecast)
                : ResolverResult.NoDecision;
        }

        // 2. 仅在能插入时为双牙、蛇尾等追击让路。
        if (canWeaveFollowup && HasPendingOgcdFollowup(frame, level, gauge, target, withinFollowup, withinRanged, aoeHits, native))
            return ResolverResult.NoDecision;

        // 3. 双刃盘蛇/盘蝰连段中途：必须先打完剩余盘蛇/盘蝰，避免被普通连击或飞蛇打断逻辑。
        if (gauge.DreadCombo != ViperDreadCombo.None)
        {
            var followCoil = PickDreadFollowup(frame, gauge, huntersInstinctMs, swiftscaledMs, target, withinMelee, aoeHits, native, forecast);
            if (followCoil is { } coil)
                return WeaponSkill(coil, hostile);
        }

        // 4. 脱离近战或原生不可达时（非群体站桩且未处群体盘蝰中）降级为保留连段的远程战技。
        var inCoilCombo = gauge.DreadCombo is ViperDreadCombo.Dreadwinder
            or ViperDreadCombo.HuntersCoil or ViperDreadCombo.SwiftskinsCoil;
        if (!meleeReach && (!aoe || inCoilCombo))
            return hasTarget
                ? PickRangedFallback(frame, level, target, withinRanged, gauge, native, allowUncoiled: !packDying, forecast)
                : ResolverResult.NoDecision;

        // 5. 祖灵降临入窗：
        //    - 确保猛袭与疾速均已覆盖祖灵窗口（低等级未解锁对应 buff 时自动放行；预备状态临近过期时抢先开出避免浪费）
        //    - 祖灵降临预备临期 / 灵力即将溢出(>=90) / 团辅窗口内按预排队落点对齐 / 奇数分钟有充裕回能时间时打单发防止溢出
        var minReawakenBuffMs = raid.RemainingMs > 0 ? ReawakenBurstBuffMinMs : ReawakenBuffMinMs;
        var buffsReadyForReawaken = (!needHuntersInstinct && huntersInstinctMs >= minReawakenBuffMs || level < HuntersStingLevel)
            && (!needSwiftscaled && swiftscaledMs >= minReawakenBuffMs || level < SwiftskinsStingLevel);
        var readyToReawakenExpiring = readyToReawakenMs is > 0 and <= 2 * NormalRecastMs
            && !needHuntersInstinct && !needSwiftscaled;
        var ireCd = FrameQuery.Action(frame, SerpentsIre.Key)?.CooldownRemainingMs ?? long.MaxValue;
        var reawakenUrgent = readyToReawakenMs is > 0 and <= 10_000
            || gauge.SerpentOffering >= SerpentOfferingCap - 10;
        var reawakenBurstWindow = raid.RemainingMs > 0;
        var hasPartyOrTimelineBurst = RaidBuffQuery.HasPartyBuffer(frame) || timeline is { HasBurstWindows: true };
        var reawakenFiller = !timelineBurstHold
            && raid.ExpectedInMs is null
            && (!hasPartyOrTimelineBurst
                || (ireCd > 50_000 && gauge.SerpentOffering >= 70));

        if (!frame.BurstDisabled
            && !packDying
            && meleeReach
            && level >= ReawakenLevel
            && Ready(frame, Reawaken, forecast: forecast)
            && (dumpBeforeFightEnd
                || readyToReawakenExpiring
                || (buffsReadyForReawaken
                    && (reawakenUrgent || reawakenBurstWindow || reawakenFiller)))
            && !downtimeSoon)
        {
            return IntentBuild.Gcd(Reawaken.Key, ActionTarget.Self);
        }

        // 6. 灵力未进祖灵时，优先建立/补足即将断档的猛袭与疾速，或倾泻将溢出的飞蛇之魂（无团辅场景积极打出高威力飞蛇之尾）。
        var viceState = FrameQuery.Action(frame, aoe ? Vicepit.Key : Vicewinder.Key);
        var viceNearCap = NearChargeCap(viceState, 3 * gcdMs);
        var coilAtCap = gauge.RattlingCoilStacks >= coilCap;
        var viceAvailable = (aoe && level >= VicepitLevel && Ready(frame, Vicepit, forecast: forecast))
            || (!aoe && level >= VicewinderLevel && ReadyOnTarget(frame, Vicewinder, target, withinMelee, native, forecast));
        var viceAllowedOnTrash = !saveTrashBurst || viceState is not { MaximumCharges: > 1 } || viceNearCap;
        var comboLast = frame.Player.Combo is { RemainingMs: > 0 } c ? c.LastActionId : 0u;
        var comboNearFinish = comboLast == HuntersSting.CanonicalId || comboLast == SwiftskinsSting.CanonicalId
            || comboLast == HuntersBite.CanonicalId || comboLast == SwiftskinsBite.CanonicalId;
        var buffsHealthyForCoil = (!needHuntersInstinct && huntersInstinctMs >= 10_000 || level < HuntersStingLevel)
            && (!needSwiftscaled && swiftscaledMs >= 10_000 || level < SwiftskinsStingLevel);

        var ireReadyWithoutOvercap = level >= SerpentsIreLevel
            && Ready(frame, SerpentsIre)
            && !HasStatus(frame, ReadyToReawakenStatus)
            && !coilAtCap;

        var hasPendingPoised = HasPendingPoised(frame, level);

        // 飞蛇之魂满层时先打一次飞蛇之尾，避免强碎灵蛇/蛇灵气浪费层数；无团辅/时间轴场景（蛇灵气未阻塞时）积极倾泻飞蛇之尾；4 人本残血小怪及已持有飞蛇续剑预备时保留以防覆写。
        if (hasTarget
            && !packDying
            && !hasPendingPoised
            && gauge.RattlingCoilStacks > 0
            && ReadyOnTarget(frame, UncoiledFury, target, withinRanged, native, forecast)
            && (coilAtCap && (viceAvailable || FrameQuery.ActionReadySoon(frame, SerpentsIre.Key, 4 * gcdMs))
                || dumpBeforeFightEnd
                || downtimeSoon
                || (!needHuntersInstinct && !needSwiftscaled && raid.RemainingMs > gcdMs)
                || (!hasPartyOrTimelineBurst && buffsHealthyForCoil && !comboNearFinish && !ireReadyWithoutOvercap)))
        {
            return IntentBuild.Gcd(UncoiledFury.Key, hostile);
        }

        // 7. 强碎灵蛇 / 强碎灵蝰（在无现成未完 1-2-3 第三段、不会溢出灵力/飞蛇之魂时插入；4 人本小怪双充能留 1 层给 Boss）：
        //    - 起手无双 buff 时直接用来快速建立猛袭+疾速
        //    - 充能即将溢出、团辅窗口内、无团辅场景随时倾泻或终战倾泻
        // 禁用群攻时飞蛇之尾与祖灵降临都不可用，满资源也要继续单体双刃连段。
        var offeringRoom = frame.AoeDisabled || gauge.SerpentOffering <= SerpentOfferingCap - 10;
        if (viceAvailable
            && viceAllowedOnTrash
            && (!coilAtCap || frame.AoeDisabled)
            && offeringRoom
            && (!comboNearFinish || needHuntersInstinct || needSwiftscaled)
            && (needHuntersInstinct || needSwiftscaled
                || viceNearCap
                || dumpBeforeFightEnd
                || !hasPartyOrTimelineBurst
                || raid.RemainingMs > 2 * gcdMs))
        {
            return WeaponSkill(aoe ? Vicepit : Vicewinder, hostile);
        }

        // 8. 飞蛇之尾：如果在团辅外有富余层数且不想把 3 层拖进下个需要连续重击的窗口，正常让 1-2-3 主轴推进；
        //    但在即将进团辅但没进祖灵、或终战前有剩余飞蛇之魂时上面已打掉，这里保底再清一次临近终战层数（4 人本残血小怪与已持飞蛇预备时保留）。
        if (hasTarget
            && !packDying
            && !hasPendingPoised
            && gauge.RattlingCoilStacks > 0
            && (dumpBeforeFightEnd || downtimeSoon)
            && ReadyOnTarget(frame, UncoiledFury, target, withinRanged, native, forecast))
        {
            return IntentBuild.Gcd(UncoiledFury.Key, hostile);
        }

        // 9. 基础 1-2-3 动态连击（自动按锐牙与双 buff 剩余时长选择最优分支）。
        var comboAction = PickBaseCombo(frame, level, aoe, target, withinMelee, comboLast, huntersInstinctMs, swiftscaledMs, native, forecast);
        if (comboAction is { } nextCombo)
            return WeaponSkill(nextCombo, hostile);

        return hasTarget && ReadyOnTarget(frame, WrithingSnap, target, withinRanged, native, forecast)
            ? IntentBuild.Gcd(WrithingSnap.Key, hostile)
            : ResolverResult.NoDecision;
    }

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context, AcrTimelineView? timeline = null, FrameCache? cache = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        var hasTarget = TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach);
        var aoeHits = CountAoeHits(frame);
        if (!hasTarget && aoeHits == 0)
            return ResolverResult.NoDecision;

        EntitySnapshot? targetOpt = hasTarget ? target : null;
        var distance = hasTarget ? FrameQuery.HitboxDistanceYalms(frame.Player, target) : null;
        var withinMelee = hasTarget && distance is <= MeleeRange;
        var withinFollowup = hasTarget && distance is <= FollowupRange;
        var withinRanged = hasTarget && distance is <= RangedReach;
        var meleeReach = hasTarget && CanReach(frame, SteelFangs, target, withinMelee);
        var hostile = hasTarget ? ActionTarget.ForObjectId(target.ObjectId) : default;

        var reawakenedMs = Remaining(frame, ReawakenedStatus);
        var readyToReawakenMs = Remaining(frame, ReadyToReawakenStatus);
        var maxTribute = level >= OuroborosLevel ? AnguineTributeCap : BaseAnguineTributeCap;
        var inReawakenWindow = reawakenedMs > 0 && gauge.AnguineTribute > 0;

        // 1. 最高优先级：祖灵传承 1–4 与蛇尾术衍生（严禁被双牙/飞蛇或低价值填充插队覆写）。
        if (TryPickSerpentOgcd(frame, gauge, target, withinFollowup, aoeHits, hostile, native, out var serpentResult))
            return serpentResult;

        // 祖灵连击窗口（1–4 式至大蛇牙）内屏蔽非传承能力技（双牙/蛇灵气/浴血等），避免 1.7s 短窗卡槽或挤占祖灵传承。
        if (!inReawakenWindow)
        {
            if (hasTarget)
            {
                if (HasStatus(frame, PoisedForTwinfangStatus) && ReadyOnTarget(frame, UncoiledTwinfang, target, withinRanged, native))
                    return IntentBuild.Ogcd(UncoiledTwinfang.Key, target: hostile);
                if (HasStatus(frame, PoisedForTwinbloodStatus) && ReadyOnTarget(frame, UncoiledTwinblood, target, withinRanged, native))
                    return IntentBuild.Ogcd(UncoiledTwinblood.Key, target: hostile);
                if (!HasStatus(frame, PoisedForTwinbloodStatus) && ReadyOnTarget(frame, UncoiledTwinfang, target, withinRanged, native))
                    return IntentBuild.Ogcd(UncoiledTwinfang.Key, target: hostile);
            }

            if (aoeHits > 0)
            {
                if (Ready(frame, TwinfangThresh) && HasStatus(frame, FellhuntersVenomStatus))
                    return SelfOgcd(TwinfangThresh);
                if (Ready(frame, TwinbloodThresh) && HasStatus(frame, FellskinsVenomStatus))
                    return SelfOgcd(TwinbloodThresh);
                // 游戏客户端会在盘蝰刚打出时同时点亮双牙乱闪/连闪，而威能状态受动作命中延迟略晚才上身，需按前置盘蝰决定首插顺序。
                if (PreferSwiftskinFollowup(frame, gauge, SwiftskinsDen.Key, HuntersDen.Key,
                        ViperDreadCombo.SwiftskinsDen, TwinbloodThresh.Key, TwinfangThresh.Key)
                    && Ready(frame, TwinbloodThresh))
                    return SelfOgcd(TwinbloodThresh);
                if (Ready(frame, TwinfangThresh))
                    return SelfOgcd(TwinfangThresh);
                if (Ready(frame, TwinbloodThresh))
                    return SelfOgcd(TwinbloodThresh);
            }

            if (HasStatus(frame, HuntersVenomStatus) && ReadyOnTarget(frame, TwinfangBite, target, withinFollowup, native))
                return IntentBuild.Ogcd(TwinfangBite.Key, target: hostile);
            if (HasStatus(frame, SwiftskinsVenomStatus) && ReadyOnTarget(frame, TwinbloodBite, target, withinFollowup, native))
                return IntentBuild.Ogcd(TwinbloodBite.Key, target: hostile);
            if (PreferSwiftskinFollowup(frame, gauge, SwiftskinsCoil.Key, HuntersCoil.Key,
                    ViperDreadCombo.SwiftskinsCoil, TwinbloodBite.Key, TwinfangBite.Key)
                && ReadyOnTarget(frame, TwinbloodBite, target, withinFollowup, native))
                return IntentBuild.Ogcd(TwinbloodBite.Key, target: hostile);
            if (ReadyOnTarget(frame, TwinfangBite, target, withinFollowup, native))
                return IntentBuild.Ogcd(TwinfangBite.Key, target: hostile);
            if (ReadyOnTarget(frame, TwinbloodBite, target, withinFollowup, native))
                return IntentBuild.Ogcd(TwinbloodBite.Key, target: hostile);
        }
        else if (hasTarget && !meleeReach && gauge.SerpentCombo == ViperSerpentCombo.None)
        {
            // 祖灵期间脱离近战打飞蛇之尾时，可顺手织入不冲突的飞蛇双牙追击。
            if (HasStatus(frame, PoisedForTwinfangStatus) && ReadyOnTarget(frame, UncoiledTwinfang, target, withinRanged, native))
                return IntentBuild.Ogcd(UncoiledTwinfang.Key, target: hostile);
            if (HasStatus(frame, PoisedForTwinbloodStatus) && ReadyOnTarget(frame, UncoiledTwinblood, target, withinRanged, native))
                return IntentBuild.Ogcd(UncoiledTwinblood.Key, target: hostile);
            if (!HasStatus(frame, PoisedForTwinbloodStatus) && ReadyOnTarget(frame, UncoiledTwinfang, target, withinRanged, native))
                return IntentBuild.Ogcd(UncoiledTwinfang.Key, target: hostile);
        }

        // 2. 蛇灵气（120s 爆发开关与时间轴对齐）与爆发药。
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(nowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(nowMs) ?? long.MaxValue;
        var timelineBurstHold = IsTimelineBurstHeld(timeline, nowMs, fightRemainingMs);
        var downtimeBurstHold = downtimeInMs is > 0 and <= 10_000;
        var inOwnBurst = reawakenedMs > 0
            || readyToReawakenMs > 0
            || FrameQuery.RecentlyUsedAction(frame, SerpentsIre.Key, 20_000);
        var raid = ViperPartyBurst.Read(frame, targetOpt, timeline, nowMs, inOwnBurst,
            cachedRaidRemainingMs: cache?.ReadRaidBuffRemaining(frame, targetOpt?.ObjectId));

        var hasPartyBuffer = RaidBuffQuery.HasPartyBuffer(frame);
        var ireWindowReady = raid.RemainingMs > 0
            || raid.ExpectedSoon(4_000)
            || !hasPartyBuffer;
        var coilCap = level >= EnhancedRattleLevel ? RattlingCoilCap : BaseRattlingCoilCap;
        var canGainCoilSafely = gauge.RattlingCoilStacks < coilCap
            || raid.RemainingMs > 0
            || frame.AoeDisabled
            || fightRemainingMs <= 15_000;

        var saveBurst = SettingQuery.ReadBoolOrDefault(context, ViperSettings.DungeonSaveBurst, true);
        var pack = hasTarget
            ? (cache is not null ? cache.MeasureTrash(frame, target) : DungeonTrashQuery.Measure(frame, target))
            : default;
        var packDying = pack.IsDungeonTrash && saveBurst && pack.IsDyingPack();

        if (!frame.BurstDisabled
            && !inReawakenWindow
            && !packDying
            && level >= SerpentsIreLevel
            && !timelineBurstHold
            && !downtimeBurstHold
            && fightRemainingMs > FightEndDumpMs
            && Ready(frame, SerpentsIre)
            && !HasStatus(frame, ReadyToReawakenStatus)
            && canGainCoilSafely
            && (meleeReach || (hasTarget && CanReach(frame, WrithingSnap, target, withinRanged)) || aoeHits > 0)
            && ireWindowReady)
        {
            return SelfOgcd(SerpentsIre);
        }

        if (!frame.BurstDisabled
            && meleeReach
            && (readyToReawakenMs > 0 || (reawakenedMs > 0 && gauge.AnguineTribute == maxTribute))
            && hasTarget
            && target is ({ IsBoss: true } or { IsDummy: true })
            && ViperPartyBurst.Phase(frame) is <= 22_000
            && SettingQuery.ReadBoolOrDefault(context, ViperSettings.Potion, false)
            && FrameQuery.ActionReady(frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        // 3. 生命危机自保（受宿主自动减伤开关控制；祖灵连 1–4 窗口内暂缓以防挤占传承）
        if (frame.AutoMitigationEnabled
            && !inReawakenWindow
            && FrameQuery.HpPercent(frame.Player) is <= 55
            && level >= BloodbathLevel && (meleeReach || aoeHits > 0) && Ready(frame, Bloodbath))
            return SelfOgcd(Bloodbath);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult PickRangedFallback(
        ICombatFrame frame,
        byte level,
        in EntitySnapshot target,
        bool withinRanged,
        in ViperGauge gauge,
        ulong? native,
        bool allowUncoiled,
        bool forecast = false)
    {
        var hostile = ActionTarget.ForObjectId(target.ObjectId);
        if (allowUncoiled
            && !HasPendingPoised(frame, level)
            && gauge.RattlingCoilStacks > 0
            && ReadyOnTarget(frame, UncoiledFury, target, withinRanged, native, forecast))
        {
            return IntentBuild.Gcd(UncoiledFury.Key, hostile);
        }

        return ReadyOnTarget(frame, WrithingSnap, target, withinRanged, native, forecast)
            ? IntentBuild.Gcd(WrithingSnap.Key, hostile)
            : ResolverResult.NoDecision;
    }

    private static ActionCatalogEntry? PickReawakenedGcd(
        ICombatFrame frame,
        byte level,
        in ViperGauge gauge,
        in EntitySnapshot target,
        bool withinMelee,
        ulong? native,
        bool forecast)
    {
        if (level >= OuroborosLevel && gauge.AnguineTribute == 1 && ReadyOnTarget(frame, Ouroboros, target, withinMelee, native, forecast))
            return Ouroboros;

        var maxTribute = level >= OuroborosLevel ? AnguineTributeCap : BaseAnguineTributeCap;
        if (gauge.AnguineTribute == maxTribute && ReadyOnTarget(frame, FirstGeneration, target, withinMelee, native, forecast))
            return FirstGeneration;
        if (gauge.AnguineTribute == maxTribute - 1 && ReadyOnTarget(frame, SecondGeneration, target, withinMelee, native, forecast))
            return SecondGeneration;
        if (gauge.AnguineTribute == maxTribute - 2 && ReadyOnTarget(frame, ThirdGeneration, target, withinMelee, native, forecast))
            return ThirdGeneration;
        if (gauge.AnguineTribute == maxTribute - 3 && ReadyOnTarget(frame, FourthGeneration, target, withinMelee, native, forecast))
            return FourthGeneration;

        return null;
    }

    private static ActionCatalogEntry? PickDreadFollowup(
        ICombatFrame frame,
        in ViperGauge gauge,
        long huntersInstinctMs,
        long swiftscaledMs,
        in EntitySnapshot target,
        bool withinMelee,
        int aoeHits,
        ulong? native,
        bool forecast)
    {
        switch (gauge.DreadCombo)
        {
            case ViperDreadCombo.Dreadwinder:
                if (swiftscaledMs <= huntersInstinctMs && ReadyOnTarget(frame, SwiftskinsCoil, target, withinMelee, native, forecast))
                    return SwiftskinsCoil;
                return ReadyOnTarget(frame, HuntersCoil, target, withinMelee, native, forecast) ? HuntersCoil
                    : ReadyOnTarget(frame, SwiftskinsCoil, target, withinMelee, native, forecast) ? SwiftskinsCoil : null;

            case ViperDreadCombo.HuntersCoil:
                return ReadyOnTarget(frame, SwiftskinsCoil, target, withinMelee, native, forecast) ? SwiftskinsCoil : null;

            case ViperDreadCombo.SwiftskinsCoil:
                return ReadyOnTarget(frame, HuntersCoil, target, withinMelee, native, forecast) ? HuntersCoil : null;

            case ViperDreadCombo.PitOfDread:
                if (aoeHits <= 0)
                    return null;
                if (swiftscaledMs <= huntersInstinctMs && Ready(frame, SwiftskinsDen, forecast: forecast))
                    return SwiftskinsDen;
                return Ready(frame, HuntersDen, forecast: forecast) ? HuntersDen
                    : Ready(frame, SwiftskinsDen, forecast: forecast) ? SwiftskinsDen : null;

            case ViperDreadCombo.HuntersDen:
                return aoeHits > 0 && Ready(frame, SwiftskinsDen, forecast: forecast) ? SwiftskinsDen : null;

            case ViperDreadCombo.SwiftskinsDen:
                return aoeHits > 0 && Ready(frame, HuntersDen, forecast: forecast) ? HuntersDen : null;

            default:
                return null;
        }
    }

    private static ActionCatalogEntry? PickBaseCombo(
        ICombatFrame frame,
        byte level,
        bool aoe,
        in EntitySnapshot target,
        bool withinMelee,
        uint comboLast,
        long huntersInstinctMs,
        long swiftscaledMs,
        ulong? native,
        bool forecast)
    {
        if (aoe && level >= SteelMawLevel)
        {
            if (comboLast == HuntersBite.CanonicalId || comboLast == SwiftskinsBite.CanonicalId)
            {
                if (level >= AoeFinisherLevel)
                {
                    if (HasStatus(frame, GrimskinsVenomStatus) && Ready(frame, BloodiedMaw, forecast: forecast))
                        return BloodiedMaw;
                    if (Ready(frame, JaggedMaw, forecast: forecast))
                        return JaggedMaw;
                    if (Ready(frame, BloodiedMaw, forecast: forecast))
                        return BloodiedMaw;
                }
            }

            if (comboLast == SteelMaw.CanonicalId || comboLast == ReavingMaw.CanonicalId)
            {
                if (level >= SwiftskinsBiteLevel
                    && (swiftscaledMs == 0
                        || (huntersInstinctMs > BuffRefreshHorizonMs && swiftscaledMs < BuffRefreshHorizonMs)
                        || (swiftscaledMs <= huntersInstinctMs && huntersInstinctMs >= BuffRefreshHorizonMs))
                    && Ready(frame, SwiftskinsBite, forecast: forecast))
                    return SwiftskinsBite;
                if (Ready(frame, HuntersBite, forecast: forecast))
                    return HuntersBite;
                if (Ready(frame, SwiftskinsBite, forecast: forecast))
                    return SwiftskinsBite;
            }

            if (level >= ReavingMawLevel && HasStatus(frame, HonedReaversStatus) && Ready(frame, ReavingMaw, forecast: forecast))
                return ReavingMaw;
            if (Ready(frame, SteelMaw, forecast: forecast))
                return SteelMaw;
        }

        if (comboLast == HuntersSting.CanonicalId)
        {
            if (level >= FinisherLevel)
            {
                if (HasStatus(frame, FlanksbaneVenomStatus) && ReadyOnTarget(frame, FlanksbaneFang, target, withinMelee, native, forecast))
                    return FlanksbaneFang;
                if (ReadyOnTarget(frame, FlankstingStrike, target, withinMelee, native, forecast))
                    return FlankstingStrike;
                if (ReadyOnTarget(frame, FlanksbaneFang, target, withinMelee, native, forecast))
                    return FlanksbaneFang;
            }
        }
        else if (comboLast == SwiftskinsSting.CanonicalId)
        {
            if (level >= FinisherLevel)
            {
                if (HasStatus(frame, HindsbaneVenomStatus) && ReadyOnTarget(frame, HindsbaneFang, target, withinMelee, native, forecast))
                    return HindsbaneFang;
                if (ReadyOnTarget(frame, HindstingStrike, target, withinMelee, native, forecast))
                    return HindstingStrike;
                if (ReadyOnTarget(frame, HindsbaneFang, target, withinMelee, native, forecast))
                    return HindsbaneFang;
            }
        }
        else if (comboLast == SteelFangs.CanonicalId || comboLast == ReavingFangs.CanonicalId)
        {
            var preferSwiftskin = level >= SwiftskinsStingLevel
                && (swiftscaledMs == 0
                    || (huntersInstinctMs > BuffRefreshHorizonMs && swiftscaledMs < BuffRefreshHorizonMs)
                    || (huntersInstinctMs > BuffRefreshHorizonMs
                        && swiftscaledMs > BuffRefreshHorizonMs
                        && (HasStatus(frame, HindstungVenomStatus) || HasStatus(frame, HindsbaneVenomStatus)))
                    || (swiftscaledMs < huntersInstinctMs && !HasStatus(frame, FlankstungVenomStatus) && !HasStatus(frame, FlanksbaneVenomStatus)));

            if (preferSwiftskin && ReadyOnTarget(frame, SwiftskinsSting, target, withinMelee, native, forecast))
                return SwiftskinsSting;
            if (ReadyOnTarget(frame, HuntersSting, target, withinMelee, native, forecast))
                return HuntersSting;
            if (ReadyOnTarget(frame, SwiftskinsSting, target, withinMelee, native, forecast))
                return SwiftskinsSting;
        }

        if (level >= ReavingFangsLevel && HasStatus(frame, HonedReaversStatus) && ReadyOnTarget(frame, ReavingFangs, target, withinMelee, native, forecast))
            return ReavingFangs;
        return ReadyOnTarget(frame, SteelFangs, target, withinMelee, native, forecast) ? SteelFangs : null;
    }

    private static bool HasPendingLegacyReady(
        ICombatFrame frame,
        byte level,
        in ViperGauge gauge,
        in EntitySnapshot target,
        bool withinFollowup,
        ulong? native)
    {
        if (level < LegacyLevel)
            return false;

        return gauge.SerpentCombo switch
        {
            ViperSerpentCombo.FirstLegacy => ReadyOnTarget(frame, FirstLegacy, target, withinFollowup, native),
            ViperSerpentCombo.SecondLegacy => ReadyOnTarget(frame, SecondLegacy, target, withinFollowup, native),
            ViperSerpentCombo.ThirdLegacy => ReadyOnTarget(frame, ThirdLegacy, target, withinFollowup, native),
            ViperSerpentCombo.FourthLegacy => ReadyOnTarget(frame, FourthLegacy, target, withinFollowup, native),
            _ => false
        };
    }

    private static bool TryPickSerpentOgcd(
        ICombatFrame frame,
        in ViperGauge gauge,
        in EntitySnapshot target,
        bool withinFollowup,
        int aoeHits,
        ActionTarget hostile,
        ulong? native,
        out ResolverResult result)
    {
        if (gauge.SerpentCombo switch
        {
            ViperSerpentCombo.FirstLegacy => FirstLegacy,
            ViperSerpentCombo.SecondLegacy => SecondLegacy,
            ViperSerpentCombo.ThirdLegacy => ThirdLegacy,
            ViperSerpentCombo.FourthLegacy => FourthLegacy,
            ViperSerpentCombo.LastLash => LastLash,
            ViperSerpentCombo.DeathRattle => DeathRattle,
            _ => (ActionCatalogEntry?)null
        } is { } serpentOgcd)
        {
            if (serpentOgcd.TargetCompatibility == ActionTargetCompatibility.Self)
            {
                if (aoeHits > 0 && Ready(frame, serpentOgcd))
                {
                    result = SelfOgcd(serpentOgcd);
                    return true;
                }
            }
            else if (ReadyOnTarget(frame, serpentOgcd, target, withinFollowup, native))
            {
                result = IntentBuild.Ogcd(serpentOgcd.Key, target: hostile);
                return true;
            }
        }

        result = default;
        return false;
    }

    private static bool HasPendingPoised(ICombatFrame frame, byte level) =>
        level >= UncoiledTwinLevel
        && (HasStatus(frame, PoisedForTwinfangStatus) || HasStatus(frame, PoisedForTwinbloodStatus));

    private static bool HasPendingOgcdFollowup(
        ICombatFrame frame,
        byte level,
        in ViperGauge gauge,
        in EntitySnapshot target,
        bool withinFollowup,
        bool withinRanged,
        int aoeHits,
        ulong? native)
    {
        if (level >= UncoiledTwinLevel
            && (ReadyOnTarget(frame, UncoiledTwinfang, target, withinRanged, native)
                || ReadyOnTarget(frame, UncoiledTwinblood, target, withinRanged, native)))
            return true;

        if (ReadyOnTarget(frame, TwinfangBite, target, withinFollowup, native)
            || ReadyOnTarget(frame, TwinbloodBite, target, withinFollowup, native))
            return true;
        if (level >= DeathRattleLevel && gauge.SerpentCombo == ViperSerpentCombo.DeathRattle
            && ReadyOnTarget(frame, DeathRattle, target, withinFollowup, native))
            return true;

        // 与 Ogcd 的可命中条件一致，避免离开近战后一直等待打不到的群体追击。
        if (aoeHits > 0)
        {
            if (Ready(frame, TwinfangThresh) || Ready(frame, TwinbloodThresh))
                return true;
            if (level >= LastLashLevel && gauge.SerpentCombo == ViperSerpentCombo.LastLash && Ready(frame, LastLash))
                return true;
        }

        return false;
    }

    private static bool PreferSwiftskinFollowup(
        ICombatFrame frame,
        in ViperGauge gauge,
        ActionCatalogKey swiftskinTrigger,
        ActionCatalogKey hunterTrigger,
        ViperDreadCombo swiftskinDreadCombo,
        ActionCatalogKey twinbloodFollowup,
        ActionCatalogKey twinfangFollowup)
    {
        var sinceMs = frame.Header.SampledAtMs - 6_000;
        long swiftskinSeq = 0, hunterSeq = 0, bloodSeq = 0, fangSeq = 0;

        foreach (ref readonly var entry in frame.ExecutionHistory.Entries.Span)
        {
            if (entry.OccurredAtMs < sinceMs
                || entry.State is not (ExecutionHistoryState.Submitted or ExecutionHistoryState.Confirmed))
                continue;

            if (entry.ActionKey == swiftskinTrigger && entry.Sequence > swiftskinSeq)
                swiftskinSeq = entry.Sequence;
            else if (entry.ActionKey == hunterTrigger && entry.Sequence > hunterSeq)
                hunterSeq = entry.Sequence;
            else if (entry.ActionKey == twinbloodFollowup && entry.Sequence > bloodSeq)
                bloodSeq = entry.Sequence;
            else if (entry.ActionKey == twinfangFollowup && entry.Sequence > fangSeq)
                fangSeq = entry.Sequence;
        }

        if (swiftskinSeq > 0 || hunterSeq > 0)
            return swiftskinSeq > hunterSeq && swiftskinSeq > bloodSeq && swiftskinSeq > fangSeq;

        return gauge.DreadCombo == swiftskinDreadCombo;
    }

    private static bool IsTimelineBurstHeld(AcrTimelineView? timeline, long nowMs, long fightRemainingMs)
    {
        if (timeline is not { HasBurstWindows: true } || timeline.IsBurstAllowed(nowMs))
            return false;

        var nextIn = timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= TimelineBurstHoldMaxWaitMs
            && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static int CountAoeHits(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return 0;

        return TargetQuery.CountHostileInCircle(frame.Entities.Span, position, CircleRadius);
    }

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : NormalRecastMs;

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    private static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Viper, MinLevel, MaxLevel, out level);

    internal static bool TryState(ICombatFrame frame, out byte level, out ViperGauge gauge)
    {
        gauge = frame.JobGauge?.Viper ?? default;
        return TryLevel(frame, out level) && frame.JobGauge?.Viper is not null;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var id)
            && Accepts(action, id)
            && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;

        return forecast
            && ActionReadyQuery.TryReadyByResolved(state, action,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && Accepts(action, future);
    }

    private static bool ReadyOnTarget(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        in EntitySnapshot target,
        bool withinGeometryRange,
        ulong? native = null,
        bool forecast = false) =>
        Ready(frame, action, native, forecast) && CanReach(frame, action, target, withinGeometryRange);

    private static bool CanReach(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        in EntitySnapshot target,
        bool withinGeometryRange) =>
        action.TargetCompatibility == ActionTargetCompatibility.Self
        || (target.ObjectId != 0
            && (target.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == target.ObjectId)
            && TargetQuery.CanReach(frame, action.Key, target.ObjectId, withinGeometryRange));

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;
}
