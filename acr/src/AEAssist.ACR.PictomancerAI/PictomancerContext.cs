using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Pictomancer;
using static AEAssist4.Jobs.Pictomancer.PictomancerActions;
using static AEAssist4.Jobs.Pictomancer.PictomancerJobFacts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>
/// 绘灵法师单帧栈上求值上下文（<c>readonly ref struct</c>）：聚合帧快照、画布量谱、
/// 目标与范围命中、时间轴窗口及爆发状态，供 GCD/oGCD 优先级链零分配读取。
/// </summary>
internal readonly ref struct PictomancerContext
{
    private PictomancerContext(
        ICombatFrame frame,
        IResolverContext? resolverContext,
        PictomancerPolicy policy,
        MotionStateTracker? motion,
        byte level,
        PictomancerGauge gauge,
        bool forecast,
        bool isPrecombat,
        bool isCountdown,
        bool precombatHasTarget,
        bool precombatTargetInCombat,
        bool hasTarget,
        EntitySnapshot target,
        ulong? nativeTarget,
        long nowMs,
        long fightRemainingMs,
        long nextDowntimeInMs,
        bool fightEnding,
        bool downtimeImminent,
        bool timelineBurstHold,
        bool downtimeBurstHold,
        ActionCatalogEntry? creatureMotif,
        bool weaponMissing,
        bool landscapeMissing,
        long starryLeft,
        long hammerLeft,
        bool moving,
        bool cannotHardcast,
        bool hasSwift,
        bool canPaint,
        long rawStarryCd,
        long starryCd,
        bool waitForAllyStarry,
        bool prepareLandscape,
        int hits,
        bool aoe,
        bool cleave2,
        bool saveBurst,
        DungeonPackMetrics pack,
        bool holdDungeonBurst,
        bool hasSubtracting,
        ActionCatalogEntry filler,
        bool isRainbowReady,
        bool isPrismReady,
        bool hasInverted,
        bool isCometReady,
        bool isHolyReady,
        ActionCatalogEntry? hammer,
        bool readyFiller,
        long raidBuffLeft,
        bool inHighBuff,
        bool isAccelerated,
        bool isFinishingSubtractive,
        bool reservePalette,
        bool reserveWeapon,
        bool hammerUrgent,
        bool raidBuffEnding,
        bool paletteCapping,
        bool fillerHammer,
        bool starryReady,
        bool spendBurst,
        ActionCatalogEntry? creatureMuse,
        ActionCatalogEntry portrait,
        bool hasPortrait,
        bool canPortrait,
        bool canMuse,
        bool spendMuse,
        bool overwritesPortrait,
        bool openingNeedsWing)
    {
        Frame = frame;
        ResolverContext = resolverContext;
        Policy = policy;
        Motion = motion;
        HasState = true;
        Level = level;
        Gauge = gauge;
        Forecast = forecast;
        IsPrecombat = isPrecombat;
        IsCountdown = isCountdown;
        PrecombatHasTarget = precombatHasTarget;
        PrecombatTargetInCombat = precombatTargetInCombat;
        HasTarget = hasTarget;
        Target = target;
        NativeTarget = nativeTarget;
        NowMs = nowMs;
        FightRemainingMs = fightRemainingMs;
        NextDowntimeInMs = nextDowntimeInMs;
        FightEnding = fightEnding;
        DowntimeImminent = downtimeImminent;
        TimelineBurstHold = timelineBurstHold;
        DowntimeBurstHold = downtimeBurstHold;
        CreatureMotif = creatureMotif;
        WeaponMissing = weaponMissing;
        LandscapeMissing = landscapeMissing;
        StarryLeft = starryLeft;
        HammerLeft = hammerLeft;
        Moving = moving;
        CannotHardcast = cannotHardcast;
        HasSwift = hasSwift;
        CanPaint = canPaint;
        RawStarryCd = rawStarryCd;
        StarryCd = starryCd;
        WaitForAllyStarry = waitForAllyStarry;
        PrepareLandscape = prepareLandscape;
        Hits = hits;
        Aoe = aoe;
        Cleave2 = cleave2;
        SaveBurst = saveBurst;
        Pack = pack;
        HoldDungeonBurst = holdDungeonBurst;
        HasSubtracting = hasSubtracting;
        Filler = filler;
        IsRainbowReady = isRainbowReady;
        IsPrismReady = isPrismReady;
        HasInverted = hasInverted;
        IsCometReady = isCometReady;
        IsHolyReady = isHolyReady;
        Hammer = hammer;
        ReadyFiller = readyFiller;
        RaidBuffLeft = raidBuffLeft;
        InHighBuff = inHighBuff;
        IsAccelerated = isAccelerated;
        IsFinishingSubtractive = isFinishingSubtractive;
        ReservePalette = reservePalette;
        ReserveWeapon = reserveWeapon;
        HammerUrgent = hammerUrgent;
        RaidBuffEnding = raidBuffEnding;
        PaletteCapping = paletteCapping;
        FillerHammer = fillerHammer;
        StarryReady = starryReady;
        SpendBurst = spendBurst;
        CreatureMuse = creatureMuse;
        Portrait = portrait;
        HasPortrait = hasPortrait;
        CanPortrait = canPortrait;
        CanMuse = canMuse;
        SpendMuse = spendMuse;
        OverwritesPortrait = overwritesPortrait;
        OpeningNeedsWing = openingNeedsWing;
    }

    public ICombatFrame Frame { get; }
    public IResolverContext? ResolverContext { get; }
    public PictomancerPolicy Policy { get; }
    public MotionStateTracker? Motion { get; }
    public bool HasState { get; }
    public byte Level { get; }
    public PictomancerGauge Gauge { get; }
    public bool Forecast { get; }
    public bool IsPrecombat { get; }
    public bool IsCountdown { get; }
    public bool PrecombatHasTarget { get; }
    public bool PrecombatTargetInCombat { get; }
    public bool HasTarget { get; }
    public EntitySnapshot Target { get; }
    public ulong? NativeTarget { get; }
    public long NowMs { get; }
    public long FightRemainingMs { get; }
    public long NextDowntimeInMs { get; }
    public bool FightEnding { get; }
    public bool DowntimeImminent { get; }
    public bool TimelineBurstHold { get; }
    public bool DowntimeBurstHold { get; }
    public ActionCatalogEntry? CreatureMotif { get; }
    public bool WeaponMissing { get; }
    public bool LandscapeMissing { get; }
    public long StarryLeft { get; }
    public long HammerLeft { get; }
    public bool Moving { get; }
    public bool CannotHardcast { get; }
    public bool HasSwift { get; }
    public bool CanPaint { get; }
    public long RawStarryCd { get; }
    public long StarryCd { get; }
    public bool WaitForAllyStarry { get; }
    public bool PrepareLandscape { get; }
    public int Hits { get; }
    public bool Aoe { get; }
    public bool Cleave2 { get; }
    public bool SaveBurst { get; }
    public DungeonPackMetrics Pack { get; }
    public bool HoldDungeonBurst { get; }
    public bool HasSubtracting { get; }
    public ActionCatalogEntry Filler { get; }
    public bool IsRainbowReady { get; }
    public bool IsPrismReady { get; }
    public bool HasInverted { get; }
    public bool IsCometReady { get; }
    public bool IsHolyReady { get; }
    public ActionCatalogEntry? Hammer { get; }
    public bool ReadyFiller { get; }
    public long RaidBuffLeft { get; }
    public bool InHighBuff { get; }
    public bool IsAccelerated { get; }
    public bool IsFinishingSubtractive { get; }
    public bool ReservePalette { get; }
    public bool ReserveWeapon { get; }
    public bool HammerUrgent { get; }
    public bool RaidBuffEnding { get; }
    public bool PaletteCapping { get; }
    public bool FillerHammer { get; }
    public bool StarryReady { get; }
    public bool SpendBurst { get; }
    public ActionCatalogEntry? CreatureMuse { get; }
    public ActionCatalogEntry Portrait { get; }
    public bool HasPortrait { get; }
    public bool CanPortrait { get; }
    public bool CanMuse { get; }
    public bool SpendMuse { get; }
    public bool OverwritesPortrait { get; }
    public bool OpeningNeedsWing { get; }

    /// <summary>构建用于 GCD 优先级评估的单帧上下文。</summary>
    public static PictomancerContext ForGcd(
        ICombatFrame frame,
        PictomancerPolicy policy,
        byte level,
        PictomancerGauge gauge,
        EntitySnapshot? aimedAt,
        int? circleHits,
        bool forecast,
        IResolverContext? context)
    {
        var moving = frame.Player.IsMoving == true;
        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var hasSwift = PictomancerPolicy.Remaining(frame, Swift) > 0;
        var canPaint = !cannotHardcast || hasSwift;
        var isPrecombat = frame.Encounter.InCombat != true && !frame.IsProactiveAttack;
        if (isPrecombat)
        {
            var isCountdown = TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown;
            EntitySnapshot preTarget = default;
            ulong? preNative = null;
            var preHasTarget = !isCountdown && PictomancerPolicy.TryAttackTarget(frame, null, out preTarget, out preNative);
            return new PictomancerContext(
                frame, context, policy, motion: null, level, gauge, forecast,
                isPrecombat: true, isCountdown,
                preHasTarget, preHasTarget && preTarget.InCombat == true,
                hasTarget: false, preTarget, preNative,
                nowMs: 0, fightRemainingMs: long.MaxValue, nextDowntimeInMs: long.MaxValue,
                fightEnding: false, downtimeImminent: false, timelineBurstHold: false, downtimeBurstHold: false,
                creatureMotif: null, weaponMissing: false, landscapeMissing: false,
                starryLeft: 0, hammerLeft: 0, moving, cannotHardcast, hasSwift, canPaint,
                rawStarryCd: 0, starryCd: 0, waitForAllyStarry: false, prepareLandscape: false,
                hits: 0, aoe: false, cleave2: false, saveBurst: true, default, holdDungeonBurst: false,
                hasSubtracting: false, filler: Red, isRainbowReady: false, isPrismReady: false,
                hasInverted: false, isCometReady: false, isHolyReady: false, hammer: null, readyFiller: false,
                raidBuffLeft: 0, inHighBuff: false, isAccelerated: false, isFinishingSubtractive: false,
                reservePalette: false, reserveWeapon: false, hammerUrgent: false,
                raidBuffEnding: false, paletteCapping: false, fillerHammer: false,
                starryReady: false, spendBurst: false, creatureMuse: null, portrait: Moogle,
                hasPortrait: false, canPortrait: false, canMuse: false, spendMuse: false,
                overwritesPortrait: false, openingNeedsWing: false);
        }

        policy.RefreshTimeline();
        var nowMs = policy.TimelineNowMs(frame);
        var fightRemainingMs = policy.Timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = policy.Timeline.NextDowntimeInMs(nowMs);

        var creatureMotif = PictomancerPolicy.CreatureMotif(gauge, level);
        var weaponMissing = (gauge.CanvasFlags & PictomancerCanvasFlags.Weapon) == 0;
        var landscapeMissing = (gauge.CanvasFlags & PictomancerCanvasFlags.Landscape) == 0;
        var starryLeft = PictomancerPolicy.Remaining(frame, Starry);
        var hammerLeft = PictomancerPolicy.Remaining(frame, PictomancerJobFacts.Hammer);
        var rawStarryCd = PictomancerPolicy.StarryCooldown(frame);
        var starryCd = policy.EffectiveStarryCooldown(rawStarryCd, nowMs, fightRemainingMs);

        if (!PictomancerPolicy.TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            return new PictomancerContext(
                frame, context, policy, motion: null, level, gauge, forecast,
                isPrecombat: false, isCountdown: false,
                precombatHasTarget: false, precombatTargetInCombat: false,
                hasTarget: false, default, null,
                nowMs, fightRemainingMs, nextDowntimeInMs,
                fightEnding: false, downtimeImminent: false, timelineBurstHold: false, downtimeBurstHold: false,
                creatureMotif, weaponMissing, landscapeMissing,
                starryLeft, hammerLeft, moving, cannotHardcast, hasSwift, canPaint,
                rawStarryCd, starryCd, waitForAllyStarry: false, prepareLandscape: false,
                hits: 0, aoe: false, cleave2: false, saveBurst: true, default, holdDungeonBurst: false,
                hasSubtracting: false, filler: Red, isRainbowReady: false, isPrismReady: false,
                hasInverted: false, isCometReady: false, isHolyReady: false, hammer: null, readyFiller: false,
                raidBuffLeft: 0, inHighBuff: false, isAccelerated: false, isFinishingSubtractive: false,
                reservePalette: false, reserveWeapon: false, hammerUrgent: false,
                raidBuffEnding: false, paletteCapping: false, fillerHammer: false,
                starryReady: false, spendBurst: false, creatureMuse: null, portrait: Moogle,
                hasPortrait: false, canPortrait: false, canMuse: false, spendMuse: false,
                overwritesPortrait: false, openingNeedsWing: false);
        }

        var waitForAllyStarry = !frame.BurstDisabled && PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, Starry, starryCd);
        var fightEnding = fightRemainingMs <= PictomancerPolicy.FightEndDumpMs;
        var prepareLandscape = !frame.BurstDisabled && landscapeMissing && starryLeft == 0
            && !fightEnding && fightRemainingMs >= 14_000 && rawStarryCd + MotifRecastMs <= fightRemainingMs
            && starryCd <= PictomancerPolicy.WeaponReserveMs && PictomancerPolicy.Ready(frame, StarrySkyMotif, forecast: forecast);
        var hits = PictomancerPolicy.CircleHits(frame, target, circleHits);
        var aoe = hits >= 3;
        var cleave2 = hits >= 2;
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, PictomancerSettings.DungeonSaveBurst, true);
        var pack = policy.MeasurePack(frame, in target);
        var holdDungeonBurst = pack.IsDungeonTrash && saveBurst && !pack.HasHealthyPack();
        var hasSubtracting = PictomancerPolicy.HasStatus(frame, Subtractive);
        var filler = PictomancerPolicy.Color(frame, level, aoe, hasSubtracting);
        var isRainbowReady = PictomancerPolicy.Remaining(frame, RainbowReady) > 0 && PictomancerPolicy.Ready(frame, Rainbow, native, forecast);
        var isPrismReady = PictomancerPolicy.Remaining(frame, PrismReady) > 0 && PictomancerPolicy.Ready(frame, Prism, native, forecast);
        var hasInverted = PictomancerPolicy.HasStatus(frame, Monochrome);
        var isCometReady = gauge.Paint > 0 && hasInverted && PictomancerPolicy.Ready(frame, Comet, native, forecast);
        var isHolyReady = gauge.Paint > 0 && !hasInverted && PictomancerPolicy.Ready(frame, Holy, native, forecast);
        var hammer = PictomancerPolicy.HammerSpell(frame, level, hammerLeft, native, forecast);
        var readyFiller = PictomancerPolicy.Ready(frame, filler, native, forecast) && (!cannotHardcast || hasSwift);
        var raidBuffLeft = policy.GetRaidBuffRemainingMs(frame, target.ObjectId);
        var inHighBuff = raidBuffLeft > 0;
        var isAccelerated = starryLeft > 0 && PictomancerPolicy.HasStatus(frame, Inspiration) && PictomancerPolicy.HasStatus(frame, Hyperphantasia);
        var isFinishingSubtractive = filler == Magenta || filler == AreaMagenta;
        var reservePalette = !frame.BurstDisabled && !fightEnding && starryCd <= PictomancerPolicy.PaletteReserveMs;
        var reserveWeapon = !frame.BurstDisabled && !fightEnding && starryCd <= PictomancerPolicy.WeaponReserveMs;
        var hammerUrgent = hammerLeft <= (level >= HammerComboLevel ? 3 : 1) * NormalRecastMs + 600;
        var raidBuffEnding = raidBuffLeft is > 0 and <= 2_800;
        var paletteCapping = !hasSubtracting && hasInverted && gauge.Palette >= PaletteCap - PaletteGain;
        var fillerHammer = level >= HammerComboLevel && starryCd > 30_000 && PictomancerPolicy.WillCap(frame, HammerMuse, starryCd);

        return new PictomancerContext(
            frame, context, policy, motion: null, level, gauge, forecast,
            isPrecombat: false, isCountdown: false,
            precombatHasTarget: false, precombatTargetInCombat: false,
            hasTarget: true, target, native,
            nowMs, fightRemainingMs, nextDowntimeInMs,
            fightEnding, downtimeImminent: false, timelineBurstHold: false, downtimeBurstHold: false,
            creatureMotif, weaponMissing, landscapeMissing,
            starryLeft, hammerLeft, moving, cannotHardcast, hasSwift, canPaint,
            rawStarryCd, starryCd, waitForAllyStarry, prepareLandscape,
            hits, aoe, cleave2, saveBurst, pack, holdDungeonBurst,
            hasSubtracting, filler, isRainbowReady, isPrismReady,
            hasInverted, isCometReady, isHolyReady, hammer, readyFiller,
            raidBuffLeft, inHighBuff, isAccelerated, isFinishingSubtractive,
            reservePalette, reserveWeapon, hammerUrgent,
            raidBuffEnding, paletteCapping, fillerHammer,
            starryReady: false, spendBurst: false, creatureMuse: null, portrait: Moogle,
            hasPortrait: false, canPortrait: false, canMuse: false, spendMuse: false,
            overwritesPortrait: false, openingNeedsWing: false);
    }

    /// <summary>构建用于 oGCD 优先级评估的单帧上下文。</summary>
    public static PictomancerContext ForOgcd(
        ICombatFrame frame,
        PictomancerPolicy policy,
        MotionStateTracker? motion,
        byte level,
        PictomancerGauge gauge,
        EntitySnapshot target,
        ulong? native,
        int? circleHits,
        IResolverContext? context)
    {
        policy.RefreshTimeline();
        var nowMs = policy.TimelineNowMs(frame);
        var fightRemainingMs = policy.Timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = policy.Timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= PictomancerPolicy.FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= PictomancerPolicy.DowntimeDumpMs;
        var timelineBurstHold = policy.IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var downtimeBurstHold = nextDowntimeInMs is > 0 and <= 10_000;
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, PictomancerSettings.DungeonSaveBurst, true);
        var pack = policy.MeasurePack(frame, in target);
        var isDungeonTrash = pack.IsDungeonTrash && saveBurst;
        var holdDungeonBurst = isDungeonTrash && !pack.HasHealthyPack();

        var starryLeft = PictomancerPolicy.Remaining(frame, Starry);
        var rawStarryCd = PictomancerPolicy.StarryCooldown(frame);
        var starryCd = policy.EffectiveStarryCooldown(rawStarryCd, nowMs, fightRemainingMs);
        var starryReady = !frame.BurstDisabled && PictomancerPolicy.Ready(frame, StarryMuse);
        var waitForAllyStarry = !frame.BurstDisabled
            && PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, Starry, starryReady ? 0 : rawStarryCd);
        var raidBuffLeft = policy.GetRaidBuffRemainingMs(frame, target.ObjectId);
        var inHighBuff = raidBuffLeft > 0;
        // 避让期间照常打能独立使用的爆发动作，自身星空状态仍单独判定。
        var spendBurst = starryLeft > 0 || waitForAllyStarry || fightEnding;
        var opening = PictomancerPolicy.IsOpening(frame);
        var creatureMuse = PictomancerPolicy.CreatureMuse(gauge.CanvasFlags);
        var portrait = (gauge.CreatureFlags & PictomancerCreatureFlags.MadeenPortrait) != 0 ? Madeen : Moogle;
        var hasPortrait = (gauge.CreatureFlags & PortraitMask) != 0;
        var canPortrait = hasPortrait && PictomancerPolicy.Ready(frame, portrait, native);
        var canMuse = creatureMuse is { } muse && PictomancerPolicy.Ready(frame, muse, native);
        var creatureCharges = creatureMuse is { } preparedInfo ? FrameQuery.Action(frame, preparedInfo.Key) : null;
        var dungeonCreatureReady = !isDungeonTrash
            || starryLeft > 0
            || (creatureCharges?.MaximumCharges ?? 1) < 2
            || (creatureMuse is { } preparedForCap && PictomancerPolicy.WillCap(frame, preparedForCap, 12_000));
        var spendMuse = canMuse && !holdDungeonBurst && dungeonCreatureReady && creatureMuse is { } prepared
            && (spendBurst || opening && prepared == PomMuse || frame.BurstDisabled
                || starryCd > PictomancerPolicy.CreatureReserveMs || PictomancerPolicy.WillCap(frame, prepared, starryCd + MotifRecastMs)
                || (downtimeImminent && PictomancerPolicy.WillCap(frame, prepared, 18_000))
                || (inHighBuff && starryCd > 8_000));
        var overwritesPortrait = hasPortrait && (creatureMuse == WingMuse || creatureMuse == MawMuse);
        var openingNeedsWing = !frame.AoeDisabled && opening && level >= RainbowLevel && rawStarryCd == 0
            && (creatureMuse == PomMuse || PictomancerPolicy.CreatureMotif(gauge, level) == WingMotif);

        var hits = PictomancerPolicy.CircleHits(frame, target, circleHits);
        var aoe = hits >= 3;
        var hammerLeft = PictomancerPolicy.Remaining(frame, PictomancerJobFacts.Hammer);
        var moving = frame.Player.IsMoving == true;
        var hasSubtracting = PictomancerPolicy.HasStatus(frame, Subtractive);
        var hasInverted = PictomancerPolicy.HasStatus(frame, Monochrome);

        return new PictomancerContext(
            frame, context, policy, motion, level, gauge, forecast: false,
            isPrecombat: false, isCountdown: false,
            precombatHasTarget: false, precombatTargetInCombat: false,
            hasTarget: true, target, native,
            nowMs, fightRemainingMs, nextDowntimeInMs,
            fightEnding, downtimeImminent, timelineBurstHold, downtimeBurstHold,
            creatureMotif: null, weaponMissing: false, landscapeMissing: false,
            starryLeft, hammerLeft, moving, cannotHardcast: false, hasSwift: false, canPaint: false,
            rawStarryCd, starryCd, waitForAllyStarry, prepareLandscape: false,
            hits, aoe, cleave2: hits >= 2, saveBurst, pack, holdDungeonBurst,
            hasSubtracting, filler: Red, isRainbowReady: false, isPrismReady: false,
            hasInverted, isCometReady: false, isHolyReady: false, hammer: null, readyFiller: false,
            raidBuffLeft, inHighBuff, isAccelerated: false, isFinishingSubtractive: false,
            reservePalette: false, reserveWeapon: false, hammerUrgent: false,
            raidBuffEnding: false, paletteCapping: false, fillerHammer: false,
            starryReady, spendBurst, creatureMuse, portrait,
            hasPortrait, canPortrait, canMuse, spendMuse,
            overwritesPortrait, openingNeedsWing);
    }

    private static PictomancerCreatureFlags PortraitMask => PictomancerJobFacts.Portrait;
}
