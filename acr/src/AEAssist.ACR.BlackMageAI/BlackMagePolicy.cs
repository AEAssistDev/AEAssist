using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlackMage.BlackMageActions;
using static AEAssist4.Jobs.BlackMage.BlackMageJobFacts;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>国服 7.58 黑魔法师零分配纯优先级策略：星极火/灵极冰循环、星极魂耀星、通晓、云砧、黑魔纹与时间轴对齐。</summary>
internal sealed class BlackMagePolicy(ICombatTimeline? timelineSource = null)
{
    private const long OpeningWindowMs = 12_000;
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 4_500;
    private const long ThunderRefreshMs = 4_500;
    private const long ManafontEffectGraceMs = 1_500;
    private const long IceMpRestorePendingMs = 2_500;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private byte _lastUmbralHearts;
    private uint? _lastCastActionId;
    private long _lastCastRemainingMs = long.MaxValue;
    private long _iceMpRestorePendingUntilMs = long.MinValue;

    public DecisionTraceRing Trace { get; } = new(24);
    public bool TraceCapturePaused { get; set; }
    public byte PolyglotStacks { get; private set; }
    public byte MaxPolyglotStacks { get; private set; }
    public byte UmbralIceStacks { get; private set; }
    public byte AstralFireStacks { get; private set; }
    public byte UmbralHearts { get; private set; }
    public int AstralSoulStacks { get; private set; }
    public long EnochianRemainingMs { get; private set; }
    public bool ParadoxActive { get; private set; }
    public bool ThunderheadActive { get; private set; }
    public bool FirestarterActive { get; private set; }
    public long LeyLinesRemainingMs { get; private set; }
    public long LeyLinesCooldownMs { get; private set; }
    public byte LeyLinesCharges { get; private set; }

    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _lastUmbralHearts = 0;
        _lastCastActionId = null;
        _lastCastRemainingMs = long.MaxValue;
        _iceMpRestorePendingUntilMs = long.MinValue;
        PolyglotStacks = 0;
        MaxPolyglotStacks = 0;
        UmbralIceStacks = 0;
        AstralFireStacks = 0;
        UmbralHearts = 0;
        AstralSoulStacks = 0;
        EnochianRemainingMs = 0;
        ParadoxActive = false;
        ThunderheadActive = false;
        FirestarterActive = false;
        LeyLinesRemainingMs = 0;
        LeyLinesCooldownMs = 0;
        LeyLinesCharges = 0;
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

        var gauge = frame.JobGauge?.BlackMage;
        var level = RoutineGuard.TryActiveLevel(frame, JobId.BlackMage, MinLevel, MaxLevel, out var resolvedLevel)
            ? resolvedLevel : MaxLevel;
        PolyglotStacks = gauge?.PolyglotStacks ?? 0;
        MaxPolyglotStacks = MaxPolyglotForLevel(level);
        UmbralIceStacks = gauge?.UmbralIceStacks ?? 0;
        AstralFireStacks = gauge?.AstralFireStacks ?? 0;
        UmbralHearts = gauge?.UmbralHearts ?? 0;
        AstralSoulStacks = gauge?.AstralSoulStacks ?? 0;
        EnochianRemainingMs = gauge?.EnochianRemainingMs ?? 0;
        ParadoxActive = gauge?.IsParadoxActive == true;
        ThunderheadActive = HasStatus(frame, ThunderheadStatus);
        FirestarterActive = HasStatus(frame, FirestarterStatus);
        LeyLinesRemainingMs = Math.Max(0, Remaining(frame, LeyLinesStatus));
        var ll = FrameQuery.Action(frame, LeyLines.Key);
        LeyLinesCooldownMs = Math.Max(0, ll?.CooldownRemainingMs ?? 0);
        LeyLinesCharges = ll?.CurrentCharges ?? 0;

        var nowMs = frame.Header.SampledAtMs;
        var mp = frame.Player.CurrentMp;
        var ui = gauge?.UmbralIceStacks ?? 0;
        var uh = gauge?.UmbralHearts ?? 0;
        if (gauge is not { InUmbralIce: true } || ui < ElementStackCap || mp >= 9_000)
        {
            _iceMpRestorePendingUntilMs = long.MinValue;
        }
        else if ((uh >= UmbralHeartCap && _lastUmbralHearts < UmbralHeartCap)
            || (_lastCastActionId is { } prevCast
                && (prevCast == BlizzardIV.CanonicalId || prevCast == Freeze.CanonicalId)
                && frame.Player.IsCasting != true
                && _lastCastRemainingMs <= 500)
            || (frame.Player.IsCasting != true && HasIceMpRestoreEvent(frame)))
        {
            _iceMpRestorePendingUntilMs = nowMs + IceMpRestorePendingMs;
        }

