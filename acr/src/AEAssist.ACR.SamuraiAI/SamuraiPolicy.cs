using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist4.Jobs.Samurai.SamuraiActions;
using static AEAssist4.Jobs.Samurai.SamuraiJobFacts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>按三闪居合、彼岸花 DoT、燕回返、意气冲天/奥义斩浪/残心与剑气防溢出选择武士动作。</summary>
internal static class SamuraiPolicy
{
    private const long ProcMarginMs = 250;
    private const long EnpiPullLeadMs = 500;
    private const long HiganbanaRefreshMs = 5_000;
    private const long HiganbanaBurstRefreshMs = 8_000;
    private const long HiganbanaMinHorizonMs = 24_000;
    private const byte KenkiOvercapThreshold = 85;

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
            || !TryLevel(frame, out var level)
            || HasStatus(frame, TrueNorthStatus)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _)
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            return JobActionPositional.None;
        }

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        var withinMelee = distance is <= MeleeRange;
        var meleeReach = CanReach(frame, Hakaze, target, withinMelee);
        var nativeMeleeBlocked = withinMelee && frame.IsActionTargetReachable(Hakaze.Key, target.ObjectId) == false;
        var moving = FrameQuery.CannotHardcast(frame);
        var hostile = ActionTarget.ForObjectId(target.ObjectId);
        var predicted = PickCombatGcd(frame, context, timeline, cache, level, target, distance, withinMelee, meleeReach, nativeMeleeBlocked, moving, hostile, forecast: true);
        if (predicted.Outcome != ResolverOutcome.Execute || predicted.Intent.Kind != ActionKind.Gcd)
            return JobActionPositional.None;

        return FrameQuery.Action(frame, predicted.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    public static ResolverResult Gcd(ICombatFrame frame, IResolverContext? context, AcrTimelineView? timeline = null, FrameCache? cache = null)
    {
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.SamuraiMeditateStatus) is { } channelHold)
            return channelHold;

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMelee = distance is <= MeleeRange;
        var meleeReach = target is { } meleeTarget && CanReach(frame, Hakaze, meleeTarget, withinMelee);
        var nativeMeleeBlocked = target is { } blockedTarget && withinMelee && frame.IsActionTargetReachable(Hakaze.Key, blockedTarget.ObjectId) == false;
        var moving = FrameQuery.CannotHardcast(frame);
        var hostile = target is { } selectedTarget ? ActionTarget.ForObjectId(selectedTarget.ObjectId) : default;

        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
            return countdown <= EnpiPullLeadMs
                && target is { } preTarget
                && (preTarget.IsBoss == true || preTarget.IsDummy == true)
                && SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.CountdownPull, false)
                && ReadyOnTarget(frame, preTarget, distance is <= EnpiRange, Enpi)
                ? IntentBuild.Gcd(Enpi.Key, hostile, prePull: true)
                : ResolverResult.NoDecision;

        var allowCountdownZeroPull = SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.CountdownPull, false)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && frame.Encounter.CountdownRemainingMs is >= 0 and <= EnpiPullLeadMs;
        var bypassedOutOfCombatForPull = frame.Encounter.InCombat != true
            && !frame.IsProactiveAttack
            && !FrameQuery.IsCurrentTargetInCombat(frame);
        if (bypassedOutOfCombatForPull && !allowCountdownZeroPull)
            return ResolverResult.NoDecision;

        var result = PickCombatGcd(frame, context, timeline, cache, level, target, distance, withinMelee, meleeReach, nativeMeleeBlocked, moving, hostile, forecast: false);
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
        EntitySnapshot? target,
        float? distance,
        bool withinMelee,
        bool meleeReach,
        bool nativeMeleeBlocked,
        bool moving,
        ActionTarget hostile,
        bool forecast)
    {
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.DungeonSaveBurst, true);
        var pack = target is { } packTarget
            ? (cache is not null ? cache.MeasureTrash(frame, packTarget) : DungeonTrashQuery.Measure(frame, packTarget))
            : default;
        var packDying = target is not null && pack.IsDungeonTrash && saveBurst && pack.IsDyingPack();
        var skipTrashHiganbana = target is not null && pack.IsDungeonTrash && saveBurst
            && pack.IsDyingPack(maxSingleHp: 40f, maxPackAvgHp: 45f);

        var (circleHits, gokenHits) = NearbyTargets(frame);
        if (target is null && circleHits == 0 && gokenHits == 0)
            return ResolverResult.NoDecision;
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var gauge = frame.JobGauge?.Samurai;
        var sen = gauge?.Sen ?? SamuraiSen.None;
        var senCount = BitOperations.PopCount((uint)sen);
        var hasMeikyo = HasStatus(frame, MeikyoShisuiStatus);
        var hasTendo = level >= TendoLevel && HasStatus(frame, TendoStatus);
        var hasFugetsu = level < JinpuLevel || HasStatus(frame, FugetsuStatus);
        var hasFuka = level < ShifuLevel || HasStatus(frame, FukaStatus);

        var inOwnBurst = hasTendo
            || HasStatus(frame, OgiNamikiriReadyStatus)
            || HasStatus(frame, ZanshinReadyStatus)
            || FrameQuery.RecentlyUsedAction(frame, Ikishoten.Key, 20_000);
        var raid = SamuraiPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst,
            cache?.ReadRaidBuffRemaining(frame, target?.ObjectId));
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);

        // 1. 立即兑现已触发的燕回返（含回返斩浪、天道回返与常规回返）。
        var kaeshiNamikiriReady = gauge?.Kaeshi == SamuraiKaeshi.Namikiri;
        var kaeshiSetsugekkaReady = gauge?.Kaeshi == SamuraiKaeshi.Setsugekka
            || HasStatus(frame, TsubameGaeshiReadyStatus)
            || HasStatus(frame, TendoKaeshiSetsugekkaReadyStatus);
        var kaeshiGokenReady = gauge?.Kaeshi == SamuraiKaeshi.Goken
            || HasStatus(frame, TsubameGaeshiReadyStatus)
            || HasStatus(frame, TendoKaeshiGokenReadyStatus);

        if (kaeshiNamikiriReady && ReadyOnTarget(frame, KaeshiNamikiri, target, distance is <= ConeRadius, forecast))
            return IntentBuild.Gcd(KaeshiNamikiri.Key, hostile);

        if (kaeshiGokenReady && !frame.AoeDisabled && gokenHits >= 3)
        {
            if (Ready(frame, TendoKaeshiGoken, forecast))
                return SelfGcd(TendoKaeshiGoken);
            if (Ready(frame, KaeshiGoken, forecast))
                return SelfGcd(KaeshiGoken);
        }

        if (kaeshiSetsugekkaReady && ReadyOnTarget(frame, TendoKaeshiSetsugekka, target, distance is <= IaijutsuRange, forecast))
            return IntentBuild.Gcd(TendoKaeshiSetsugekka.Key, hostile);
        if (kaeshiSetsugekkaReady && ReadyOnTarget(frame, KaeshiSetsugekka, target, distance is <= IaijutsuRange, forecast))
            return IntentBuild.Gcd(KaeshiSetsugekka.Key, hostile);
        if (kaeshiGokenReady && !frame.AoeDisabled && gokenHits > 0)
        {
            if (Ready(frame, TendoKaeshiGoken, forecast))
                return SelfGcd(TendoKaeshiGoken);
            if (Ready(frame, KaeshiGoken, forecast))
                return SelfGcd(KaeshiGoken);
        }

        // 2. 奥义斩浪：优先落在风月+风花与团辅窗内，临期/停手/终战前抢救（移动中暂缓读条）。
        var ogiRemaining = Remaining(frame, OgiNamikiriReadyStatus);
        var ogiReady = !moving && ogiRemaining > 0 && ReadyOnTarget(frame, OgiNamikiri, target, distance is <= ConeRadius, forecast);
        if (ogiReady && (ogiRemaining <= gcdMs + 1_500 || dumpBeforeFightEnd || downtimeSoon
            || hasFugetsu && hasFuka && (raid.RemainingMs > ProcMarginMs || inOwnBurst || !expectedSoon || ogiRemaining <= 10_000)))
        {
            return IntentBuild.Gcd(OgiNamikiri.Key, hostile);
        }

        // 3. 居合术：3 闪雪月花（优先天道）与 3+ 目标 2 闪五剑（移动中暂缓读条居合）。
        if (!moving && senCount == 3)
        {
            if (hasTendo && ReadyOnTarget(frame, TendoSetsugekka, target, distance is <= IaijutsuRange, forecast))
                return IntentBuild.Gcd(TendoSetsugekka.Key, hostile);
            if (ReadyOnTarget(frame, MidareSetsugekka, target, distance is <= IaijutsuRange, forecast))
                return IntentBuild.Gcd(MidareSetsugekka.Key, hostile);
        }

        var useAoeRotation = !frame.AoeDisabled
            && (circleHits >= 3 || !nativeMeleeBlocked && !meleeReach && circleHits > 0 && (level >= FukoLevel || hasMeikyo && level >= MangetsuLevel));
        // 40–49 级还没有雪风，月花两闪已是上限。保留两闪会卡住下次彼岸花。
        var useAoeIaijutsu = !frame.AoeDisabled && (gokenHits >= 3
            || level is >= TenkaGokenLevel and < YukikazeLevel && gokenHits > 0
            || !nativeMeleeBlocked && !meleeReach && gokenHits > 0 && (sen & SamuraiSen.Setsu) == 0 && !hasMeikyo);
        if (!moving && senCount == 2 && useAoeIaijutsu)
        {
            if (hasTendo && Ready(frame, TendoGoken, forecast))
                return SelfGcd(TendoGoken);
            if (Ready(frame, TenkaGoken, forecast))
                return SelfGcd(TenkaGoken);
        }

        // 4. 1 闪彼岸花 DoT：确保风月快照、尊重时间轴黑名单/离场/停手且避免打断明镜三闪，4 人本残血小怪跳过。
        var needsHiganbana = !skipTrashHiganbana && target is { } higanTarget
            && NeedsHiganbana(frame, higanTarget, level, timeline, timelineNowMs,
                fightRemainingMs, downtimeInMs, gcdMs, raid.RemainingMs, !frame.AoeDisabled && gokenHits >= 3);
        if (!moving && senCount == 1 && !hasMeikyo && hasFugetsu && needsHiganbana
            && ReadyOnTarget(frame, Higanbana, target, distance is <= IaijutsuRange, forecast))
        {
            return IntentBuild.Gcd(Higanbana.Key, hostile);
        }

        // 5. 明镜止水期间直接按缺闪优先级打出高威结尾战技，同时补齐风月/风花；
        //    若近战单体不可达且 5m 圈内仍有 2+ 目标，降级满月/樱花避免浪费明镜或断 buff。
        if (hasMeikyo)
        {
            var meikyoSkill = PickMeikyoWeaponskill(frame, level, target, withinMelee, sen, useAoeRotation, circleHits, forecast);
            if (meikyoSkill is { } selectedMeikyo)
                return WeaponSkill(selectedMeikyo, hostile);
        }

        // 6. 常规连击：维持风月/风花与三闪循环。
        var comboSkill = PickNormalCombo(frame, target, level, distance, withinMelee, sen, senCount,
            needsHiganbana, useAoeRotation, circleHits, forecast);
        if (comboSkill is { } selectedCombo)
            return WeaponSkill(selectedCombo, hostile);

        // 7. 离开近战范围或原生不可达时使用燕飞过渡。
        if (!meleeReach && ReadyOnTarget(frame, Enpi, target, distance is <= EnpiRange, forecast))
            return IntentBuild.Gcd(Enpi.Key, hostile);

        return ResolverResult.NoDecision;
    }

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context, AcrTimelineView? timeline = null, FrameCache? cache = null)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.SamuraiMeditateStatus) is { } channelHold)
            return channelHold;

        if (PersonalDefense(frame, level) is { } defense)
            return defense;

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMelee = distance is <= MeleeRange;
        var melee = CanReach(frame, Hakaze, target, withinMelee);
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var (circleHits, gokenHits) = NearbyTargets(frame);
        var hasUptime = melee || !frame.AoeDisabled && circleHits > 0;
        if (target is null && !hasUptime)
            return ResolverResult.NoDecision;

        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var gauge = frame.JobGauge?.Samurai;
        var kenki = gauge?.Kenki ?? 0;
        var meditation = gauge?.MeditationStacks ?? 0;
        var sen = gauge?.Sen ?? SamuraiSen.None;
        var senCount = BitOperations.PopCount((uint)sen);
        var hasMeikyo = HasStatus(frame, MeikyoShisuiStatus);
        var hasTendo = level >= TendoLevel && HasStatus(frame, TendoStatus);
        var hasFugetsu = level < JinpuLevel || HasStatus(frame, FugetsuStatus);
        var hasZanshinReady = level >= ZanshinLevel && HasStatus(frame, ZanshinReadyStatus);

        var inOwnBurst = hasTendo
            || HasStatus(frame, OgiNamikiriReadyStatus)
            || hasZanshinReady
            || FrameQuery.RecentlyUsedAction(frame, Ikishoten.Key, 20_000);
        var raid = SamuraiPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst,
            cache?.ReadRaidBuffRemaining(frame, target?.ObjectId));
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);

        var saveBurst = SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.DungeonSaveBurst, true);
        var pack = target is { } packTarget
            ? (cache is not null ? cache.MeasureTrash(frame, packTarget) : DungeonTrashQuery.Measure(frame, packTarget))
            : default;
        var saveTrashBurst = pack.IsDungeonTrash && saveBurst;
        var packDying = saveTrashBurst && pack.IsDyingPack();
        var skipTrashHiganbana = saveTrashBurst && pack.IsDyingPack(maxSingleHp: 40f, maxPackAvgHp: 45f);

        // 1. 意气冲天：剑气 <= 50 且非禁止爆发时优先开启，生成奥义斩浪与残心预备（残血小怪保留）。
        var ikishotenState = FrameQuery.Action(frame, Ikishoten.Key);
        var ikishotenSoon = !frame.BurstDisabled && !packDying && level >= IkishotenLevel
            && ikishotenState is { IsUnlocked: true, CooldownRemainingMs: >= 0 and var ikiCd } && ikiCd <= 2 * gcdMs;
        if (!frame.BurstDisabled && !packDying && hasUptime && kenki <= KenkiCap - IkishotenKenkiGain
            && fightRemainingMs > 2 * gcdMs && downtimeInMs > 5_000 && Ready(frame, Ikishoten)
            && (raid.RemainingMs > 0 || !expectedSoon || dumpBeforeFightEnd))
        {
            return SelfOgcd(Ikishoten);
        }

        // 2. 刚力爆发药（可选开关，偶数分钟或自身爆发窗内，需双插余裕防卡读条后摇）。
        if (!frame.BurstDisabled && melee && hasFugetsu && downtimeInMs > 15_000
            && (inOwnBurst || raid.RemainingMs > ProcMarginMs)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && SamuraiPartyBurst.Phase(frame) is <= 22_000
            && frame.ExecutionWindow.RemainingWeaveCapacity >= 2
            && SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.Potion, false)
            && FrameQuery.ActionReady(frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        // 3. 明镜止水：不在连击中段、无现成明镜/天道时，防满层溢出或对齐团辅开启；
        //    若双 buff 已在身且急需补 1 闪彼岸花，优先让 2 段雪风补齐 DoT 再交第二层明镜；
        //    4 人本小怪双充能仅满 2 层或临近溢出交 1 留 1 给 Boss，残血小怪全等级保留。
        var lastCombo = frame.Player.Combo is { RemainingMs: > 0 } activeCombo ? activeCombo.LastActionId : 0;
        var midBranchCombo = lastCombo == Jinpu.CanonicalId || lastCombo == Shifu.CanonicalId;
        var meikyoState = FrameQuery.Action(frame, MeikyoShisui.Key);
        var nearMeikyoCap = NearChargeCap(meikyoState, 3 * gcdMs)
            || meikyoState is { CurrentCharges: >= 1, MaximumCharges: 1 };
        var ikiCooldownMs = ikishotenState?.CooldownRemainingMs ?? long.MaxValue;
        var waitForHiganbana = !nearMeikyoCap
            && !skipTrashHiganbana
            && target is { } enemyTarget
            && senCount <= 1
            && (circleHits < 3 || frame.AoeDisabled)
            && hasFugetsu
            && (level < ShifuLevel || HasStatus(frame, FukaStatus))
            && NeedsHiganbana(frame, enemyTarget, level, timeline, timelineNowMs,
                fightRemainingMs, downtimeInMs, gcdMs, raid.RemainingMs, !frame.AoeDisabled && gokenHits >= 3);
        var meikyoWindowReady = saveTrashBurst
            ? !packDying && (meikyoState is not { MaximumCharges: > 1 } || nearMeikyoCap)
            : nearMeikyoCap || raid.RemainingMs > ProcMarginMs || (!expectedSoon && ikiCooldownMs > 55_000);
        if (!frame.BurstDisabled && hasUptime && !hasMeikyo && !hasTendo && !midBranchCombo
            && senCount < 3 && fightRemainingMs > 2 * gcdMs && downtimeInMs > 4_000
            && !waitForHiganbana
            && Ready(frame, MeikyoShisui)
            && meikyoWindowReady)
        {
            return SelfOgcd(MeikyoShisui);
        }

        // 4. 必杀剑·闪影 / 必杀剑·红莲（共享复唱，等待风月增伤，残血小怪保留；若残心临期且剑气不足兼顾则先打残心）。
        var zanshinRemaining = Remaining(frame, ZanshinReadyStatus);
        var urgentZanshinBeforeSenei = hasZanshinReady
            && zanshinRemaining <= 6_000
            && kenki is >= ZanshinCost and < ZanshinCost + SeneiGurenCost
            && ReadyOnTarget(frame, Zanshin, target, distance is <= ConeRadius);
        var useAoeKenki = !frame.AoeDisabled && circleHits >= 3;
        var seneiReady = ReadyOnTarget(frame, Senei, target, withinMelee);
        var gurenReady = ReadyOnTarget(frame, Guren, target, distance is <= LineLength);
        if (!frame.BurstDisabled && !packDying && !urgentZanshinBeforeSenei && hasUptime
            && (hasFugetsu || dumpBeforeFightEnd) && kenki >= SeneiGurenCost
            && (raid.RemainingMs > ProcMarginMs || !expectedSoon || dumpBeforeFightEnd))
        {
            if (!frame.AoeDisabled && gurenReady && target is { } aim && GurenHitsAnotherEnemy(frame, aim))
                return IntentBuild.Ogcd(Guren.Key, target: hostile);
            if (seneiReady)
                return IntentBuild.Ogcd(Senei.Key, target: hostile);
            if (level < SeneiLevel && gurenReady)
                return IntentBuild.Ogcd(Guren.Key, target: hostile);
        }

        // 5. 残心（Lv96+，50 剑气，优先落在团辅或防过期）。
        if (hasZanshinReady && kenki >= ZanshinCost
            && ReadyOnTarget(frame, Zanshin, target, distance is <= ConeRadius)
            && (raid.RemainingMs > ProcMarginMs || !expectedSoon || zanshinRemaining <= 6_000
                || dumpBeforeFightEnd || downtimeSoon))
        {
            return IntentBuild.Ogcd(Zanshin.Key, target: hostile);
        }

        // 6. 照破（3 层剑压满即用，绝不在居合术/奥义斩浪前溢出）。
        if (meditation >= MeditationCap && ReadyOnTarget(frame, Shoha, target, distance is <= LineLength)
            && (raid.RemainingMs > ProcMarginMs || !expectedSoon || senCount >= 2
                || HasStatus(frame, OgiNamikiriReadyStatus) || dumpBeforeFightEnd || downtimeSoon))
        {
            return IntentBuild.Ogcd(Shoha.Key, target: hostile);
        }

        // 7. 自动真北：目标非全向且下一发真实 GCD 需要背/侧身位（月光/花车，排除 AoE/雪风/居合/斩浪）时开启，且不阻塞上述爆发能力技。
        if (melee && target is not { IsOmnidirectional: true }
            && level >= TrueNorthLevel && SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.AutoTrueNorth, true)
            && !HasStatus(frame, TrueNorthStatus) && Ready(frame, TrueNorth)
            && (hasMeikyo && senCount < 3 || midBranchCombo)
            && EvaluateDesiredPositional(frame, context, timeline, cache) is JobActionPositional.Rear or JobActionPositional.Flank)
        {
            return SelfOgcd(TrueNorth);
        }

        // 8. 叶隐：仅在停手/终战前无法完成居合术读条时把余闪折算为剑气。
        if (senCount > 0 && (fightRemainingMs <= gcdMs || downtimeInMs <= 1_400) && Ready(frame, Hagakure))
            return SelfOgcd(Hagakure);

        // 9. 震天 / 九天：为残心与闪影留足剑气，并防 100 剑气及意气冲天溢出。
        var zanshinReserve = hasZanshinReady ? ZanshinCost : 0;
        var seneiSoon = !frame.BurstDisabled && !packDying && level >= GurenLevel
            && FrameQuery.Action(frame, level >= SeneiLevel ? Senei.Key : Guren.Key) is
                { IsUnlocked: true, CooldownRemainingMs: >= 0 and <= 5_000 };
        var seneiReserve = seneiSoon ? SeneiGurenCost : 0;
        var reserve = zanshinReserve + seneiReserve;

        var mustDumpForCap = kenki >= KenkiOvercapThreshold || (ikishotenSoon && kenki > KenkiCap - IkishotenKenkiGain);
        var spendInBurst = (raid.RemainingMs > ProcMarginMs || dumpBeforeFightEnd || downtimeSoon)
            && kenki >= ShintenCost + reserve;
        var canSpend = mustDumpForCap || spendInBurst;
        if (canSpend && kenki >= ShintenCost)
        {
            if (useAoeKenki && Ready(frame, Kyuten))
                return SelfOgcd(Kyuten);
            if (ReadyOnTarget(frame, Shinten, target, withinMelee))
                return IntentBuild.Ogcd(Shinten.Key, target: hostile);
            if (!melee && !frame.AoeDisabled && circleHits > 0
                && (circleHits >= 2 || mustDumpForCap || dumpBeforeFightEnd)
                && Ready(frame, Kyuten))
            {
                return SelfOgcd(Kyuten);
            }
        }

        // 10. 必杀剑·晓天：移动中按 HoldGyotenWhileMoving 禁突进；
        //     静止时用于团辅终窗/停手/终战前倾泻 10–24 剑气，或单目标离开近战时突进追击（避开读条后摇紧单插窗）。
        var holdGyotenMoving = frame.Player.IsMoving == true
            && SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.HoldGyotenWhileMoving, true);
        var gyotenWeaveSafe = dumpBeforeFightEnd
            || downtimeSoon
            || frame.ExecutionWindow.RemainingWeaveCapacity >= 2
            || frame.ExecutionWindow.GcdRemainingMs is null or 0 or >= 850;
        var gyotenBurstTailDump = (raid.RemainingMs > ProcMarginMs && raid.RemainingMs <= gcdMs)
            || dumpBeforeFightEnd
            || downtimeSoon;
        var gyotenGapClose = !melee && !packDying && hasFugetsu
            && (circleHits <= 1 || distance is > CircleRadius || frame.AoeDisabled);
        if (!holdGyotenMoving
            && !frame.IsProactiveAttack
            && frame.WorldHints.IsDashSafe != false
            && frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement
            && gyotenWeaveSafe
            && kenki >= GyotenCost + reserve
            && (gyotenBurstTailDump || mustDumpForCap || gyotenGapClose)
            && ReadyOnTarget(frame, Gyoten, target, distance is <= GyotenRange))
        {
            return IntentBuild.Ogcd(Gyoten.Key, target: hostile);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult? PersonalDefense(ICombatFrame frame, byte level)
    {
        if (!frame.AutoMitigationEnabled || FrameQuery.HpPercent(frame.Player) is not { } hp)
            return null;

        if (hp <= 55 && level >= BloodbathLevel && !HasStatus(frame, BloodbathStatus) && Ready(frame, Bloodbath))
            return SelfOgcd(Bloodbath);
        if (hp <= 35 && level >= ThirdEyeLevel
            && !HasStatus(frame, ThirdEyeStatus) && !HasStatus(frame, TengentsuStatus)
            && Ready(frame, ThirdEye))
        {
            return SelfOgcd(ThirdEye);
        }

        return null;
    }

    private static bool NeedsHiganbana(
        ICombatFrame frame,
        EntitySnapshot target,
        byte level,
        AcrTimelineView? timeline,
        long timelineNowMs,
        long fightRemainingMs,
        long downtimeInMs,
        long gcdMs,
        long raidRemainingMs,
        bool useAoeIaijutsu)
    {
        if (level < HiganbanaLevel || useAoeIaijutsu)
            return false;
        if (timeline is not null && target.DataId != 0 && timeline.IsDotBlacklisted(target.DataId))
            return false;

        var despawnMs = timeline is not null && target.DataId != 0 ? timeline.TargetDespawnMs(target.DataId) : null;
        var targetRemainingMs = despawnMs is { } despawn ? Math.Max(0, despawn - timelineNowMs) : long.MaxValue;
        var horizonMs = Math.Min(fightRemainingMs, Math.Min(downtimeInMs, targetRemainingMs));
        if (horizonMs < HiganbanaMinHorizonMs)
            return false;

        var dotRemaining = FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, HiganbanaStatus) ?? 0;
        var threshold = raidRemainingMs > 0 && raidRemainingMs <= gcdMs + 500 ? HiganbanaBurstRefreshMs : HiganbanaRefreshMs;
        return dotRemaining <= threshold;
    }

    private static ActionCatalogEntry? PickMeikyoWeaponskill(
        ICombatFrame frame,
        byte level,
        EntitySnapshot? target,
        bool withinMelee,
        SamuraiSen sen,
        bool useAoe,
        int circleHits,
        bool forecast)
    {
        if (useAoe && level >= MangetsuLevel)
            return PickAoeFinisher(frame, level, sen, forecast);

        var fugetsuLeft = Remaining(frame, FugetsuStatus);
        var fukaLeft = Remaining(frame, FukaStatus);

        if (level >= GekkoLevel && (sen & SamuraiSen.Getsu) == 0
            && (!HasStatus(frame, FugetsuStatus) || fugetsuLeft <= fukaLeft || level < KashaLevel)
            && ReadyOnTarget(frame, Gekko, target, withinMelee, forecast))
        {
            return Gekko;
        }

        if (level >= KashaLevel && (sen & SamuraiSen.Ka) == 0
            && ReadyOnTarget(frame, Kasha, target, withinMelee, forecast))
        {
            return Kasha;
        }

        if (level >= GekkoLevel && (sen & SamuraiSen.Getsu) == 0
            && ReadyOnTarget(frame, Gekko, target, withinMelee, forecast))
        {
            return Gekko;
        }

        if (level >= YukikazeLevel && (sen & SamuraiSen.Setsu) == 0
            && ReadyOnTarget(frame, Yukikaze, target, withinMelee, forecast))
        {
            return Yukikaze;
        }

        if (level >= GekkoLevel && ReadyOnTarget(frame, Gekko, target, withinMelee, forecast))
            return Gekko;
        if (level >= KashaLevel && ReadyOnTarget(frame, Kasha, target, withinMelee, forecast))
            return Kasha;
        if (level >= YukikazeLevel && ReadyOnTarget(frame, Yukikaze, target, withinMelee, forecast))
            return Yukikaze;

        if (!frame.AoeDisabled && circleHits >= 2 && level >= MangetsuLevel)
            return PickAoeFinisher(frame, level, sen, forecast);

        return null;
    }

    private static ActionCatalogEntry? PickAoeFinisher(ICombatFrame frame, byte level, SamuraiSen sen, bool forecast)
    {
        if (level < MangetsuLevel)
            return null;

        var fugetsuMs = Remaining(frame, FugetsuStatus);
        var fukaMs = Remaining(frame, FukaStatus);
        if ((!HasStatus(frame, FugetsuStatus)
                || fugetsuMs <= 10_000 && fugetsuMs <= fukaMs
                || (sen & SamuraiSen.Getsu) == 0 && (fugetsuMs <= fukaMs || level < OkaLevel))
            && Ready(frame, Mangetsu, forecast))
        {
            return Mangetsu;
        }

        if (level >= OkaLevel
            && (!HasStatus(frame, FukaStatus) || (sen & SamuraiSen.Ka) == 0 || fukaMs < fugetsuMs)
            && Ready(frame, Oka, forecast))
        {
            return Oka;
        }

        return Ready(frame, Mangetsu, forecast) ? Mangetsu : null;
    }

    private static ActionCatalogEntry? PickNormalCombo(
        ICombatFrame frame,
        EntitySnapshot? target,
        byte level,
        float? distance,
        bool withinMelee,
        SamuraiSen sen,
        int senCount,
        bool needsHiganbana,
        bool useAoe,
        int circleHits,
        bool forecast)
    {
        var lastCombo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;

        // AoE 续段（风雅 / 风光 -> 满月 / 樱花）
        if ((lastCombo == Fuga.CanonicalId || lastCombo == Fuko.CanonicalId)
            && !frame.AoeDisabled
            && circleHits > 0
            && PickAoeFinisher(frame, level, sen, forecast) is { } aoeFinisher)
        {
            return aoeFinisher;
        }

        // 单体 3 段收尾（阵风 -> 月光，士风 -> 花车）
        if (lastCombo == Jinpu.CanonicalId && level >= GekkoLevel && ReadyOnTarget(frame, Gekko, target, withinMelee, forecast))
            return Gekko;
        if (lastCombo == Shifu.CanonicalId && level >= KashaLevel && ReadyOnTarget(frame, Kasha, target, withinMelee, forecast))
            return Kasha;

        // 单体 2 段分歧（刃风/晓风 -> 阵风 / 士风 / 雪风）
        if (lastCombo == Hakaze.CanonicalId || lastCombo == GyofuId)
        {
            var fugetsuMs = Remaining(frame, FugetsuStatus);
            var fukaMs = Remaining(frame, FukaStatus);

            if (level >= JinpuLevel && !HasStatus(frame, FugetsuStatus) && ReadyOnTarget(frame, Jinpu, target, withinMelee, forecast))
                return Jinpu;
            if (level >= ShifuLevel && !HasStatus(frame, FukaStatus) && ReadyOnTarget(frame, Shifu, target, withinMelee, forecast))
                return Shifu;

            // 双 buff 充足且需快速打 1 闪彼岸花时优先雪风（仅需 2 GCD）。
            if (senCount == 0 && needsHiganbana && fugetsuMs > 12_000 && fukaMs > 12_000
                && level >= YukikazeLevel && ReadyOnTarget(frame, Yukikaze, target, withinMelee, forecast))
            {
                return Yukikaze;
            }

            if (level >= JinpuLevel && (sen & SamuraiSen.Getsu) == 0
                && (fugetsuMs <= fukaMs + 4_000 || (sen & SamuraiSen.Ka) != 0 || level < ShifuLevel)
                && ReadyOnTarget(frame, Jinpu, target, withinMelee, forecast))
            {
                return Jinpu;
            }

            if (level >= ShifuLevel && (sen & SamuraiSen.Ka) == 0 && ReadyOnTarget(frame, Shifu, target, withinMelee, forecast))
                return Shifu;

            if (level >= JinpuLevel && (sen & SamuraiSen.Getsu) == 0 && ReadyOnTarget(frame, Jinpu, target, withinMelee, forecast))
                return Jinpu;

            if (level >= YukikazeLevel && (sen & SamuraiSen.Setsu) == 0 && ReadyOnTarget(frame, Yukikaze, target, withinMelee, forecast))
                return Yukikaze;

            if (level >= ShifuLevel && fukaMs < fugetsuMs && ReadyOnTarget(frame, Shifu, target, withinMelee, forecast))
                return Shifu;

            if (level >= JinpuLevel && ReadyOnTarget(frame, Jinpu, target, withinMelee, forecast))
                return Jinpu;
        }

        // 起手（3+ 目标用风光/风雅，否则刃风/晓风）
        if (useAoe && level >= FugaLevel)
        {
            if (level >= FukoLevel && Ready(frame, Fuko, forecast))
                return Fuko;
            if (level < FukoLevel && ReadyOnTarget(frame, Fuga, target, distance is <= ConeRadius, forecast))
                return Fuga;
        }

        if (ReadyOnTarget(frame, Hakaze, target, withinMelee, forecast))
            return Hakaze;

        return !frame.AoeDisabled && circleHits >= 2 && level >= FukoLevel && Ready(frame, Fuko, forecast)
            ? Fuko
            : null;
    }

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2_500;

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    private static ResolverResult SelfGcd(in ActionCatalogEntry action) =>
        IntentBuild.Gcd(action.Key, ActionTarget.Self);

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Samurai, MinLevel, MaxLevel, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var id)
            && Accepts(action, id))
            return true;

        return forecast
            && ActionReadyQuery.TryReadyByResolved(state, action,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future)
            && Accepts(action, future);
    }

    private static bool ReadyOnTarget(ICombatFrame frame, EntitySnapshot target, bool withinRange, in ActionCatalogEntry action, bool forecast = false) =>
        ReadyOnTarget(frame, action, target, withinRange, forecast);

    private static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange, bool forecast = false) =>
        Ready(frame, action, forecast) && CanReach(frame, action, target, withinRange);

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId)?.RemainingMs ?? 0;

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

    // 红莲与五剑的覆盖范围不同，按当前目标方向检查是否能顺劈第二个敌人。
    private static bool GurenHitsAnotherEnemy(ICombatFrame frame, EntitySnapshot target)
    {
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } position)
            return false;

        var direction = position - origin;
        var facing = direction.X != 0 || direction.Z != 0
            ? MathF.Atan2(direction.X, direction.Z)
            : frame.Player.FacingRadians ?? float.NaN;
        var line = new AoeRect(origin, facing, LineLength, LineHalfWidth);
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.ObjectId != target.ObjectId && TargetQuery.CanBeHitByAoe(entity) && line.Contains(entity))
                return true;
        }

        return false;
    }

    private static (int CircleHits, int GokenHits) NearbyTargets(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return default;

        var circle5 = new AoeCircle(position, CircleRadius);
        var circle8 = new AoeCircle(position, GokenRadius);
        var hits5 = 0;
        var hits8 = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (!TargetQuery.CanBeHitByAoe(entity))
                continue;
            if (circle5.Contains(entity))
                hits5++;
            if (circle8.Contains(entity))
                hits8++;
        }

        return (hits5, hits8);
    }
}
