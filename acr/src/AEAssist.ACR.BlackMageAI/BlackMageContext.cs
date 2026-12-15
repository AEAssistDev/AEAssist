using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlackMage.BlackMageActions;
using static AEAssist4.Jobs.BlackMage.BlackMageJobFacts;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>
/// 黑魔法师单帧栈上求值上下文（<c>readonly ref struct</c>）：聚合帧快照、等级、量谱、目标与距离、
/// 移动/禁读条约束、时间轴窗口与副本省爆发状态，供 GCD/oGCD 纯优先级规则链零堆分配求值。
/// </summary>
internal readonly ref struct BlackMageContext
{
    private const long FightEndDumpMs = 12_000;
    private const long GcdDowntimeDumpMs = 4_500;
    private const long OgcdDowntimeDumpMs = 5_000;
    private const long ManafontEffectGraceMs = 1_500;
    private const int DungeonBossFinishHpPercent = 5;

    /// <summary>构造当前帧黑魔法师求值上下文。</summary>
    public BlackMageContext(
        ICombatFrame frame,
        IResolverContext? resolverContext,
        BlackMagePolicy policy,
        byte level,
        in BlackMageGauge gauge,
        bool forecast,
        bool ignoreWorldMaxCastTime,
        bool isOgcd,
        EntitySnapshot? aimedAt,
        int? circleHits)
    {
        Frame = frame;
        ResolverContext = resolverContext;
        Policy = policy;
        Level = level;
        Gauge = gauge;
        Forecast = forecast;
        IgnoreWorldMaxCastTime = ignoreWorldMaxCastTime;
        AimedAt = aimedAt;
        CircleHitsInput = circleHits;

        InCombat = frame.Encounter.InCombat == true;
        IsProactiveAttack = frame.IsProactiveAttack;
        IsPrecombatGcd = !isOgcd && !InCombat && !IsProactiveAttack;

        Mp = frame.Player.CurrentMp;
        Moving = frame.Player.IsMoving == true;
        CannotHardcast = ignoreWorldMaxCastTime
            ? (Moving || frame.HoldCasts)
            : FrameQuery.CannotHardcast(frame);

        SwiftcastActive = BlackMagePolicy.HasStatus(frame, SwiftcastStatus);
        TriplecastActive = BlackMagePolicy.HasStatus(frame, TriplecastStatus);
        InstantReady = TriplecastActive || SwiftcastActive;
        LeyLinesActive = BlackMagePolicy.HasStatus(frame, LeyLinesStatus);
        Thunderhead = BlackMagePolicy.HasStatus(frame, ThunderheadStatus);
        Firestarter = BlackMagePolicy.HasStatus(frame, FirestarterStatus);
        MaxPolyglot = MaxPolyglotForLevel(level);

        WorldMaxCastTimeMs = ignoreWorldMaxCastTime ? null : ReadWorldMaxCastTimeMs(frame);

        var timeline = policy.RefreshTimeline();
        NowMs = policy.TimelineNowMs(frame);
        FightRemainingMs = timeline.FightRemainingMs(NowMs);
        var timelineDowntimeInMs = timeline.NextDowntimeInMs(NowMs);
        var worldDowntimeMs = ReadWorldDowntimeMs(frame, timelineDowntimeInMs, FightRemainingMs);
        UsingWorldDowntime = worldDowntimeMs is not null;
        NextDowntimeInMs = worldDowntimeMs ?? timelineDowntimeInMs;

        long? castLimitMs = WorldMaxCastTimeMs;
        if (worldDowntimeMs is { } downtimeLimitMs)
            castLimitMs = castLimitMs is { } limit ? Math.Min(limit, downtimeLimitMs) : downtimeLimitMs;
        CastLimitMs = castLimitMs;
        CastConstrained = CannotHardcast || castLimitMs is not null;

        FightEnding = FightRemainingMs <= FightEndDumpMs;
        GcdDowntimeImminent = UsingWorldDowntime
            ? NextDowntimeInMs is >= 0 and <= GcdDowntimeDumpMs
            : NextDowntimeInMs is > 0 and <= GcdDowntimeDumpMs;
        OgcdDowntimeImminent = UsingWorldDowntime
            ? NextDowntimeInMs is >= 0 and <= OgcdDowntimeDumpMs
            : NextDowntimeInMs is > 0 and <= OgcdDowntimeDumpMs;
        TimelineBurstHold = policy.IsTimelineBurstHeld(NowMs, FightRemainingMs);

        SaveBurst = BlackMagePolicy.ReadBoolSetting(resolverContext, BlackMageSettings.DungeonSaveBurst);

        // oGCD 脱战仅在非主动攻击、非倒计时且目标已进战时允许预拉。
        PrecombatOgcdBlocked = isOgcd && !InCombat && IsProactiveAttack;
        if (isOgcd && !InCombat && (IsProactiveAttack || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown))
        {
            HasTarget = false;
            Target = default;
            NativeTarget = null;
            TargetDistanceYalms = float.NaN;
            PrecombatEngaging = false;
        }
        else if (!IsPrecombatGcd)
        {
            HasTarget = BlackMagePolicy.TryAttackTarget(frame, aimedAt, out var target, out var native);
            Target = target;
            NativeTarget = native;
            TargetDistanceYalms = HasTarget && frame.Player.PositionYalms is { } playerPos && target.PositionYalms is { } targetPos
                ? Vector3.Distance(playerPos, targetPos)
                : float.NaN;
            if (isOgcd && !InCombat)
            {
                if (!HasTarget || target.InCombat != true)
                {
                    HasTarget = false;
                    Target = default;
                    NativeTarget = null;
                    TargetDistanceYalms = float.NaN;
                    PrecombatEngaging = false;
                    PrecombatOgcdBlocked = true;
                }
                else
                {
                    PrecombatEngaging = true;
                }
            }
            else
            {
                PrecombatEngaging = false;
            }
        }
        else
        {
            HasTarget = false;
            Target = default;
            NativeTarget = null;
            TargetDistanceYalms = float.NaN;
            PrecombatEngaging = false;
        }

        if (!HasTarget)
        {
            CircleHits = 0;
            Aoe = false;
            Cleave2 = false;
            AoeOrCleave = false;
            RaidBuffLeftMs = 0;
            InHighBuff = false;
            DotBlacklisted = false;
            TargetAliveMs = 0;
            DotRemainingMs = 0;
            ThunderAction = null;
            PolyglotAction = null;
            IsDungeonTrash = false;
            AliveCombatEnemies = 0;
            PackAvgHpPercent = 100;
            TargetHpPercent = 100;
            HasHealthyPack = true;
            PackDying = false;
            IsUntimedDungeonBossFinish = false;
            SkipDotForDyingTrash = false;
            IceMpPending = false;
            TransposePending = false;
            IceReadyToLeave = false;
            ShouldAoETranspose = false;
            CanUseManafontNow = false;
            NextFireIVCost = gauge.UmbralHearts > 0 ? FireIVMpCost : FireIVMpCost * 2;
            PreserveFireMp = false;
            HasFireCastAhead = false;
            ShouldWaitForManafont = false;
            return;
        }

        CircleHits = BlackMagePolicy.CircleHits(frame, Target, circleHits);
        Aoe = CircleHits >= 3 && level >= BlizzardIILevel;
        Cleave2 = CircleHits >= 2;
        AoeOrCleave = Aoe || (Cleave2 && level >= FlareStarLevel);

        RaidBuffLeftMs = policy.GetRaidBuffRemainingMs(frame, Target.ObjectId);
        InHighBuff = RaidBuffLeftMs > 0;
        DotBlacklisted = timeline.IsDotBlacklisted(Target.DataId);
        var targetDespawnMs = timeline.TargetDespawnMs(Target.DataId);
        TargetAliveMs = Math.Min(FightRemainingMs,
            targetDespawnMs is { } despawn ? Math.Max(0, despawn - NowMs) : long.MaxValue);
        DotRemainingMs = BlackMagePolicy.ThunderDotRemainingMs(frame, Target.ObjectId);

        ThunderAction = BlackMagePolicy.ThunderFor(level, CircleHits);
        PolyglotAction = BlackMagePolicy.PolyglotFor(level, Cleave2);

        IceMpPending = policy.IsIceMpPending(frame, in gauge);
        TransposePending = policy.IsTransposeEffectPending(frame, level, in gauge, IceMpPending);

        IsDungeonTrash = DungeonTrashQuery.IsDungeonTrash(frame, Target);
        policy.ComputeDungeonPackMetrics(
            frame,
            Target,
            IsDungeonTrash,
            SaveBurst,
            out var aliveCombatEnemies,
            out var packAvgHpPercent,
            out var targetHpPercent,
            out var hasHealthyPack,
            out var packDying);
        AliveCombatEnemies = aliveCombatEnemies;
        PackAvgHpPercent = packAvgHpPercent;
        TargetHpPercent = targetHpPercent;
        HasHealthyPack = hasHealthyPack;
        PackDying = packDying;

        IsUntimedDungeonBossFinish = frame.Encounter.IsDungeon == true
            && !IsDungeonTrash
            && Target.IsDummy != true
            && FightRemainingMs == long.MaxValue
            && TargetHpPercent <= DungeonBossFinishHpPercent;

        SkipDotForDyingTrash = IsDungeonTrash && SaveBurst
            && (CircleHits >= 2 ? PackAvgHpPercent <= 30 : TargetHpPercent <= 25);

        IceReadyToLeave = gauge.UmbralIceStacks >= ElementStackCap
            && (level < BlizzardIVLevel || gauge.UmbralHearts >= UmbralHeartCap)
            && (Mp >= 9_000 || IceMpPending);

        ShouldAoETranspose = gauge.InUmbralIce && IceReadyToLeave
            && ((Aoe && level >= FlareLevel) || (Cleave2 && !Aoe && level >= FlareStarLevel))
            && level >= TransposeLevel && BlackMagePolicy.Ready(frame, Transpose);

        CanUseManafontNow = ComputeCanUseManafont(
            frame, level, in gauge, Mp, NextDowntimeInMs, FightRemainingMs,
            IsDungeonTrash, SaveBurst, CircleHits, AliveCombatEnemies, PackAvgHpPercent);

        ShouldWaitForManafont = level >= ManafontLevel && Mp < DespairMinMp
            && (IsManafontEffectPending(frame) || CanUseManafontNow);

        NextFireIVCost = gauge.UmbralHearts > 0 ? FireIVMpCost : FireIVMpCost * 2;
        var mainFireSpell = AoeOrCleave
            ? (level >= FlareLevel ? Flare : (level >= FireIILevel ? FireII : Fire))
            : (level >= FireIVLevel ? FireIV : Fire);
        var fireCastBlocked = CannotHardcast
            || (CastLimitMs is not null && !IsCastAllowed(frame, mainFireSpell, cannotHardcast: false, InstantReady, Firestarter, CastLimitMs));
        PreserveFireMp = fireCastBlocked && !InstantReady && gauge.InAstralFire && !GcdDowntimeImminent && FightRemainingMs > 2_600
            && ((level >= FlareStarLevel && Mp >= NextFireIVCost)
                || (AoeOrCleave && level >= FlareLevel && Mp >= FlareMinMp));

        var inEndOfFireTail = level >= ParadoxLevel && gauge.IsParadoxActive
            && gauge.AstralSoulStacks == 0 && gauge.UmbralHearts == 0 && Mp <= 3_200;
        HasFireCastAhead = gauge.InAstralFire && (
            (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap)
            || (AoeOrCleave && (Mp >= FlareMinMp || (level < FlareLevel && Mp >= FireIIMpCost * 2)))
            || (!AoeOrCleave && !inEndOfFireTail && (
                (level >= FireIVLevel && Mp >= NextFireIVCost)
                || (level < FireIVLevel && Mp >= FireMpCost * 2))));
    }

    public ICombatFrame Frame { get; }
    public IResolverContext? ResolverContext { get; }
    public BlackMagePolicy Policy { get; }
    public byte Level { get; }
    public BlackMageGauge Gauge { get; }
    public bool Forecast { get; }
    public bool IgnoreWorldMaxCastTime { get; }
    public EntitySnapshot? AimedAt { get; }
    public int? CircleHitsInput { get; }

    public bool InCombat { get; }
    public bool IsProactiveAttack { get; }
    public bool IsPrecombatGcd { get; }
    public bool PrecombatOgcdBlocked { get; }
    public bool PrecombatEngaging { get; }

    public bool HasTarget { get; }
    public EntitySnapshot Target { get; }
    public ulong? NativeTarget { get; }
    public float TargetDistanceYalms { get; }
    public bool HasCombatTarget => !IsPrecombatGcd && HasTarget;

    public uint? Mp { get; }
    public bool Moving { get; }
    public bool CannotHardcast { get; }
    public bool SwiftcastActive { get; }
    public bool TriplecastActive { get; }
    public bool InstantReady { get; }
    public bool LeyLinesActive { get; }
    public bool Thunderhead { get; }
    public bool Firestarter { get; }
    public byte MaxPolyglot { get; }

    public long? WorldMaxCastTimeMs { get; }
    public long? CastLimitMs { get; }
    public bool CastConstrained { get; }

    public long NowMs { get; }
    public long FightRemainingMs { get; }
    public long NextDowntimeInMs { get; }
    public bool UsingWorldDowntime { get; }
    public bool FightEnding { get; }
    public bool GcdDowntimeImminent { get; }
    public bool OgcdDowntimeImminent { get; }
    public bool TimelineBurstHold { get; }

    public int CircleHits { get; }
    public bool Aoe { get; }
    public bool Cleave2 { get; }
    public bool AoeOrCleave { get; }

    public long RaidBuffLeftMs { get; }
    public bool InHighBuff { get; }
    public bool DotBlacklisted { get; }
    public long TargetAliveMs { get; }
    public long DotRemainingMs { get; }

    public ActionCatalogEntry? ThunderAction { get; }
    public ActionCatalogEntry? PolyglotAction { get; }

    public bool SaveBurst { get; }
    public bool IsDungeonTrash { get; }
    public int AliveCombatEnemies { get; }
    public int PackAvgHpPercent { get; }
    public int TargetHpPercent { get; }
    public bool HasHealthyPack { get; }
    public bool PackDying { get; }
    public bool IsUntimedDungeonBossFinish { get; }
    public bool SkipDotForDyingTrash { get; }

    public bool IceMpPending { get; }
    public bool TransposePending { get; }
    public bool IceReadyToLeave { get; }
    public bool ShouldAoETranspose { get; }
    public bool CanUseManafontNow { get; }
    public bool ShouldWaitForManafont { get; }
    public uint NextFireIVCost { get; }
    public bool PreserveFireMp { get; }
    public bool HasFireCastAhead { get; }

    /// <summary>判断技能在当前帧（或前瞻窗内）与原生目标准入下是否就绪。</summary>
    public bool CanUse(ActionCatalogEntry action) =>
        BlackMagePolicy.Ready(Frame, action, NativeTarget, Forecast);

    /// <summary>判断不带原生目标过滤的自释放技能是否就绪。</summary>
    public bool CanUseSelf(ActionCatalogEntry action) =>
        BlackMagePolicy.Ready(Frame, action, null, Forecast);

    /// <summary>判断法术是否就绪且满足瞬发、禁读条与世界最大读条时间约束。</summary>
    public bool CanCast(ActionCatalogEntry spell) =>
        CanUse(spell) && IsCastAllowed(Frame, spell, CannotHardcast, InstantReady, Firestarter, CastLimitMs);

    /// <summary>判断指定技能是否就绪（不考虑前瞻窗）。</summary>
    public bool Ready(ActionCatalogEntry action) =>
        BlackMagePolicy.Ready(Frame, action);

    /// <summary>判断指定对敌技能在原生目标过滤下是否就绪（不考虑前瞻窗）。</summary>
    public bool ReadyOnTarget(ActionCatalogEntry action, bool forecast = false) =>
        BlackMagePolicy.Ready(Frame, action, NativeTarget, forecast);

    /// <summary>判断法术是否满足读条时间与移动/瞬发限制。</summary>
    internal static bool IsCastAllowed(
        ICombatFrame frame,
        ActionCatalogEntry spell,
        bool cannotHardcast,
        bool instantReady,
        bool firestarter,
        long? castLimitMs)
    {
        if (instantReady || (spell == FireIII && firestarter))
            return true;

        var castTimeMs = FrameQuery.Action(frame, spell.Key)?.CastTimeMs;
        if (castTimeMs is 0)
            return true;

        if (cannotHardcast)
            return false;

        return castLimitMs is not { } limit || castTimeMs is not > 0 || castTimeMs <= limit;
    }

    internal static long? ReadWorldMaxCastTimeMs(ICombatFrame frame) =>
        frame.WorldHints is { IsAvailable: true, MaxCastTimeMs: { } maxCastTimeMs }
            ? Math.Max(0L, maxCastTimeMs)
            : null;

    private static long? ReadWorldDowntimeMs(ICombatFrame frame, long timelineDowntimeInMs, long timelineFightRemainingMs) =>
        timelineDowntimeInMs == long.MaxValue
        && timelineFightRemainingMs == long.MaxValue
        && frame.WorldHints is { IsAvailable: true, NextDowntimeInMs: { } worldDowntimeMs and >= 0 }
            ? worldDowntimeMs
            : null;

    private static bool IsManafontEffectPending(ICombatFrame frame) =>
        FrameQuery.Action(frame, Manafont.Key) is { CooldownDurationMs: > 0, CooldownRemainingMs: > 0 } mf
        && mf.CooldownDurationMs - mf.CooldownRemainingMs <= ManafontEffectGraceMs;

    private static bool ComputeCanUseManafont(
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
            && BlackMagePolicy.Ready(frame, Manafont);
    }
}