        _lastUmbralHearts = uh;
        _lastCastActionId = frame.Player.IsCasting == true ? frame.Player.CastActionId : null;
        _lastCastRemainingMs = frame.Player.IsCasting == true
            ? frame.Player.CastRemainingMs ?? long.MaxValue
            : long.MaxValue;
    }

    public ResolverResult Gcd(ICombatFrame frame)
    {
        var result = TrySuggested(frame, ActionKind.Gcd, out var suggested) ? suggested : PickGcd(frame);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "blm-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame)
    {
        var result = TrySuggested(frame, ActionKind.Ogcd, out var suggested) ? suggested : PickOgcd(frame);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "blm-ogcd", in result);
        return result;
    }

    public ResolverResult IdleOgcd(ICombatFrame frame)
    {
        var result = PickOgcd(frame);
        if (result.Outcome != ResolverOutcome.Execute || !result.Intent.AllowIdleOgcd)
            return ResolverResult.NoDecision;

        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Always, "blm-idle-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !BlackMageTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd ? PickGcd(frame, candidate) : PickOgcd(frame, candidate);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        return true;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, bool forecast = false)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true)
            return PickPrecombatGcd(frame, level, in gauge);

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var mp = frame.Player.CurrentMp;
        var moving = frame.Player.IsMoving == true;
        var thunderhead = HasStatus(frame, ThunderheadStatus);
        var firestarter = HasStatus(frame, FirestarterStatus);
        var instantReady = HasStatus(frame, TriplecastStatus) || HasStatus(frame, SwiftcastStatus);
        var maxPoly = MaxPolyglotForLevel(level);

        bool CanUse(ActionCatalogEntry action, ulong? native = null) => Ready(frame, action, native, forecast);
        bool CanCast(ActionCatalogEntry spell, ulong? native = null) =>
            CanUse(spell, native) && (!moving || instantReady
                || (spell == FireIII && firestarter)
                || FrameQuery.Action(frame, spell.Key)?.CastTimeMs is 0);

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            if (gauge.InUmbralIce && level >= UmbralSoulLevel
                && (gauge.UmbralIceStacks < ElementStackCap
                    || (level >= BlizzardIVLevel && gauge.UmbralHearts < UmbralHeartCap)
                    || mp < MaxMp)
                && CanUse(UmbralSoul))
                return SelfGcd(UmbralSoul);
            return ResolverResult.NoDecision;
        }

        var hits = CircleHits(frame, target, circleHits);
        var aoe = hits >= 3 && level >= BlizzardIILevel;
        var cleave2 = hits >= 2;
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inHighBuff = raidBuffLeft > 0;
        var dotBlacklisted = _timeline.IsDotBlacklisted(target.DataId);
        var targetDespawnMs = _timeline.TargetDespawnMs(target.DataId);
        var targetAliveMs = Math.Min(fightRemainingMs,
            targetDespawnMs is { } despawn ? Math.Max(0, despawn - nowMs) : long.MaxValue);
        var dotRemainingMs = ThunderDotRemainingMs(frame, target.ObjectId);

        var thunder = ThunderFor(level, hits);
        var polySpell = PolyglotFor(level, cleave2);
        var iceMpPending = gauge.UmbralIceStacks >= ElementStackCap
            && frame.Header.SampledAtMs <= _iceMpRestorePendingUntilMs;

        // 1. 通晓防溢出、爆发倾泻与移动释放（Lv80+ 异言与秽浊均为瞬发）。
        if (gauge.PolyglotStacks > 0 && polySpell is { } spendPoly)
        {
            var polyOvercapping = maxPoly > 0 && gauge.PolyglotStacks >= maxPoly;
            var ampSoon = level >= AmplifierLevel && (FrameQuery.Action(frame, Amplifier.Key)?.CooldownRemainingMs ?? long.MaxValue) <= 5_000;
            var ampOvercap = maxPoly > 0 && gauge.PolyglotStacks >= maxPoly && ampSoon;
            var dumpForBuff = inHighBuff && !(level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && fightRemainingMs <= 4_500);
            var dumpForEnd = fightRemainingMs <= 6_000 || (fightEnding && gauge.PolyglotStacks > 0 && (!gauge.InAstralFire || mp < FireIVMpCost));
            var dumpForDowntime = downtimeImminent && maxPoly > 0 && gauge.PolyglotStacks >= maxPoly;
            if ((polyOvercapping || ampOvercap || dumpForBuff || dumpForEnd || dumpForDowntime)
                && CanCast(spendPoly, native))
                return Hit(spendPoly);
        }

        // 2. 云砧雷系 DoT 维护：遵守时间轴 DoT 黑名单与最短存活窗口。
        if (thunderhead && !dotBlacklisted && thunder is { } thunderAction && CanUse(thunderAction, native))
        {
            var minSurviveMs = hits >= 2 && level >= ThunderIVLevel ? 11_000L : 9_000L;
            if (dotRemainingMs <= ThunderRefreshMs && targetAliveMs >= minSurviveMs)
                return Hit(thunderAction);
        }

        // 3. 3+ 目标群体循环（高冰冻 -> 玄冰 -> 高烈炎 -> 双核爆 -> 耀星）。
        if (aoe)
        {
            if (gauge.InAstralFire)
            {
                if (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && CanCast(FlareStar, native))
                    return Hit(FlareStar);
                if (level >= FlareLevel && mp >= FlareMinMp && CanCast(Flare, native))
                    return Hit(Flare);
                if (level < FlareLevel && mp >= FireIIMpCost * 2 && CanCast(FireII, native))
                    return Hit(FireII);
                if (level >= HighBlizzardIILevel && CanCast(HighBlizzardII, native))
                {
                    if (ShouldWaitForManafont(frame, level, gauge, mp, downtimeImminent, fightRemainingMs))
                        return ResolverResult.NoDecision;
                    return Hit(HighBlizzardII);
                }
                if (CanCast(BlizzardII, native))
                {
                    if (ShouldWaitForManafont(frame, level, gauge, mp, downtimeImminent, fightRemainingMs))
                        return ResolverResult.NoDecision;
                    return Hit(BlizzardII);
                }
            }
            else if (gauge.InUmbralIce)
            {
                if (level >= FreezeLevel && ((level >= BlizzardIVLevel && gauge.UmbralHearts < UmbralHeartCap) || (!iceMpPending && mp < 9_000))
                    && CanCast(Freeze, native))
                    return Hit(Freeze);
                if (mp < 9_000 && level < FreezeLevel && CanCast(BlizzardII, native))
                    return Hit(BlizzardII);
                if (level >= ParadoxLevel && gauge.IsParadoxActive && hits <= 5 && CanUse(Paradox, native))
                    return Hit(Paradox);
                if (level >= HighFireIILevel && CanCast(HighFireII, native))
                    return Hit(HighFireII);
                if (level >= FireIILevel && CanCast(FireII, native))
                    return Hit(FireII);
                if (CanCast(BlizzardII, native))
                    return Hit(BlizzardII);
            }
            else
            {
                if (level >= HighFireIILevel && mp >= FireIIMpCost && CanCast(HighFireII, native))
                    return Hit(HighFireII);
                if (level >= HighBlizzardIILevel && CanCast(HighBlizzardII, native))
                    return Hit(HighBlizzardII);
                if (level >= FireIILevel && mp >= FireIIMpCost && CanCast(FireII, native))
                    return Hit(FireII);
                if (CanCast(BlizzardII, native))
                    return Hit(BlizzardII);
            }
        }

        // 4. 2 目标顺劈在星极火优先双核爆 + 耀星（高于单目标炽炎）。
        if (cleave2 && !aoe && gauge.InAstralFire && level >= FlareStarLevel)
        {
            if (gauge.AstralSoulStacks >= AstralSoulCap && CanCast(FlareStar, native))
                return Hit(FlareStar);
            if (gauge.IsParadoxActive && mp >= 4_000 && CanUse(Paradox, native))
                return Hit(Paradox);
            if (mp >= FlareMinMp && gauge.AstralSoulStacks < AstralSoulCap && CanCast(Flare, native))
                return Hit(Flare);
        }

        // 5. 单体星极火阶段。
        var nextF4Cost = gauge.UmbralHearts > 0 ? FireIVMpCost : FireIVMpCost * 2;
        // 短途移动时保留炽炎所需的 MP，改用下方的瞬发兜底。终战与停机前仍可抢绝望。
        var preserveFireMp = moving && !instantReady && gauge.InAstralFire && level >= FlareStarLevel
            && mp >= nextF4Cost && !downtimeImminent && fightRemainingMs > 2_600;
        if (gauge.InAstralFire)
        {
            if (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && CanCast(FlareStar, native))
                return Hit(FlareStar);

            if (firestarter && gauge.AstralFireStacks < ElementStackCap && level >= FireIIILevel && CanUse(FireIII, native))
                return Hit(FireIII);

            if (level >= FireIVLevel)
            {
                // 终战临近且瞬发绝望收尾更稳时直接打绝望，避免读条绝杀前死亡空转。
                if (fightRemainingMs <= 2_600 && level >= DespairLevel && level >= FlareStarLevel && mp >= DespairMinMp
                    && CanCast(Despair, native))
                    return Hit(Despair);

                if (level >= ParadoxLevel && gauge.IsParadoxActive && mp >= ParadoxAfMpCost
                    && (level < FlareStarLevel
                        || (gauge.AstralSoulStacks == 0 && gauge.UmbralHearts == 0 && mp <= 3_200)
                        || mp < nextF4Cost)
                    && CanUse(Paradox, native))
                    return Hit(Paradox);

                if (mp >= nextF4Cost && (level < FlareStarLevel || gauge.AstralSoulStacks < AstralSoulCap)
                    && CanCast(FireIV, native))
                    return Hit(FireIV);

                if (level >= ParadoxLevel && gauge.IsParadoxActive && mp >= ParadoxAfMpCost && CanUse(Paradox, native))
                    return Hit(Paradox);

                if (!preserveFireMp && level >= DespairLevel && mp >= DespairMinMp && CanCast(Despair, native))
                    return Hit(Despair);

                if (level < DespairLevel && mp >= FireMpCost * 2 && CanCast(Fire, native))
                    return Hit(Fire);
            }
            else
            {
                if (firestarter && level >= FireIIILevel && CanUse(FireIII, native))
                    return Hit(FireIII);
                if (mp >= FireMpCost * 2 && CanCast(Fire, native))
                    return Hit(Fire);
            }

            if (level >= BlizzardIIILevel && CanCast(BlizzardIII, native))
            {
                if (ShouldWaitForManafont(frame, level, gauge, mp, downtimeImminent, fightRemainingMs))
                    return ResolverResult.NoDecision;
                return Hit(BlizzardIII);
            }
            if (CanCast(Blizzard, native))
            {
                if (ShouldWaitForManafont(frame, level, gauge, mp, downtimeImminent, fightRemainingMs))
                    return ResolverResult.NoDecision;
                return Hit(Blizzard);
            }
        }
        // 6. 单体灵极冰阶段。
        else if (gauge.InUmbralIce)
        {
            if (level >= BlizzardIVLevel)
            {
                if ((gauge.UmbralHearts < UmbralHeartCap || (!iceMpPending && mp < 9_000)) && CanCast(BlizzardIV, native))
                    return Hit(BlizzardIV);
            }
            else if (mp < 9_000)
            {
                if (gauge.UmbralIceStacks < ElementStackCap && level >= BlizzardIIILevel && CanCast(BlizzardIII, native))
                    return Hit(BlizzardIII);
                if (CanCast(Blizzard, native))
                    return Hit(Blizzard);
            }

            if (level >= ParadoxLevel && gauge.IsParadoxActive && CanUse(Paradox, native))
                return Hit(Paradox);

            if (level >= FireIIILevel && (firestarter || !moving || instantReady) && CanCast(FireIII, native))
                return Hit(FireIII);
            if (level >= FireLevel && CanCast(Fire, native))
                return Hit(Fire);
            if (CanCast(Blizzard, native))
                return Hit(Blizzard);
        }
        // 7. 无属性起手回补。
        else
        {
            if (level >= FireIIILevel && CanCast(FireIII, native))
                return Hit(FireIII);
            if (level >= BlizzardIIILevel && CanCast(BlizzardIII, native))
                return Hit(BlizzardIII);
            if (level >= FireLevel && mp >= FireMpCost && CanCast(Fire, native))
                return Hit(Fire);
            if (CanCast(Blizzard, native))
                return Hit(Blizzard);
        }

        // 8. 移动兜底：顺延未触发瞬发时依次消耗通晓、悖论、火苗、云砧与崩溃。
        if (moving)
        {
            if (gauge.PolyglotStacks > 0 && polySpell is { } movePoly && CanCast(movePoly, native))
                return Hit(movePoly);
            if (level >= ParadoxLevel && gauge.IsParadoxActive && (!gauge.InAstralFire || mp >= ParadoxAfMpCost)
                && CanUse(Paradox, native))
                return Hit(Paradox);
            if (firestarter && level >= FireIIILevel && CanUse(FireIII, native))
                return Hit(FireIII);
            if (thunderhead && !dotBlacklisted && thunder is { } moveThunder && CanUse(moveThunder, native))
                return Hit(moveThunder);
            if (!preserveFireMp && level >= ScatheLevel && mp >= ScatheMpCost && CanUse(Scathe, native))
                return Hit(Scathe);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult PickPrecombatGcd(ICombatFrame frame, byte level, in BlackMageGauge gauge)
    {
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
            return ResolverResult.NoDecision;

        if (!TryAttackTarget(frame, null, out var target, out var native) || target.InCombat != true)
            return ResolverResult.NoDecision;

        if (gauge.InAstralFire || gauge.InUmbralIce)
        {
            if (HasStatus(frame, ThunderheadStatus)
                && ThunderFor(level, 1) is { } thunderAction
                && Ready(frame, thunderAction, native))
                return Hit(thunderAction);
            return ResolverResult.NoDecision;
        }

        var moving = frame.Player.IsMoving == true;
        var instantReady = HasStatus(frame, TriplecastStatus) || HasStatus(frame, SwiftcastStatus);
        if (!moving || instantReady || HasStatus(frame, FirestarterStatus))
        {
            if (level >= FireIIILevel && Ready(frame, FireIII, native))
                return Hit(FireIII);
            if (level >= FireLevel && Ready(frame, Fire, native))
                return Hit(Fire);
            if (Ready(frame, Blizzard, native))
                return Hit(Blizzard);
        }

        if (level >= ScatheLevel && frame.Player.CurrentMp >= ScatheMpCost && Ready(frame, Scathe, native))
            return Hit(Scathe);
        return ResolverResult.NoDecision;
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null, int? circleHits = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var downtimeImminent = nextDowntimeInMs is > 0 and <= 5_000;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);

        if (!TryAttackTarget(frame, aimedAt, out var target, out _))
        {
            if (gauge.InAstralFire && level >= UmbralSoulLevel && gauge.AstralSoulStacks < AstralSoulCap
                && Ready(frame, Transpose))
                return SelfOgcd(Transpose, allowIdle: true);
            return ResolverResult.NoDecision;
        }

        var mp = frame.Player.CurrentMp;
        var moving = frame.Player.IsMoving == true;
        var swift = HasStatus(frame, SwiftcastStatus);
        var triple = HasStatus(frame, TriplecastStatus);
        var leyLinesActive = HasStatus(frame, LeyLinesStatus);
        var maxPoly = MaxPolyglotForLevel(level);
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inHighBuff = raidBuffLeft > 0;
        var hits = CircleHits(frame, target, circleHits);
        var aoe = hits >= 3 && level >= BlizzardIILevel;
        var aoeOrCleave = aoe || (hits >= 2 && level >= FlareStarLevel);
        var nextF4Cost = gauge.UmbralHearts > 0 ? FireIVMpCost : FireIVMpCost * 2;
        var inEndOfFireTail = level >= ParadoxLevel && gauge.IsParadoxActive
            && gauge.AstralSoulStacks == 0 && gauge.UmbralHearts == 0 && mp <= 3_200;
        var hasFireCastAhead = gauge.InAstralFire && (
            (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap)
            || (aoeOrCleave && (mp >= FlareMinMp || (level < FlareLevel && mp >= FireIIMpCost * 2)))
            || (!aoeOrCleave && !inEndOfFireTail && (
                (level >= FireIVLevel && mp >= nextF4Cost)
                || (level < FireIVLevel && mp >= FireMpCost * 2))));

        // 1. 魔泉：星极火耗尽魔力且不覆盖 6 层星极魂时立即补满 10000 MP + 3 灵极心 + 悖论 + 云砧。
        if (level >= ManafontLevel && gauge.InAstralFire && mp < DespairMinMp
            && (level < FlareStarLevel || gauge.AstralSoulStacks < AstralSoulCap)
            && !downtimeImminent && fightRemainingMs > 4_000
            && Ready(frame, Manafont))
            return SelfOgcd(Manafont, allowIdle: true);

        // 2. 黑魔纹：开场或团辅窗口/不溢出 2 层充能时释放，停手/终战前保留。
        if (!frame.BurstDisabled && level >= LeyLinesLevel && !leyLinesActive && !moving
            && !timelineBurstHold && nextDowntimeInMs > 10_000 && fightRemainingMs > 10_000
            && gauge.InAstralFire && Ready(frame, LeyLines))
        {
            var llOpen = IsOpening(frame) || inHighBuff || !RaidBuffQuery.HasPartyBuffer(frame)
                || WillCap(frame, LeyLines, 10_000) || fightRemainingMs <= 25_000;
            if (llOpen)
                return SelfOgcd(LeyLines);
        }

        // 3. 详述：非满层通晓且处于星极火/灵极冰时卡 CD 释放。
        if (level >= AmplifierLevel && (gauge.InAstralFire || gauge.InUmbralIce)
            && gauge.PolyglotStacks < maxPoly && fightRemainingMs > 6_000
            && Ready(frame, Amplifier))
            return SelfOgcd(Amplifier);

        // 4. 三连咏唱：移动急需瞬发，或在星极火爆发/黑魔纹/充能防溢出时提供零滑步与双插窗口。
        if (level >= TriplecastLevel && !swift && !triple && Ready(frame, Triplecast))
        {
            if (moving)
                return SelfOgcd(Triplecast, allowIdle: true);

            var shouldBurstTriple = hasFireCastAhead
                && !downtimeImminent && fightRemainingMs > 6_000
                && (inHighBuff || leyLinesActive || IsOpening(frame) || WillCap(frame, Triplecast, 8_000));
            if (shouldBurstTriple)
                return SelfOgcd(Triplecast);
        }

        // 5. 即刻咏唱：移动兜底或星极火中卡 CD 加速火四/耀星。
        if (level >= SwiftcastLevel && !swift && !triple && Ready(frame, Swiftcast))
        {
            if (moving)
                return SelfOgcd(Swiftcast, allowIdle: true);

            if (hasFireCastAhead && !downtimeImminent && fightRemainingMs > 4_000)
                return SelfOgcd(Swiftcast);
        }

        // 5.5. 灵极冰 III 补齐灵极心、魔力并打完冰悖论后，持有火苗时用星灵移位切入星极火 I 打火苗爆炎（1.4x 增伤）。
        if (!aoe && level >= FireIIILevel && level >= TransposeLevel
            && gauge.InUmbralIce && gauge.UmbralIceStacks >= ElementStackCap
            && mp >= 9_000 && HasStatus(frame, FirestarterStatus)
            && (level < BlizzardIVLevel || gauge.UmbralHearts >= UmbralHeartCap)
            && (level < ParadoxLevel || !gauge.IsParadoxActive)
            && Ready(frame, Transpose))
            return SelfOgcd(Transpose);

        // 6. 低等级（Lv4–34 习得冰封/爆炎前）使用星灵移位切换火/冰并触发云砧。
        if (level < BlizzardIIILevel && level >= TransposeLevel && Ready(frame, Transpose))
        {
            if (gauge.InAstralFire && mp < FireMpCost * 2)
                return SelfOgcd(Transpose);
            if (gauge.InUmbralIce && mp >= 9_000)
                return SelfOgcd(Transpose);
        }

        // 7. 低等级醒梦回蓝兜底。
        if (level < BlizzardIIILevel && level >= LucidDreamingLevel && !gauge.InAstralFire
            && mp < 7_000 && Remaining(frame, LucidDreamingStatus) == 0 && Ready(frame, LucidDreaming))
            return SelfOgcd(LucidDreaming);

        return ResolverResult.NoDecision;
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

    internal static bool TryState(ICombatFrame frame, out byte level, out BlackMageGauge gauge)
    {
        gauge = frame.JobGauge?.BlackMage ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.BlackMage, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.BlackMage is not null;
    }

    internal static bool Ready(ICombatFrame frame, ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && current == action.CanonicalId && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;
        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && future == action.CanonicalId;
    }

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
            return TargetQuery.TryAttackTarget(frame, out target, out native, AttackRange);

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return true;
    }

    private static int CircleHits(ICombatFrame frame, in EntitySnapshot target, int? circleHits) =>
        frame.AoeDisabled ? 1 : circleHits ?? TargetQuery.CountHostileInCircle(frame.Entities.Span, target.PositionYalms, SplashRadius);

    private static ActionCatalogEntry? ThunderFor(byte level, int hits)
    {
        if (hits >= 3 && level >= ThunderIILevel)
            return level >= HighThunderIILevel ? HighThunderII : level >= ThunderIVLevel ? ThunderIV : ThunderII;
        if (hits >= 2 && level >= ThunderIVLevel)
            return level >= HighThunderIILevel ? HighThunderII : ThunderIV;
        if (level >= HighThunderLevel)
            return HighThunder;
        if (level >= ThunderIIILevel)
            return ThunderIII;
        return level >= ThunderLevel ? Thunder : null;
    }

    private static ActionCatalogEntry? PolyglotFor(byte level, bool cleave2)
    {
        if (cleave2 && level >= FoulLevel)
            return Foul;
        if (level >= XenoglossyLevel)
            return Xenoglossy;
        return level >= FoulLevel ? Foul : null;
    }

    private static long ThunderDotRemainingMs(ICombatFrame frame, ulong targetId)
    {
        long best = 0;
        Check(frame, targetId, HighThunderStatus, ref best);
        Check(frame, targetId, ThunderIIIStatus, ref best);
        Check(frame, targetId, ThunderStatus, ref best);
        Check(frame, targetId, HighThunderIIStatus, ref best);
        Check(frame, targetId, ThunderIVStatus, ref best);
        Check(frame, targetId, ThunderIIStatus, ref best);
        return best;

        static void Check(ICombatFrame f, ulong tid, uint statusId, ref long currentMax)
        {
            if (FrameQuery.OwnedStatusRemaining(f, tid, statusId) is { } left && left > currentMax)
                currentMax = left;
        }
    }

    private static bool IsManafontEffectPending(ICombatFrame frame) =>
        FrameQuery.Action(frame, Manafont.Key) is { CooldownDurationMs: > 0, CooldownRemainingMs: > 0 } mf
        && mf.CooldownDurationMs - mf.CooldownRemainingMs <= ManafontEffectGraceMs;

    private static bool ShouldWaitForManafont(ICombatFrame frame, byte level, in BlackMageGauge gauge,
        uint? mp, bool downtimeImminent, long fightRemainingMs)
    {
        if (level < ManafontLevel || mp >= DespairMinMp)
            return false;
        if (IsManafontEffectPending(frame))
            return true;
        return (level < FlareStarLevel || gauge.AstralSoulStacks < AstralSoulCap)
            && !downtimeImminent && fightRemainingMs > 4_000 && Ready(frame, Manafont);
    }

    private static bool HasIceMpRestoreEvent(ICombatFrame frame)
    {
        var events = frame.Events.Events.Span;
        var playerId = frame.Player.ObjectId;
        for (var i = 0; i < events.Length; i++)
        {
            ref readonly var e = ref events[i];
            if (e.Kind == CombatEventKind.ActionEffect
                && e.ErrorCode == ErrorCode.None
                && e.ActorObjectId == playerId
                && (e.ActionId == BlizzardIV.CanonicalId || e.ActionId == Freeze.CanonicalId))
                return true;
        }
        return false;
    }

    private static bool WillCap(ICombatFrame frame, ActionCatalogEntry action, long withinMs) =>
        FrameQuery.Action(frame, action.Key) is { CurrentCharges: { } current, MaximumCharges: { } maximum, NextChargeRemainingMs: var nextMs }
        && (current >= maximum || current == maximum - 1 && nextMs <= withinMs);

    private static bool IsOpening(ICombatFrame frame) => frame.Encounter.CombatElapsedMs is >= 0 and < OpeningWindowMs;

    private static long Remaining(ICombatFrame frame, uint status) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, status) ?? 0;

    private static bool HasStatus(ICombatFrame frame, uint status) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, status) is { SourceObjectId: var source }
        && source == frame.Player.ObjectId;

    private static ResolverResult SelfGcd(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key, ActionTarget.Self);
    private static ResolverResult Hit(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
    private static ResolverResult SelfOgcd(ActionCatalogEntry action, bool allowIdle = false) =>
        ResolverResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = allowIdle });
}
