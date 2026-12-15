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
    private const long PolyglotOvercapWindowMs = 6_000;
    private const long ManafontEffectGraceMs = 1_500;
    private const long TransposeEffectGraceMs = 800;
    private const long IceMpRestorePendingMs = 2_500;
    private const long TargetLostTransposeDebounceMs = 1_500;
    private const long MoveThunderMaxRemainingMs = 12_000;
    private const uint UnattributedFireIIISafeMp = 4_000;
    private const int DungeonBossFinishHpPercent = 5;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private long _stationarySinceMs = long.MaxValue;
    private long _targetLostSinceMs = long.MaxValue;
    private byte _lastUmbralHearts;
    private uint? _lastCastActionId;
    private long _lastCastRemainingMs = long.MaxValue;
    private long _iceMpRestorePendingUntilMs = long.MinValue;
    private long _transposePendingUntilMs = long.MinValue;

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
        _stationarySinceMs = long.MaxValue;
        _targetLostSinceMs = long.MaxValue;
        _lastUmbralHearts = 0;
        _lastCastActionId = null;
        _lastCastRemainingMs = long.MaxValue;
        _iceMpRestorePendingUntilMs = long.MinValue;
        _transposePendingUntilMs = long.MinValue;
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
        if (gauge is not { InUmbralIce: true })
            _transposePendingUntilMs = long.MinValue;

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

        if (frame.Player.IsMoving == true)
            _stationarySinceMs = long.MaxValue;
        else if (frame.Player.IsMoving == false && _stationarySinceMs == long.MaxValue)
            _stationarySinceMs = nowMs;

        if (inCombat && !TryAttackTarget(frame, null, out _, out _))
        {
            if (_targetLostSinceMs == long.MaxValue)
                _targetLostSinceMs = nowMs;
        }
        else
        {
            _targetLostSinceMs = long.MaxValue;
        }
    }

    public ResolverResult Pull(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = PickPull(frame, context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Pull, "blm-pull", in result);
        return result;
    }

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Gcd, context, out var suggested)
            ? suggested
            : PickGcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Gcd, "blm-gcd", in result);
        return result;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = TrySuggested(frame, ActionKind.Ogcd, context, out var suggested)
            ? suggested
            : PickOgcd(frame, context: context);
        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Ogcd, "blm-ogcd", in result);
        return result;
    }

    public ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext? context = null)
    {
        var result = PickOgcd(frame, context: context);
        if (result.Outcome != ResolverOutcome.Execute || !result.Intent.AllowIdleOgcd)
            return ResolverResult.NoDecision;

        RecordDecision(frame.Header.SampledAtMs, ResolverLane.Always, "blm-idle-ogcd", in result);
        return result;
    }

    internal void RecordDecision(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (result.Outcome != ResolverOutcome.Execute)
            return;

        if (result.Intent.ActionKey == Transpose.Key && UmbralIceStacks > 0)
            _transposePendingUntilMs = sampledAtMs + TransposeEffectGraceMs;

        if (!TraceCapturePaused)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }

    private bool TrySuggested(ICombatFrame frame, ActionKind kind, IResolverContext? context, out ResolverResult result)
    {
        result = ResolverResult.NoDecision;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate)
            || !BlackMageTargeting.CanAim(frame, candidate, advice.ActionKey))
            return false;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, candidate, context: context)
            : PickOgcd(frame, candidate, context: context);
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
            || frame.Encounter.DutyState == DutyState.Complete
            || !ReadBoolSetting(context, BlackMageSettings.AutoUmbralSoul))
            return ResolverResult.NoDecision;

        if (gauge.InAstralFire)
        {
            if ((level >= UmbralSoulLevel
                    || (level >= TransposeLevel && level < UmbralSoulLevel && frame.Player.CurrentMp < 9_000))
                && (frame.ExecutionWindow.CanSubmitOgcd || frame.ExecutionWindow.CanSubmitIdleOgcd)
                && Ready(frame, Transpose))
                return SelfOgcd(Transpose, allowIdle: true);
        }

        if (gauge.InUmbralIce && level >= UmbralSoulLevel)
        {
            if ((gauge.UmbralIceStacks < ElementStackCap
                    || (level >= BlizzardIVLevel && gauge.UmbralHearts < UmbralHeartCap)
                    || frame.Player.CurrentMp < MaxMp)
                && frame.ExecutionWindow.CanSubmitGcd
                && Ready(frame, UmbralSoul))
                return SelfGcd(UmbralSoul);
        }

        return ResolverResult.NoDecision;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, bool forecast = false, IResolverContext? context = null,
        bool ignoreWorldMaxCastTime = false)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack)
        {
            _timeline.Refresh(timelineSource);
            return PickPrecombatGcd(frame, level, in gauge, forecast, ignoreWorldMaxCastTime);
        }

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var worldDowntimeMs = ReadWorldDowntimeMs(frame, nextDowntimeInMs, fightRemainingMs);
        var usingWorldDowntime = worldDowntimeMs is not null;
        if (worldDowntimeMs is { } activeWorldDowntimeMs)
            nextDowntimeInMs = activeWorldDowntimeMs;
        var worldMaxCastTimeMs = ignoreWorldMaxCastTime ? null : ReadWorldMaxCastTimeMs(frame);
        long? castLimitMs = worldMaxCastTimeMs;
        if (worldDowntimeMs is { } downtimeLimitMs)
            castLimitMs = castLimitMs is { } limit ? Math.Min(limit, downtimeLimitMs) : downtimeLimitMs;
        var mp = frame.Player.CurrentMp;
        var moving = frame.Player.IsMoving == true;
        var thunderhead = HasStatus(frame, ThunderheadStatus);
        var firestarter = HasStatus(frame, FirestarterStatus);
        var instantReady = HasStatus(frame, TriplecastStatus) || HasStatus(frame, SwiftcastStatus);
        var maxPoly = MaxPolyglotForLevel(level);

        bool CanUse(ActionCatalogEntry action, ulong? native = null) => Ready(frame, action, native, forecast);
        bool CanCast(ActionCatalogEntry spell, ulong? native = null) =>
            CanUse(spell, native) && IsCastAllowed(frame, spell, moving, instantReady, firestarter, castLimitMs);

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
        var downtimeImminent = usingWorldDowntime
            ? nextDowntimeInMs is >= 0 and <= DowntimeDumpMs
            : nextDowntimeInMs is > 0 and <= DowntimeDumpMs;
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
        var transposePending = IsTransposeEffectPending(frame, level, in gauge, iceMpPending);
        var saveBurst = ReadBoolSetting(context, BlackMageSettings.DungeonSaveBurst);
        var isDungeonTrash = IsDungeonTrash(frame, target);
        ComputeDungeonPackMetrics(frame, target, isDungeonTrash, saveBurst,
            out var aliveCombatEnemies, out var packAvgHpPercent, out var targetHpPercent,
            out var hasHealthyPack, out var packDying);
        var canUseManafontNow = CanUseManafont(frame, level, gauge, mp, nextDowntimeInMs, fightRemainingMs,
            isDungeonTrash, saveBurst, hits, aliveCombatEnemies, packAvgHpPercent);
        var iceReadyToLeave = gauge.UmbralIceStacks >= ElementStackCap
            && (level < BlizzardIVLevel || gauge.UmbralHearts >= UmbralHeartCap)
            && (mp >= 9_000 || iceMpPending);
        var shouldAoETranspose = gauge.InUmbralIce && iceReadyToLeave
            && ((aoe && level >= FlareLevel) || (cleave2 && !aoe && level >= FlareStarLevel))
            && level >= TransposeLevel && Ready(frame, Transpose);
        var skipDotForDyingTrash = isDungeonTrash && saveBurst
            && (hits >= 2 ? packAvgHpPercent <= 30 : targetHpPercent <= 25);

        // 1. 通晓防溢出、爆发倾泻与移动释放（Lv80+ 异言与秽浊均为瞬发）。
        if (gauge.PolyglotStacks > 0 && polySpell is { } spendPoly)
        {
            var polyOvercapping = maxPoly > 0 && gauge.PolyglotStacks >= maxPoly
                && gauge.EnochianRemainingMs is > 0 and <= PolyglotOvercapWindowMs;
            var ampSoon = level >= AmplifierLevel && (FrameQuery.Action(frame, Amplifier.Key)?.CooldownRemainingMs ?? long.MaxValue) <= 5_000;
            var ampOvercap = maxPoly > 0 && ampSoon
                && (gauge.PolyglotStacks >= maxPoly
                    || (gauge.PolyglotStacks >= maxPoly - 1 && gauge.EnochianRemainingMs is > 0 and <= PolyglotOvercapWindowMs))
                && !(isDungeonTrash && saveBurst && packDying);
            var dumpForBuff = inHighBuff
                && !(level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && fightRemainingMs <= 4_500)
                && !(isDungeonTrash && saveBurst && packDying);
            var dumpForEnd = fightRemainingMs <= 6_000 || (fightEnding && gauge.PolyglotStacks > 0 && (!gauge.InAstralFire || mp < FireIVMpCost));
            var holdPolyForImminentFlareStar = level >= FlareStarLevel
                && gauge.AstralSoulStacks >= AstralSoulCap
                && gauge.InAstralFire
                && CanCast(FlareStar, native);
            var dumpForDowntime = downtimeImminent
                && ((maxPoly > 0 && gauge.PolyglotStacks >= maxPoly)
                    || (usingWorldDowntime && gauge.PolyglotStacks > 0 && !holdPolyForImminentFlareStar));
            var dumpForAoeTrash = isDungeonTrash && aoe && hasHealthyPack && gauge.PolyglotStacks >= 2;
            if ((polyOvercapping || ampOvercap || dumpForBuff || dumpForEnd || dumpForDowntime || dumpForAoeTrash)
                && CanCast(spendPoly, native))
                return Hit(spendPoly);
        }

        // 2. 云砧雷系 DoT 维护：遵守时间轴 DoT 黑名单、最短存活窗口与副本残血小怪跳过。
        if (thunderhead && !dotBlacklisted && !skipDotForDyingTrash && thunder is { } thunderAction && CanUse(thunderAction, native))
        {
            var minSurviveMs = hits >= 2 && level >= ThunderIVLevel ? 11_000L : 9_000L;
            if (dotRemainingMs <= ThunderRefreshMs && targetAliveMs >= minSurviveMs)
                return Hit(thunderAction);
        }

        // 3. 3+ 目标群体循环（高冰冻 -> 星灵移位 -> 核爆 -> 核爆 -> 耀星）。
        if (aoe)
        {
            if (gauge.InAstralFire)
            {
                if (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && CanCast(FlareStar, native))
                    return Hit(FlareStar);
                if (level >= FlareLevel && mp >= FlareMinMp && CanCast(Flare, native))
                    return Hit(Flare);
                if (level < FlareLevel && level >= FireIILevel && mp >= FireIIMpCost * 2 && CanCast(FireII, native))
                    return Hit(FireII);
                if (level >= HighBlizzardIILevel && CanCast(HighBlizzardII, native))
                {
                    if (ShouldWaitForManafont(frame, level, mp, canUseManafontNow))
                        return ResolverResult.NoDecision;
                    return Hit(HighBlizzardII);
                }
                if (level < HighBlizzardIILevel && CanCast(BlizzardII, native))
                {
                    if (ShouldWaitForManafont(frame, level, mp, canUseManafontNow))
                        return ResolverResult.NoDecision;
                    return Hit(BlizzardII);
                }
            }
            else if (gauge.InUmbralIce)
            {
                if (!iceReadyToLeave)
                {
                    if (gauge.UmbralIceStacks < ElementStackCap && gauge.UmbralHearts >= UmbralHeartCap && mp >= 9_000)
                    {
                        if (level >= HighBlizzardIILevel && CanCast(HighBlizzardII, native))
                            return Hit(HighBlizzardII);
                        if (level < HighBlizzardIILevel && CanCast(BlizzardII, native))
                            return Hit(BlizzardII);
                    }
                    if (level >= FreezeLevel && CanCast(Freeze, native))
                        return Hit(Freeze);
                    if (level < FreezeLevel && mp < 9_000 && CanCast(BlizzardII, native))
                        return Hit(BlizzardII);
                }
                if (iceReadyToLeave || fightEnding || downtimeImminent || transposePending)
                {
                    if (shouldAoETranspose || transposePending)
                    {
                        if (forecast)
                        {
                            return CanUse(Flare, native)
                                ? Hit(Flare)
                                : (level >= HighFireIILevel && CanCast(HighFireII, native)
                                    ? Hit(HighFireII)
                                    : ResolverResult.NoDecision);
                        }
                        return ResolverResult.NoDecision;
                    }
                    if (level >= HighFireIILevel && CanCast(HighFireII, native))
                        return Hit(HighFireII);
                    if (level < HighFireIILevel && level >= FireIILevel && CanCast(FireII, native))
                        return Hit(FireII);
                }
            }
            else
            {
                if (level >= HighFireIILevel && mp >= FireIIMpCost * 2 && CanCast(HighFireII, native))
                    return Hit(HighFireII);
                if (level >= HighBlizzardIILevel && CanCast(HighBlizzardII, native))
                    return Hit(HighBlizzardII);
                if (level < HighFireIILevel && level >= FireIILevel && mp >= FireIIMpCost * 2 && CanCast(FireII, native))
                    return Hit(FireII);
                if (level < HighBlizzardIILevel && CanCast(BlizzardII, native))
                    return Hit(BlizzardII);
            }
        }

        // 4. 2 目标顺劈在星极火优先双核爆 + 耀星（高于单目标炽炎）。
        if (cleave2 && !aoe && gauge.InAstralFire && level >= FlareStarLevel)
        {
            if (gauge.AstralSoulStacks >= AstralSoulCap && CanCast(FlareStar, native))
                return Hit(FlareStar);
            if (mp >= FlareMinMp && gauge.AstralSoulStacks < AstralSoulCap && CanCast(Flare, native))
                return Hit(Flare);
        }

        // 5. 单体星极火阶段。
        var nextF4Cost = gauge.UmbralHearts > 0 ? FireIVMpCost : FireIVMpCost * 2;
        var aoeOrCleave = aoe || (cleave2 && level >= FlareStarLevel);
        var mainFireSpell = aoeOrCleave
            ? (level >= FlareLevel ? Flare : (level >= FireIILevel ? FireII : Fire))
            : (level >= FireIVLevel ? FireIV : Fire);
        var fireCastBlocked = moving
            || (castLimitMs is not null && !IsCastAllowed(frame, mainFireSpell, moving: false, instantReady, firestarter, castLimitMs));
        // 短途移动或世界读条上限受限时保留炽炎/核爆所需的 MP，改用下方的瞬发兜底。终战与停机前仍可抢绝望。
        var preserveFireMp = fireCastBlocked && !instantReady && gauge.InAstralFire && !downtimeImminent && fightRemainingMs > 2_600
            && ((level >= FlareStarLevel && mp >= nextF4Cost)
                || (aoeOrCleave && level >= FlareLevel && mp >= FlareMinMp));
        if ((!aoe || level < FireIILevel) && gauge.InAstralFire)
        {
            if (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && CanCast(FlareStar, native))
                return Hit(FlareStar);

            if (firestarter && gauge.AstralFireStacks < ElementStackCap && level >= FireIIILevel && CanUse(FireIII, native))
                return Hit(FireIII);

            if (level >= FireIVLevel)
            {
                // 终战或世界停手倒计时临近且瞬发绝望收尾更稳时直接打绝望，避免读条绝杀前断条空转。
                if ((fightRemainingMs <= 2_600 || (usingWorldDowntime && nextDowntimeInMs <= 2_600))
                    && level >= DespairLevel && level >= FlareStarLevel && mp >= DespairMinMp
                    && CanCast(Despair, native))
                    return Hit(Despair);

                if ((!moving || instantReady) && !(cleave2 && !aoe && level >= FlareStarLevel)
                    && level >= ParadoxLevel && gauge.IsParadoxActive && mp >= ParadoxAfMpCost
                    && (level < FlareStarLevel
                        || (gauge.AstralSoulStacks == 0 && gauge.UmbralHearts == 0 && mp <= 3_200)
                        || mp < nextF4Cost)
                    && CanUse(Paradox, native))
                    return Hit(Paradox);

                if (mp >= nextF4Cost && (level < FlareStarLevel || gauge.AstralSoulStacks < AstralSoulCap)
                    && CanCast(FireIV, native))
                    return Hit(FireIV);

                if ((!moving || instantReady) && !(cleave2 && !aoe && level >= FlareStarLevel)
                    && level >= ParadoxLevel && gauge.IsParadoxActive && mp >= ParadoxAfMpCost && CanUse(Paradox, native))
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
                if (ShouldWaitForManafont(frame, level, mp, canUseManafontNow))
                    return ResolverResult.NoDecision;
                return Hit(BlizzardIII);
            }
            if (level < BlizzardIIILevel && CanCast(Blizzard, native))
            {
                if (ShouldWaitForManafont(frame, level, mp, canUseManafontNow))
                    return ResolverResult.NoDecision;
                return Hit(Blizzard);
            }
        }
        // 6. 单体/2目标灵极冰阶段。
        else if ((!aoe || level < FireIILevel) && gauge.InUmbralIce)
        {
            if (transposePending)
            {
                if (forecast)
                {
                    if (cleave2 && level >= FlareStarLevel && CanUse(Flare, native))
                        return Hit(Flare);
                    if (firestarter && level >= FireIIILevel && CanUse(FireIII, native))
                        return Hit(FireIII);
                    if (level < FireIIILevel && level >= FireLevel && CanUse(Fire, native))
                        return Hit(Fire);
                }
                return ResolverResult.NoDecision;
            }

            if (!iceReadyToLeave)
            {
                if (level >= BlizzardIVLevel)
                {
                    if ((gauge.UmbralHearts < UmbralHeartCap || (!iceMpPending && mp < 9_000)) && CanCast(BlizzardIV, native))
                        return Hit(BlizzardIV);
                    if (gauge.UmbralIceStacks < ElementStackCap && CanCast(BlizzardIII, native))
                        return Hit(BlizzardIII);
                }
                else
                {
                    if (gauge.UmbralIceStacks < ElementStackCap && level >= BlizzardIIILevel && CanCast(BlizzardIII, native))
                        return Hit(BlizzardIII);
                    if (mp < 9_000 && CanCast(Blizzard, native))
                        return Hit(Blizzard);
                }
            }

            if (level >= ParadoxLevel && gauge.IsParadoxActive
                && !(cleave2 && level >= FlareStarLevel && shouldAoETranspose)
                && CanUse(Paradox, native))
                return Hit(Paradox);

            if (iceReadyToLeave || fightEnding || downtimeImminent)
            {
                if (cleave2 && shouldAoETranspose)
                    return forecast && CanUse(Flare, native) ? Hit(Flare) : ResolverResult.NoDecision;

                if (level >= FireIIILevel && (firestarter || !moving || instantReady) && CanCast(FireIII, native))
                    return Hit(FireIII);
                if (level < FireIIILevel && level >= FireLevel && CanCast(Fire, native))
                    return Hit(Fire);
            }

            if (level < BlizzardIIILevel && CanCast(Blizzard, native))
                return Hit(Blizzard);
        }
        // 7. 无属性起手回补。
        else
        {
            if (level >= FireIIILevel && mp >= UnattributedFireIIISafeMp && CanCast(FireIII, native))
                return Hit(FireIII);
            if (level >= BlizzardIIILevel && CanCast(BlizzardIII, native))
                return Hit(BlizzardIII);
            if (level < FireIIILevel && level >= FireLevel && mp >= FireMpCost * 2 && CanCast(Fire, native))
                return Hit(Fire);
            if (level < BlizzardIIILevel && CanCast(Blizzard, native))
                return Hit(Blizzard);
        }

        // 8. 移动或世界读条受限兜底：顺延未触发瞬发时依次消耗通晓、悖论、AF3 云砧、火苗、云砧、灵极魂与崩溃。
        if (moving || castLimitMs is not null)
        {
            if (gauge.PolyglotStacks > 0 && polySpell is { } movePoly && CanCast(movePoly, native))
                return Hit(movePoly);
            if (level >= ParadoxLevel && gauge.IsParadoxActive && (!gauge.InAstralFire || mp >= ParadoxAfMpCost)
                && CanUse(Paradox, native))
                return Hit(Paradox);
            if (gauge.InAstralFire && gauge.AstralFireStacks >= ElementStackCap
                && thunderhead && !dotBlacklisted && !skipDotForDyingTrash
                && dotRemainingMs <= MoveThunderMaxRemainingMs
                && thunder is { } afMoveThunder && CanUse(afMoveThunder, native))
                return Hit(afMoveThunder);
            if (firestarter && level >= FireIIILevel
                && !(gauge.InUmbralIce && !iceReadyToLeave)
                && !(gauge.InAstralFire && gauge.AstralFireStacks >= ElementStackCap && mp < DespairMinMp)
                && CanUse(FireIII, native))
                return Hit(FireIII);
            if (thunderhead && !dotBlacklisted && !skipDotForDyingTrash
                && dotRemainingMs <= MoveThunderMaxRemainingMs
                && thunder is { } moveThunder && CanUse(moveThunder, native))
                return Hit(moveThunder);
            if (gauge.InUmbralIce && !iceReadyToLeave && level >= UmbralSoulLevel && CanUse(UmbralSoul))
                return SelfGcd(UmbralSoul);
            var unattributedAwaitingInstant = !gauge.InAstralFire && !gauge.InUmbralIce && !instantReady
                && ((level >= SwiftcastLevel && Ready(frame, Swiftcast))
                    || (level >= TriplecastLevel && Ready(frame, Triplecast)));
            if (!preserveFireMp && !(gauge.InUmbralIce && !iceReadyToLeave)
                && !unattributedAwaitingInstant
                && level >= ScatheLevel && mp >= ScatheMpCost && CanUse(Scathe, native))
                return Hit(Scathe);
        }

        return ResolverResult.NoDecision;
    }

    private ResolverResult PickPrecombatGcd(
        ICombatFrame frame,
        byte level,
        in BlackMageGauge gauge,
        bool forecast = false,
        bool ignoreWorldMaxCastTime = false)
    {
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
            return ResolverResult.NoDecision;

        if (!TryAttackTarget(frame, null, out var target, out var native) || target.InCombat != true)
            return ResolverResult.NoDecision;

        var hits = CircleHits(frame, target, null);
        var aoe = hits >= 3 && level >= BlizzardIILevel;
        var cleave2 = hits >= 2;
        var moving = frame.Player.IsMoving == true;
        var mp = frame.Player.CurrentMp;
        var instantReady = HasStatus(frame, TriplecastStatus) || HasStatus(frame, SwiftcastStatus);
        var firestarter = HasStatus(frame, FirestarterStatus);
        var thunderhead = HasStatus(frame, ThunderheadStatus);
        var dotBlacklisted = _timeline.IsDotBlacklisted(target.DataId);
        var worldMaxCastTimeMs = ignoreWorldMaxCastTime ? null : ReadWorldMaxCastTimeMs(frame);
        bool CanUsePrecombat(ActionCatalogEntry action) => Ready(frame, action, native, forecast);
        bool CanCastPrecombat(ActionCatalogEntry spell) =>
            CanUsePrecombat(spell) && IsCastAllowed(frame, spell, moving, instantReady, firestarter, worldMaxCastTimeMs);
        var castConstrained = moving || worldMaxCastTimeMs is not null;

        if (gauge.InAstralFire)
        {
            if (thunderhead && !dotBlacklisted && ThunderFor(level, hits) is { } thunderAction
                && CanUsePrecombat(thunderAction))
                return Hit(thunderAction);

            if (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && CanCastPrecombat(FlareStar))
                return Hit(FlareStar);
            if ((aoe || (cleave2 && level >= FlareStarLevel)) && level >= FlareLevel && mp >= FlareMinMp
                && CanCastPrecombat(Flare))
                return Hit(Flare);
            if (gauge.PolyglotStacks > 0 && PolyglotFor(level, cleave2) is { } poly && CanCastPrecombat(poly))
                return Hit(poly);
            if (level >= FireIVLevel && mp >= (gauge.UmbralHearts > 0 ? FireIVMpCost : FireIVMpCost * 2)
                && CanCastPrecombat(FireIV))
                return Hit(FireIV);
            if (level >= ParadoxLevel && gauge.IsParadoxActive && mp >= ParadoxAfMpCost
                && CanUsePrecombat(Paradox))
                return Hit(Paradox);
            if (level >= DespairLevel && mp >= DespairMinMp && CanCastPrecombat(Despair))
                return Hit(Despair);
            if (level < FireIVLevel && mp >= FireMpCost * 2 && CanCastPrecombat(Fire))
                return Hit(Fire);
            if (aoe)
            {
                if (level >= HighBlizzardIILevel && CanCastPrecombat(HighBlizzardII))
                    return Hit(HighBlizzardII);
                if (level < HighBlizzardIILevel && CanCastPrecombat(BlizzardII))
                    return Hit(BlizzardII);
            }
            if (!aoe || level < BlizzardIILevel)
            {
                if (level >= BlizzardIIILevel && CanCastPrecombat(BlizzardIII))
                    return Hit(BlizzardIII);
                if (level < BlizzardIIILevel && CanCastPrecombat(Blizzard))
                    return Hit(Blizzard);
            }
            return ResolverResult.NoDecision;
        }

        if (gauge.InUmbralIce)
        {
            if (thunderhead && !dotBlacklisted && ThunderFor(level, hits) is { } thunderAction
                && CanUsePrecombat(thunderAction))
                return Hit(thunderAction);

            var iceReady = gauge.UmbralIceStacks >= ElementStackCap
                && (level < BlizzardIVLevel || gauge.UmbralHearts >= UmbralHeartCap)
                && mp >= 9_000;
            var transposePending = IsTransposeEffectPending(frame, level, in gauge, iceMpPending: false);
            if (transposePending)
                return ResolverResult.NoDecision;

            var shouldAoETranspose = iceReady
                && ((aoe && level >= FlareLevel) || (cleave2 && !aoe && level >= FlareStarLevel))
                && level >= TransposeLevel && Ready(frame, Transpose);

            if (!iceReady)
            {
                if (moving && !instantReady && level >= UmbralSoulLevel && Ready(frame, UmbralSoul, forecast: forecast))
                    return SelfGcd(UmbralSoul);
                if (aoe)
                {
                    if (gauge.UmbralIceStacks < ElementStackCap && gauge.UmbralHearts >= UmbralHeartCap && mp >= 9_000)
                    {
                        if (level >= HighBlizzardIILevel && CanCastPrecombat(HighBlizzardII))
                            return Hit(HighBlizzardII);
                        if (level < HighBlizzardIILevel && CanCastPrecombat(BlizzardII))
                            return Hit(BlizzardII);
                    }
                    if (level >= FreezeLevel && CanCastPrecombat(Freeze))
                        return Hit(Freeze);
                }
                if (!aoe)
                {
                    if (level >= BlizzardIVLevel
                        && (gauge.UmbralHearts < UmbralHeartCap || mp < 9_000)
                        && CanCastPrecombat(BlizzardIV))
                        return Hit(BlizzardIV);
                    if (gauge.UmbralIceStacks < ElementStackCap && level >= BlizzardIIILevel
                        && CanCastPrecombat(BlizzardIII))
                        return Hit(BlizzardIII);
                }
                if (!moving && worldMaxCastTimeMs is not null && !instantReady
                    && level >= UmbralSoulLevel && Ready(frame, UmbralSoul, forecast: forecast))
                    return SelfGcd(UmbralSoul);
            }
            else
            {
                if (aoe)
                {
                    if (shouldAoETranspose)
                        return ResolverResult.NoDecision;
                    if (level >= HighFireIILevel && CanCastPrecombat(HighFireII))
                        return Hit(HighFireII);
                    if (level < HighFireIILevel && level >= FireIILevel && CanCastPrecombat(FireII))
                        return Hit(FireII);
                    if (gauge.PolyglotStacks > 0 && PolyglotFor(level, true) is { } aoePoly && CanCastPrecombat(aoePoly))
                        return Hit(aoePoly);
                }
                else
                {
                    if (cleave2 && shouldAoETranspose)
                        return ResolverResult.NoDecision;
                    if (level >= ParadoxLevel && gauge.IsParadoxActive
                        && !(cleave2 && level >= FlareStarLevel && shouldAoETranspose)
                        && CanUsePrecombat(Paradox))
                        return Hit(Paradox);
                    if (level >= FireIIILevel && CanCastPrecombat(FireIII))
                        return Hit(FireIII);
                    if (level < FireIIILevel && level >= FireLevel && CanCastPrecombat(Fire))
                        return Hit(Fire);
                }
            }

            if (castConstrained && gauge.PolyglotStacks > 0 && PolyglotFor(level, cleave2) is { } movePoly
                && CanCastPrecombat(movePoly))
                return Hit(movePoly);
            if (castConstrained && level >= ParadoxLevel && gauge.IsParadoxActive && CanUsePrecombat(Paradox))
                return Hit(Paradox);
            return ResolverResult.NoDecision;
        }

        if (aoe)
        {
            if (level >= HighFireIILevel && mp >= FireIIMpCost * 2 && CanCastPrecombat(HighFireII))
                return Hit(HighFireII);
            if (level < HighFireIILevel && level >= FireIILevel && mp >= FireIIMpCost * 2 && CanCastPrecombat(FireII))
                return Hit(FireII);
            if (level >= HighBlizzardIILevel && CanCastPrecombat(HighBlizzardII))
                return Hit(HighBlizzardII);
            if (level < HighBlizzardIILevel && CanCastPrecombat(BlizzardII))
                return Hit(BlizzardII);
        }

        if (level >= FireIIILevel && (mp >= UnattributedFireIIISafeMp || firestarter) && CanCastPrecombat(FireIII))
            return Hit(FireIII);
        if (level >= BlizzardIIILevel && CanCastPrecombat(BlizzardIII))
            return Hit(BlizzardIII);
        if (level < FireIIILevel && level >= FireLevel && mp >= FireMpCost * 2 && CanCastPrecombat(Fire))
            return Hit(Fire);
        if (level < BlizzardIIILevel && CanCastPrecombat(Blizzard))
            return Hit(Blizzard);

        var unattributedAwaitingInstant = castConstrained && !instantReady
            && ((level >= SwiftcastLevel && Ready(frame, Swiftcast))
                || (level >= TriplecastLevel && Ready(frame, Triplecast)));
        if (castConstrained && !unattributedAwaitingInstant
            && level >= ScatheLevel && mp >= ScatheMpCost && CanUsePrecombat(Scathe))
            return Hit(Scathe);
        return ResolverResult.NoDecision;
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, EntitySnapshot? aimedAt = null,
        int? circleHits = null, IResolverContext? context = null)
    {
        if (!TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        var inCombat = frame.Encounter.InCombat == true;
        var precombatEngaging = false;
        if (!inCombat)
        {
            if (frame.IsProactiveAttack
                || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
                || !TryAttackTarget(frame, aimedAt, out var preTarget, out _)
                || preTarget.InCombat != true)
                return ResolverResult.NoDecision;
            precombatEngaging = true;
        }

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var worldDowntimeMs = ReadWorldDowntimeMs(frame, nextDowntimeInMs, fightRemainingMs);
        var usingWorldDowntime = worldDowntimeMs is not null;
        if (worldDowntimeMs is { } activeWorldDowntimeMs)
            nextDowntimeInMs = activeWorldDowntimeMs;
        var downtimeImminent = usingWorldDowntime
            ? nextDowntimeInMs is >= 0 and <= 5_000
            : nextDowntimeInMs is > 0 and <= 5_000;
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var worldMaxCastTimeMs = ReadWorldMaxCastTimeMs(frame);

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            var targetLostMs = _targetLostSinceMs != long.MaxValue
                ? Math.Max(0, frame.Header.SampledAtMs - _targetLostSinceMs)
                : 0;
            if (inCombat
                && targetLostMs >= TargetLostTransposeDebounceMs
                && gauge.InAstralFire && level >= UmbralSoulLevel && gauge.AstralSoulStacks < AstralSoulCap
                && Ready(frame, Transpose))
                return SelfOgcd(Transpose, allowIdle: true);
            return ResolverResult.NoDecision;
        }

        var mp = frame.Player.CurrentMp;
        var moving = frame.Player.IsMoving == true;
        var swift = HasStatus(frame, SwiftcastStatus);
        var triple = HasStatus(frame, TriplecastStatus);
        var leyLinesActive = HasStatus(frame, LeyLinesStatus);
        var thunderhead = HasStatus(frame, ThunderheadStatus);
        var firestarter = HasStatus(frame, FirestarterStatus);
        var maxPoly = MaxPolyglotForLevel(level);
        var raidBuffLeft = RaidBuffQuery.ActiveRemainingMs(frame, target.ObjectId, excludePlayerSource: true);
        var inHighBuff = raidBuffLeft > 0;
        var hits = CircleHits(frame, target, circleHits);
        var aoe = hits >= 3 && level >= BlizzardIILevel;
        var cleave2 = hits >= 2;
        var aoeOrCleave = aoe || (cleave2 && level >= FlareStarLevel);
        var saveBurst = ReadBoolSetting(context, BlackMageSettings.DungeonSaveBurst);
        var isDungeonTrash = IsDungeonTrash(frame, target);
        ComputeDungeonPackMetrics(frame, target, isDungeonTrash, saveBurst,
            out var aliveCombatEnemies, out var packAvgHpPercent, out var targetHpPercent,
            out var hasHealthyPack, out var packDying);
        var isUntimedDungeonBossFinish = frame.Encounter.IsDungeon == true
            && !isDungeonTrash
            && target.IsDummy != true
            && fightRemainingMs == long.MaxValue
            && targetHpPercent <= DungeonBossFinishHpPercent;
        var iceMpPending = gauge.UmbralIceStacks >= ElementStackCap
            && frame.Header.SampledAtMs <= _iceMpRestorePendingUntilMs;
        var transposePending = IsTransposeEffectPending(frame, level, in gauge, iceMpPending);
        var iceReadyToLeave = gauge.UmbralIceStacks >= ElementStackCap
            && (level < BlizzardIVLevel || gauge.UmbralHearts >= UmbralHeartCap)
            && (mp >= 9_000 || iceMpPending);
        var dotBlacklisted = _timeline.IsDotBlacklisted(target.DataId);
        var dotRemainingMs = ThunderDotRemainingMs(frame, target.ObjectId);
        var skipDotForDyingTrash = isDungeonTrash && saveBurst
            && (hits >= 2 ? packAvgHpPercent <= 30 : targetHpPercent <= 25);

        var nextF4Cost = gauge.UmbralHearts > 0 ? FireIVMpCost : FireIVMpCost * 2;
        var inEndOfFireTail = level >= ParadoxLevel && gauge.IsParadoxActive
            && gauge.AstralSoulStacks == 0 && gauge.UmbralHearts == 0 && mp <= 3_200;
        var hasFireCastAhead = gauge.InAstralFire && (
            (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap)
            || (aoeOrCleave && (mp >= FlareMinMp || (level < FlareLevel && mp >= FireIIMpCost * 2)))
            || (!aoeOrCleave && !inEndOfFireTail && (
                (level >= FireIVLevel && mp >= nextF4Cost)
                || (level < FireIVLevel && mp >= FireMpCost * 2))));

        // 1. 魔泉：星极火耗尽魔力且不覆盖 6 层星极魂时立即补满 10000 MP + 3 灵极心 + 悖论 + 云砧；副本残血小怪保留。
        if (inCombat && CanUseManafont(frame, level, gauge, mp, nextDowntimeInMs, fightRemainingMs,
                isDungeonTrash, saveBurst, hits, aliveCombatEnemies, packAvgHpPercent))
            return SelfOgcd(Manafont, allowIdle: true);

        // 1.5. 群体/2 目标灵极冰 III 就绪时，用星灵移位切入星极火 I 直打核爆 + 耀星（优于火二/炎）。
        if (((aoe && level >= FlareLevel) || (cleave2 && !aoe && level >= FlareStarLevel))
            && gauge.InUmbralIce && iceReadyToLeave && level >= TransposeLevel
            && Ready(frame, Transpose))
            return SelfOgcd(Transpose, allowIdle: true);

        // 2. 黑魔纹：开场或团辅窗口/不溢出 2 层充能时释放，停手/终战前与4人本Boss极残血保留；副本小怪站定且健康波次才开启。
        if (inCombat && !frame.BurstDisabled && !isUntimedDungeonBossFinish
            && level >= LeyLinesLevel && !leyLinesActive && !moving
            && !timelineBurstHold && nextDowntimeInMs > 10_000 && fightRemainingMs > 10_000
            && gauge.InAstralFire
            && (hasFireCastAhead || mp >= DespairMinMp || (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap))
            && Ready(frame, LeyLines))
        {
            bool llOpen;
            if (isDungeonTrash && saveBurst)
            {
                var llAction = FrameQuery.Action(frame, LeyLines.Key);
                var chargeReady = (llAction?.MaximumCharges ?? 1) < 2
                    || (llAction?.CurrentCharges ?? 0) >= 2
                    || WillCap(frame, LeyLines, 15_000);
                llOpen = StationaryDurationMs(frame) >= 1_500
                    && hits >= 3 && packAvgHpPercent >= 45
                    && chargeReady;
            }
            else
            {
                llOpen = IsOpening(frame) || inHighBuff || !RaidBuffQuery.HasPartyBuffer(frame)
                    || WillCap(frame, LeyLines, 10_000) || fightRemainingMs <= 25_000;
            }

            if (llOpen)
                return SelfOgcd(LeyLines);
        }

        // 3. 详述：非满层通晓且处于星极火/灵极冰时卡 CD 释放；濒死小怪波次避免溢层浪费。
        if (inCombat && level >= AmplifierLevel && (gauge.InAstralFire || gauge.InUmbralIce)
            && gauge.PolyglotStacks < maxPoly && fightRemainingMs > 6_000
            && !(isDungeonTrash && saveBurst && packDying && gauge.PolyglotStacks >= maxPoly - 1)
            && Ready(frame, Amplifier))
            return SelfOgcd(Amplifier);

        var hasReadyInstantForMovement =
            (thunderhead && !dotBlacklisted && !skipDotForDyingTrash && dotRemainingMs <= ThunderRefreshMs
                && ThunderFor(level, hits) is { } moveThunder && Ready(frame, moveThunder, native, forecast: true))
            || (gauge.PolyglotStacks > 0 && PolyglotFor(level, cleave2) is { } movePoly
                && FrameQuery.Action(frame, movePoly.Key)?.CastTimeMs is 0
                && Ready(frame, movePoly, native, forecast: true)
                && !(aoe && gauge.InAstralFire && mp >= FlareMinMp && !packDying))
            || (level >= ParadoxLevel && gauge.IsParadoxActive
                && (!gauge.InAstralFire || mp >= ParadoxAfMpCost)
                && Ready(frame, Paradox, native, forecast: true))
            || (!aoeOrCleave && level >= DespairLevel && FrameQuery.Action(frame, Despair.Key)?.CastTimeMs is 0
                && gauge.InAstralFire && level >= FlareStarLevel && mp >= DespairMinMp
                && mp < nextF4Cost && gauge.AstralSoulStacks < AstralSoulCap
                && Ready(frame, Despair, native, forecast: true))
            || (level >= FireIIILevel && gauge.InAstralFire && gauge.AstralFireStacks < ElementStackCap
                && firestarter && Ready(frame, FireIII, native, forecast: true))
            || ((isDungeonTrash || precombatEngaging) && gauge.InUmbralIce && !iceReadyToLeave
                && level >= UmbralSoulLevel && Ready(frame, UmbralSoul, forecast: true));

        var swiftReady = level >= SwiftcastLevel && !swift && !triple && Ready(frame, Swiftcast);
        var tripleReady = level >= TriplecastLevel && !swift && !triple && Ready(frame, Triplecast);
        var preferSwiftOverTriple = !hasFireCastAhead && swiftReady;
        var nextGcdNeedsCast = false;
        var nextGcdBlockedByMaxCastTime = false;
        if (!moving && (swiftReady || tripleReady))
        {
            if (inCombat)
            {
                var nextGcd = PickGcd(frame, target, hits, forecast: true, context: context);
                nextGcdNeedsCast = NextGcdNeedsCast(frame, nextGcd, firestarter);
            }

            if (worldMaxCastTimeMs is { } maxCastLimit && !hasReadyInstantForMovement)
            {
                var unconstrainedNextGcd = PickGcd(frame, target, hits, forecast: true, context: context, ignoreWorldMaxCastTime: true);
                nextGcdBlockedByMaxCastTime = NextGcdCastTimeMs(frame, unconstrainedNextGcd, firestarter) > maxCastLimit;
            }
        }

        var castBlockedInstantNeeded = !moving && nextGcdBlockedByMaxCastTime
            && !hasReadyInstantForMovement && !transposePending
            && !(isDungeonTrash && saveBurst && packDying);

        // 4. 三连咏唱：移动/读条受限急需瞬发（且无现成瞬发、非小怪残血、非即刻更合适），或爆发/充能防溢出窗口（核验下发确需读条）。
        if (tripleReady)
        {
            if (moving)
            {
                if (!hasReadyInstantForMovement && !transposePending
                    && !(isDungeonTrash && saveBurst && packDying) && !preferSwiftOverTriple)
                    return SelfOgcd(Triplecast, allowIdle: true);
            }
            else
            {
                if (inCombat && !(isDungeonTrash && saveBurst && packDying) && !isUntimedDungeonBossFinish)
                {
                    var shouldBurstTriple = hasFireCastAhead
                        && (nextGcdNeedsCast || nextGcdBlockedByMaxCastTime)
                        && !downtimeImminent && fightRemainingMs > 6_000
                        && (inHighBuff || leyLinesActive || IsOpening(frame)
                            || WillCap(frame, Triplecast, 8_000)
                            || (isDungeonTrash && aoe && hasHealthyPack));
                    if (shouldBurstTriple)
                        return SelfOgcd(Triplecast, allowIdle: nextGcdBlockedByMaxCastTime);
                }

                if (castBlockedInstantNeeded && !swiftReady)
                    return SelfOgcd(Triplecast, allowIdle: true);
            }
        }

        // 5. 即刻咏唱：移动/读条受限兜底（含无属性开怪）或星极火中卡 CD 加速确需读条法术；不与火苗星灵移位后的瞬发爆炎冲突。
        if (swiftReady)
        {
            if (moving)
            {
                if (!hasReadyInstantForMovement && !transposePending && !(isDungeonTrash && saveBurst && packDying))
                    return SelfOgcd(Swiftcast, allowIdle: true);
            }
            else
            {
                if (castBlockedInstantNeeded)
                    return SelfOgcd(Swiftcast, allowIdle: true);
                if (inCombat && !(isDungeonTrash && saveBurst && packDying)
                    && !(gauge.InAstralFire && gauge.AstralFireStacks < ElementStackCap && firestarter)
                    && hasFireCastAhead && nextGcdNeedsCast && !downtimeImminent && fightRemainingMs > 4_000)
                    return SelfOgcd(Swiftcast);
            }
        }

        // 5.5. 灵极冰 III 补齐灵极心、魔力并打完冰悖论后，持有火苗时用星灵移位切入星极火 I 打火苗爆炎（1.4x 增伤）。
        if (inCombat && !aoe && level >= FireIIILevel && level >= TransposeLevel
            && gauge.InUmbralIce && gauge.UmbralIceStacks >= ElementStackCap
            && mp >= 9_000 && firestarter
            && (level < BlizzardIVLevel || gauge.UmbralHearts >= UmbralHeartCap)
            && (level < ParadoxLevel || !gauge.IsParadoxActive)
            && Ready(frame, Transpose))
            return SelfOgcd(Transpose);

        // 6. 低等级（Lv4–34 习得冰封/爆炎前）使用星灵移位切换火/冰并触发云砧。
        if (inCombat && level < BlizzardIIILevel && level >= TransposeLevel && Ready(frame, Transpose))
        {
            if (gauge.InAstralFire && mp < FireMpCost * 2)
                return SelfOgcd(Transpose);
            if (gauge.InUmbralIce && mp >= 9_000)
                return SelfOgcd(Transpose);
        }

        return ResolverResult.NoDecision;
    }

    private long StationaryDurationMs(ICombatFrame frame) =>
        _stationarySinceMs != long.MaxValue ? Math.Max(0, frame.Header.SampledAtMs - _stationarySinceMs) : 0;

    internal static bool ReadBoolSetting(ICallbackContext? context, string key, bool fallback = true) =>
        context is IResolverContext resolver
            ? SettingQuery.ReadBoolOrDefault(resolver, key, fallback)
            : context is not null && context.TryGetSetting(key, out var value) && value.Kind == SettingValueKind.Bool
                ? value.Bool
                : fallback;

    private static bool IsDungeonTrash(ICombatFrame frame, in EntitySnapshot target) =>
        frame.Encounter.IsDungeon == true
        && frame.Encounter.InBossBattle != true
        && target.IsBoss != true
        && target.IsDummy != true;

    private static void ComputeDungeonPackMetrics(
        ICombatFrame frame,
        in EntitySnapshot target,
        bool isDungeonTrash,
        bool saveBurst,
        out int aliveCombatEnemies,
        out int packAvgHpPercent,
        out int targetHpPercent,
        out bool hasHealthyPack,
        out bool packDying)
    {
        targetHpPercent = FrameQuery.HpPercent(target) ?? 100;
        if (isDungeonTrash && saveBurst)
        {
            var count = 0;
            var hpSum = 0;
            var entities = frame.Entities.Span;
            for (var i = 0; i < entities.Length; i++)
            {
                ref readonly var entity = ref entities[i];
                if (entity.IsHostile == true
                    && entity.IsTargetable == true
                    && entity.IsDead != true
                    && (entity.InCombat == true || entity.ObjectId == target.ObjectId))
                {
                    count++;
                    hpSum += FrameQuery.HpPercent(entity) ?? 100;
                }
            }

            if (count == 0)
            {
                aliveCombatEnemies = 1;
                packAvgHpPercent = targetHpPercent;
            }
            else
            {
                aliveCombatEnemies = count;
                packAvgHpPercent = hpSum / aliveCombatEnemies;
            }

            hasHealthyPack = (aliveCombatEnemies >= 3 && packAvgHpPercent >= 35)
                || (aliveCombatEnemies >= 2 && packAvgHpPercent >= 55)
                || (aliveCombatEnemies == 1 && targetHpPercent >= 65);
            packDying = !hasHealthyPack;
            return;
        }

        aliveCombatEnemies = 1;
        packAvgHpPercent = 100;
        hasHealthyPack = true;
        packDying = false;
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
        {
            if (!TargetQuery.TryAttackTarget(frame, out target, out native, AttackRange)
                || !TargetQuery.IsReachableOrUnknown(frame, Blizzard.Key, target.ObjectId))
            {
                target = default;
                native = null;
                return false;
            }

            return true;
        }

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return TargetQuery.IsReachableOrUnknown(frame, Blizzard.Key, target.ObjectId);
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

    private bool IsTransposeEffectPending(ICombatFrame frame, byte level, in BlackMageGauge gauge, bool iceMpPending)
    {
        if (!gauge.InUmbralIce)
            return false;
        if (frame.Header.SampledAtMs <= _transposePendingUntilMs)
            return true;
        return (gauge.UmbralIceStacks >= ElementStackCap || (level < BlizzardIIILevel && frame.Player.CurrentMp >= 9_000))
            && (frame.Player.CurrentMp >= 9_000 || iceMpPending)
            && FrameQuery.Action(frame, Transpose.Key) is { CooldownDurationMs: > 0, CooldownRemainingMs: > 0 } tr
            && tr.CooldownDurationMs - tr.CooldownRemainingMs <= TransposeEffectGraceMs;
    }

    private static long? ReadWorldMaxCastTimeMs(ICombatFrame frame) =>
        frame.WorldHints is { IsAvailable: true, MaxCastTimeMs: { } maxCastTimeMs }
            ? Math.Max(0L, maxCastTimeMs)
            : null;

    private static long? ReadWorldDowntimeMs(ICombatFrame frame, long timelineDowntimeInMs, long timelineFightRemainingMs) =>
        timelineDowntimeInMs == long.MaxValue
        && timelineFightRemainingMs == long.MaxValue
        && frame.WorldHints is { IsAvailable: true, NextDowntimeInMs: { } worldDowntimeMs and >= 0 }
            ? worldDowntimeMs
            : null;

    private static bool IsCastAllowed(
        ICombatFrame frame,
        ActionCatalogEntry spell,
        bool moving,
        bool instantReady,
        bool firestarter,
        long? castLimitMs)
    {
        if (instantReady || (spell == FireIII && firestarter))
            return true;

        var castTimeMs = FrameQuery.Action(frame, spell.Key)?.CastTimeMs;
        if (castTimeMs is 0)
            return true;

        if (moving)
            return false;

        return castLimitMs is not { } limit || castTimeMs is not > 0 || castTimeMs <= limit;
    }

    private static long NextGcdCastTimeMs(ICombatFrame frame, in ResolverResult nextGcd, bool firestarter)
    {
        if (nextGcd.Outcome != ResolverOutcome.Execute)
            return 0;
        var key = nextGcd.Intent.ActionKey;
        if (firestarter && key == FireIII.Key)
            return 0;
        return FrameQuery.Action(frame, key)?.CastTimeMs ?? 0;
    }

    private static bool NextGcdNeedsCast(ICombatFrame frame, in ResolverResult nextGcd, bool firestarter) =>
        NextGcdCastTimeMs(frame, nextGcd, firestarter) > 0;

    private static bool IsManafontEffectPending(ICombatFrame frame) =>
        FrameQuery.Action(frame, Manafont.Key) is { CooldownDurationMs: > 0, CooldownRemainingMs: > 0 } mf
        && mf.CooldownDurationMs - mf.CooldownRemainingMs <= ManafontEffectGraceMs;

    private static bool CanUseManafont(
        ICombatFrame frame,
        byte level,
        in BlackMageGauge gauge,
        uint? mp,
        long nextDowntimeInMs,
        long fightRemainingMs,
        bool isDungeonTrash,
        bool saveBurst,
        int hits,
        int aliveCombatEnemies,
        int packAvgHpPercent)
    {
        var manafontDowntime = nextDowntimeInMs is >= 0 and <= 5_000;
        var trashHold = isDungeonTrash && saveBurst
            && !(hits >= 3 && packAvgHpPercent >= 40 || aliveCombatEnemies >= 2 && packAvgHpPercent >= 50);
        return level >= ManafontLevel
            && gauge.InAstralFire
            && mp < DespairMinMp
            && (level < FlareStarLevel || gauge.AstralSoulStacks < AstralSoulCap)
            && !manafontDowntime
            && fightRemainingMs > 4_000
            && !trashHold
            && Ready(frame, Manafont);
    }

    private static bool ShouldWaitForManafont(ICombatFrame frame, byte level, uint? mp, bool canUseManafontNow)
    {
        if (level < ManafontLevel || mp >= DespairMinMp)
            return false;
        if (IsManafontEffectPending(frame))
            return true;
        return canUseManafontNow;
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
