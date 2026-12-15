using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Paladin;
using static AEAssist4.Jobs.Paladin.PaladinActions;
using static AEAssist4.Jobs.Paladin.PaladinJobFacts;

namespace AEAssist.ACR.PaladinAI;

/// <summary>按游戏连击、实际范围命中数、战逃/安魂窗与时间轴状态选择骑士动作（纯优先级链，单帧缓存怪群与近战目标统计）。</summary>
internal sealed class PaladinPolicy
{
    private const long NeverMs = long.MinValue;
    private const long ProcMarginMs = 250;
    private const long ShieldLobLeadMs = 500;
    private const long HolySpiritLeadMs = 1_500;
    private const long FightOrFlightHoldWindowMs = 2_000;

    private long _nearbySampledAtMs = NeverMs;
    private ulong _nearbyRuntimeSessionId;
    private long _nearbySamplerGeneration;
    private bool _nearbyAoeDisabled;
    private System.Numerics.Vector3? _nearbyPlayerPosition;
    private ReadOnlyMemory<EntitySnapshot> _nearbyEntities;
    private int _nearbyHits;

    private long _packSampledAtMs = NeverMs;
    private ulong _packRuntimeSessionId;
    private long _packSamplerGeneration;
    private ulong _packTargetObjectId;
    private uint? _packTargetCurrentHp;
    private uint? _packTargetMaxHp;
    private bool? _packTargetIsBoss;
    private bool? _packTargetIsDummy;
    private bool? _packIsDungeon;
    private bool? _packInBossBattle;
    private ReadOnlyMemory<EntitySnapshot> _packEntities;
    private DungeonPackMetrics _packMetrics;

    public void Reset()
    {
        _nearbySampledAtMs = NeverMs;
        _nearbyEntities = default;
        _nearbyHits = 0;
        _packSampledAtMs = NeverMs;
        _packTargetObjectId = 0;
        _packEntities = default;
        _packMetrics = default;
    }

    private static readonly PriorityRule<PaladinGcdContext>[] GcdRules =
    [
        new("pld.gcd.countdown-pull", GcdCountdownPull),
        new("pld.gcd.auto-clemency", GcdAutoClemency),
        new("pld.gcd.requiescat-urgent", GcdRequiescatUrgent),
        new("pld.gcd.expiring-procs", GcdExpiringProcs),
        new("pld.gcd.blade-combo", GcdBladeCombo),
        new("pld.gcd.dump-window", GcdDumpWindow),
        new("pld.gcd.burst-spenders", GcdBurstSpenders),
        new("pld.gcd.filler-spenders", GcdFillerSpenders),
        new("pld.gcd.combo", GcdCombo),
        new("pld.gcd.ranged-fallback", GcdRangedFallback),
    ];

    private static readonly PriorityRule<PaladinOgcdContext>[] OgcdRules =
    [
        new("pld.ogcd.defense-personal", OgcdDefensePersonal),
        new("pld.ogcd.defense-ally", OgcdDefenseAlly),
        new("pld.ogcd.trash-mitigation", OgcdTrashMitigation),
        new("pld.ogcd.interrupt", OgcdInterrupt),
        new("pld.ogcd.enmity", OgcdEnmity),
        new("pld.ogcd.blade-of-honor", OgcdBladeOfHonor),
        new("pld.ogcd.fight-or-flight", OgcdFightOrFlight),
        new("pld.ogcd.imperator", OgcdImperator),
        new("pld.ogcd.potion", OgcdPotion),
        new("pld.ogcd.expiacion", OgcdExpiacion),
        new("pld.ogcd.circle-of-scorn", OgcdCircleOfScorn),
        new("pld.ogcd.intervene", OgcdIntervene),
    ];

    public ResolverResult Gcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null) =>
        Gcd(frame, context, timeline, out _, motion);

    public ResolverResult Gcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline,
        out string? matchedRuleId,
        MotionStateTracker? motion = null)
    {
        _ = motion;
        if (!TryLevel(frame, out var level))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        if (ChannelGuard.HoldIfChanneling(frame, PassageOfArmsStatus) is { } channelHold)
        {
            matchedRuleId = "pld.gcd.channel-guard";
            return channelHold;
        }

        var target = AttackTarget(frame) ?? PaladinEnmity.OwnedTarget(frame, context);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var req = FrameQuery.Status(frame, frame.Player.ObjectId, RequiescatStatus);
        var reqStacks = req is { RemainingMs: null or > 0 } ? req.Value.Stacks ?? 1 : 0;
        var fofRemainingMs = Remaining(frame, FightOrFlightStatus);
        var inOwnBurst = fofRemainingMs > 0
            || reqStacks > 0
            || HasStatus(frame, ConfiteorReadyStatus)
            || HasStatus(frame, BladeOfHonorReadyStatus)
            || FrameQuery.RecentlyUsedAction(frame, FightOrFlight.Key, 20_000);
        var raid = PaladinPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);
        var hits = GetNearbyTargets(frame);

        var ctx = new PaladinGcdContext(
            frame,
            context,
            level,
            target,
            target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default,
            distance,
            distance is <= MeleeRange,
            distance is <= RangedReach,
            distance is <= SpellRange,
            hits,
            gcdMs,
            fightRemainingMs,
            downtimeInMs,
            fightRemainingMs <= 3 * gcdMs,
            downtimeInMs <= 2 * gcdMs,
            fofRemainingMs,
            req?.RemainingMs ?? 0,
            reqStacks,
            inOwnBurst,
            raid);

        return PriorityChain.Evaluate<PaladinGcdContext>(GcdRules, in ctx, out matchedRuleId);
    }

    public ResolverResult Ogcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null) =>
        Ogcd(frame, context, timeline, out _, motion);

    public ResolverResult Ogcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline,
        out string? matchedRuleId,
        MotionStateTracker? motion = null)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        if (ChannelGuard.HoldIfChanneling(frame, PassageOfArmsStatus) is { } channelHold)
        {
            matchedRuleId = "pld.ogcd.channel-guard";
            return channelHold;
        }

        var target = AttackTarget(frame) ?? PaladinEnmity.OwnedTarget(frame, context);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var melee = CanReach(frame, FastBlade, target, withinMeleeRange);
        var hits = GetNearbyTargets(frame);
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var fofRemainingMs = Remaining(frame, FightOrFlightStatus);
        var reqStacks = FrameQuery.Status(frame, frame.Player.ObjectId, RequiescatStatus) is { RemainingMs: null or > 0 } rel
            ? rel.Stacks ?? 1 : 0;
        var inOwnBurst = fofRemainingMs > 0
            || reqStacks > 0
            || HasStatus(frame, ConfiteorReadyStatus)
            || HasStatus(frame, BladeOfHonorReadyStatus)
            || FrameQuery.RecentlyUsedAction(frame, FightOrFlight.Key, 20_000);
        var raid = PaladinPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);
        var isSettled = motion?.IsSettled(frame, 1_000) ?? (frame.Player.IsMoving != true);
        var pack = GetPackMetrics(frame, target);
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, PaladinSettings.DungeonSaveBurst, true)
            && pack.IsDyingPack();

        var ctx = new PaladinOgcdContext(
            frame,
            context,
            level,
            target,
            target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default,
            distance,
            withinMeleeRange,
            melee,
            melee || hits > 0,
            hits,
            gcdMs,
            fightRemainingMs <= 3 * gcdMs,
            downtimeInMs <= 2 * gcdMs,
            fofRemainingMs,
            reqStacks,
            raid,
            isSettled,
            holdBurstForDyingTrash);

        return PriorityChain.Evaluate<PaladinOgcdContext>(OgcdRules, in ctx, out matchedRuleId);
    }

    private static ResolverResult GcdCountdownPull(in PaladinGcdContext ctx)
    {
        if (ctx.Frame.ExecutionWindow.PrePullOpenMs is not (> 0 and { } countdown))
            return ResolverResult.NoDecision;

        if (ctx.Target is not ({ IsBoss: true } or { IsDummy: true })
            || !SettingQuery.ReadBoolOrDefault(ctx.Context, PaladinSettings.CountdownPull, false))
            return ResolverResult.StopLane;

        if (ctx.Level >= HolySpiritLevel
            && !FrameQuery.CannotHardcast(ctx.Frame)
            && countdown <= HolySpiritLeadMs
            && ReadyOnTarget(ctx.Frame, HolySpirit, ctx.Target, ctx.WithinSpellRange))
            return IntentBuild.Gcd(HolySpirit.Key, ctx.Hostile, prePull: true);

        if (countdown <= ShieldLobLeadMs
            && ReadyOnTarget(ctx.Frame, ShieldLob, ctx.Target, ctx.WithinRangedReach))
            return IntentBuild.Gcd(ShieldLob.Key, ctx.Hostile, prePull: true);

        return ResolverResult.StopLane;
    }

    private static ResolverResult GcdAutoClemency(in PaladinGcdContext ctx)
    {
        if (!SettingQuery.ReadBoolOrDefault(ctx.Context, PaladinSettings.AutoClemency, false)
            || FrameQuery.CannotHardcast(ctx.Frame)
            || ctx.Level < ClemencyLevel
            || ctx.Frame.Player.CurrentMp is not >= 2_000
            || FrameQuery.HpPercent(ctx.Frame.Player) is not { } hp
            || (hp > 30 && (hp > 50 || !AllPartyHealersDead(ctx.Frame)))
            || ctx.Frame.Player.ObjectId == 0
            || !Ready(ctx.Frame, Clemency)
            || !TargetQuery.CanReach(ctx.Frame, Clemency.Key, ctx.Frame.Player.ObjectId, withinGeometryRange: true))
        {
            return ResolverResult.NoDecision;
        }

        return IntentBuild.Gcd(Clemency.Key, ActionTarget.Self);
    }

    private static ResolverResult GcdRequiescatUrgent(in PaladinGcdContext ctx)
    {
        if (ctx.RequiescatStacks <= 0 || ctx.RequiescatRemainingMs > ctx.RequiescatStacks * ctx.GcdMs + ProcMarginMs)
            return ResolverResult.NoDecision;

        return TryPickBladeCombo(in ctx, out var blade)
            ? blade
            : TryPickRequiescatSpell(in ctx, out var spell)
                ? spell
                : ResolverResult.NoDecision;
    }

    private static ResolverResult GcdExpiringProcs(in PaladinGcdContext ctx)
    {
        var urgentThreshold = ctx.GcdMs + ProcMarginMs;

        if (HasStatus(ctx.Frame, GoringBladeReadyStatus)
            && Remaining(ctx.Frame, GoringBladeReadyStatus) <= urgentThreshold
            && ReadyOnTarget(ctx.Frame, GoringBlade, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(GoringBlade.Key, ctx.Hostile);

        if (HasStatus(ctx.Frame, DivineMightStatus)
            && Remaining(ctx.Frame, DivineMightStatus) <= urgentThreshold
            && TryPickDivineMightSpell(in ctx, out var dm))
            return dm;

        if (HasStatus(ctx.Frame, SepulchreReadyStatus)
            && Remaining(ctx.Frame, SepulchreReadyStatus) <= urgentThreshold
            && ReadyOnTarget(ctx.Frame, Sepulchre, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(Sepulchre.Key, ctx.Hostile);

        if (HasStatus(ctx.Frame, SupplicationReadyStatus)
            && Remaining(ctx.Frame, SupplicationReadyStatus) <= urgentThreshold
            && ReadyOnTarget(ctx.Frame, Supplication, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(Supplication.Key, ctx.Hostile);

        if (HasStatus(ctx.Frame, AtonementReadyStatus)
            && Remaining(ctx.Frame, AtonementReadyStatus) <= urgentThreshold
            && ReadyOnTarget(ctx.Frame, Atonement, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(Atonement.Key, ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdBladeCombo(in PaladinGcdContext ctx) =>
        TryPickBladeCombo(in ctx, out var result) ? result : ResolverResult.NoDecision;

    private static ResolverResult GcdDumpWindow(in PaladinGcdContext ctx)
    {
        var dumpAny = ctx.DumpBeforeFightEnd;
        var dumpDowntime = ctx.DowntimeSoon;
        if (!dumpAny && !dumpDowntime)
            return ResolverResult.NoDecision;

        if (HasStatus(ctx.Frame, GoringBladeReadyStatus)
            && (dumpAny || Remaining(ctx.Frame, GoringBladeReadyStatus) <= 18_000)
            && ReadyOnTarget(ctx.Frame, GoringBlade, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(GoringBlade.Key, ctx.Hostile);

        if (ctx.RequiescatStacks > 0
            && (dumpAny || ctx.RequiescatRemainingMs <= 18_000)
            && TryPickRequiescatSpell(in ctx, out var reqSpell))
            return reqSpell;

        if (HasStatus(ctx.Frame, SepulchreReadyStatus)
            && (dumpAny || Remaining(ctx.Frame, SepulchreReadyStatus) <= 18_000)
            && ReadyOnTarget(ctx.Frame, Sepulchre, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(Sepulchre.Key, ctx.Hostile);

        if (HasStatus(ctx.Frame, DivineMightStatus)
            && (dumpAny || Remaining(ctx.Frame, DivineMightStatus) <= 18_000)
            && TryPickDivineMightSpell(in ctx, out var dm))
            return dm;

        if (HasStatus(ctx.Frame, SupplicationReadyStatus)
            && (dumpAny || Remaining(ctx.Frame, SupplicationReadyStatus) <= 18_000)
            && ReadyOnTarget(ctx.Frame, Supplication, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(Supplication.Key, ctx.Hostile);

        if (HasStatus(ctx.Frame, AtonementReadyStatus)
            && (dumpAny || Remaining(ctx.Frame, AtonementReadyStatus) <= 18_000)
            && ReadyOnTarget(ctx.Frame, Atonement, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(Atonement.Key, ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdBurstSpenders(in PaladinGcdContext ctx)
    {
        if (ctx.FightOrFlightRemainingMs <= 0 && ctx.Raid.RemainingMs <= ProcMarginMs)
            return ResolverResult.NoDecision;

        if (HasStatus(ctx.Frame, GoringBladeReadyStatus)
            && ReadyOnTarget(ctx.Frame, GoringBlade, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(GoringBlade.Key, ctx.Hostile);

        // 神圣魔法效果提高与安魂祈祷并存时游戏优先耗前者；若仍在安魂期且无悔罪连击，先清掉神圣魔法效果提高或直接打安魂圣灵/圣环。
        if (ctx.RequiescatStacks > 0 && TryPickRequiescatSpell(in ctx, out var reqSpell))
            return reqSpell;

        // 94 级起葬送剑高于强化圣灵。能在战逃内接完且神圣魔法效果提高不会过期时，先推进赎罪连。
        var stepsToSepulchre = HasStatus(ctx.Frame, SepulchreReadyStatus) ? 0
            : HasStatus(ctx.Frame, SupplicationReadyStatus) ? 1 : 2;
        var next = stepsToSepulchre switch { 0 => Sepulchre, 1 => Supplication, _ => Atonement };
        var chainReady = (stepsToSepulchre < 2 || HasStatus(ctx.Frame, AtonementReadyStatus))
            && ReadyOnTarget(ctx.Frame, next, ctx.Target, ctx.WithinMeleeRange);
        var burstRemainingMs = ctx.FightOrFlightRemainingMs > 0 ? ctx.FightOrFlightRemainingMs : ctx.Raid.RemainingMs;
        var prioritizeChain = chainReady && ctx.Hits < 3
            && PaladinActionTable.SepulchrePotency(ctx.Level) > PaladinActionTable.HolySpiritDivineMightPotency(ctx.Level)
            && burstRemainingMs > stepsToSepulchre * ctx.GcdMs + ProcMarginMs
            && Remaining(ctx.Frame, DivineMightStatus) > (stepsToSepulchre + 1) * ctx.GcdMs + ProcMarginMs;
        if (!prioritizeChain && HasStatus(ctx.Frame, DivineMightStatus) && TryPickDivineMightSpell(in ctx, out var dm))
            return dm;

        return chainReady ? IntentBuild.Gcd(next.Key, ctx.Hostile) : ResolverResult.NoDecision;
    }

    private static ResolverResult GcdFillerSpenders(in PaladinGcdContext ctx)
    {
        if (ctx.RequiescatStacks > 0 && TryPickRequiescatSpell(in ctx, out var reqSpell))
            return reqSpell;

        var combo = ActiveCombo(ctx.Frame);
        var nextFinishesSingleCombo = combo == RiotBlade.CanonicalId && ctx.Level >= DivineMagicMasteryLevel;
        var nextFinishesAreaCombo = combo == TotalEclipse.CanonicalId && ctx.Level >= HolyCircleLevel && ctx.Hits > 0 && Ready(ctx.Frame, Prominence);
        var aboutToOverwrite = nextFinishesSingleCombo || nextFinishesAreaCombo;

        // 战逃反应即将就绪时，只要不覆盖王权剑/日珥斩赋予的新预备，就把高威力葬送剑与神圣魔法效果提高留进战逃。
        var fofSoon = !ctx.Frame.BurstDisabled && FrameQuery.ActionReadySoon(ctx.Frame, FightOrFlight.Key, 2 * ctx.GcdMs);
        var raidSoon = ctx.Raid.ExpectedSoon(ctx.GcdMs);
        var holdHighProcForBurst = !aboutToOverwrite && (fofSoon || raidSoon);

        if (HasStatus(ctx.Frame, GoringBladeReadyStatus)
            && (!holdHighProcForBurst || !CanCarryPastBurst(ctx.Frame, GoringBladeReadyStatus, ctx.GcdMs))
            && ReadyOnTarget(ctx.Frame, GoringBlade, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(GoringBlade.Key, ctx.Hostile);

        if (HasStatus(ctx.Frame, SepulchreReadyStatus)
            && (!holdHighProcForBurst || !CanCarryPastBurst(ctx.Frame, SepulchreReadyStatus, ctx.GcdMs))
            && ReadyOnTarget(ctx.Frame, Sepulchre, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(Sepulchre.Key, ctx.Hostile);

        if (HasStatus(ctx.Frame, DivineMightStatus)
            && (!holdHighProcForBurst || !CanCarryPastBurst(ctx.Frame, DivineMightStatus, ctx.GcdMs))
            && TryPickDivineMightSpell(in ctx, out var dm))
            return dm;

        if (HasStatus(ctx.Frame, SupplicationReadyStatus)
            && (!aboutToOverwrite || HasStatus(ctx.Frame, AtonementReadyStatus) || nextFinishesSingleCombo)
            && ReadyOnTarget(ctx.Frame, Supplication, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(Supplication.Key, ctx.Hostile);

        if (HasStatus(ctx.Frame, AtonementReadyStatus)
            && ReadyOnTarget(ctx.Frame, Atonement, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Gcd(Atonement.Key, ctx.Hostile);

        // 下一步王权剑/日珥斩将刷新预备且仍有未打掉的远程神圣魔法效果提高时，先打掉防覆盖。
        if (aboutToOverwrite && HasStatus(ctx.Frame, DivineMightStatus) && TryPickDivineMightSpell(in ctx, out var antiOverwriteDm))
            return antiOverwriteDm;

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdCombo(in PaladinGcdContext ctx)
    {
        var combo = ActiveCombo(ctx.Frame);
        if (ctx.Hits > 0 && combo == TotalEclipse.CanonicalId && Ready(ctx.Frame, Prominence))
            return WeaponSkill(Prominence, ctx.Hostile);

        if (ShouldUseAreaCombo(in ctx) && Ready(ctx.Frame, TotalEclipse))
            return WeaponSkill(TotalEclipse, ctx.Hostile);

        if (combo == RiotBlade.CanonicalId && ReadyOnTarget(ctx.Frame, RageOfHalone, ctx.Target, ctx.WithinMeleeRange))
            return WeaponSkill(RageOfHalone, ctx.Hostile);

        if (combo == FastBlade.CanonicalId && ReadyOnTarget(ctx.Frame, RiotBlade, ctx.Target, ctx.WithinMeleeRange))
            return WeaponSkill(RiotBlade, ctx.Hostile);

        return ReadyOnTarget(ctx.Frame, FastBlade, ctx.Target, ctx.WithinMeleeRange)
            ? WeaponSkill(FastBlade, ctx.Hostile)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult GcdRangedFallback(in PaladinGcdContext ctx)
    {
        if (HasStatus(ctx.Frame, DivineMightStatus) && TryPickDivineMightSpell(in ctx, out var dm))
            return dm;

        if (!FrameQuery.CannotHardcast(ctx.Frame) && ReadyOnTarget(ctx.Frame, HolySpirit, ctx.Target, ctx.WithinSpellRange))
            return IntentBuild.Gcd(HolySpirit.Key, ctx.Hostile);

        return ReadyOnTarget(ctx.Frame, ShieldLob, ctx.Target, ctx.WithinRangedReach)
            ? IntentBuild.Gcd(ShieldLob.Key, ctx.Hostile)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult OgcdDefensePersonal(in PaladinOgcdContext ctx) =>
        PaladinDefense.Personal(ctx.Frame) ?? ResolverResult.NoDecision;

    private static ResolverResult OgcdDefenseAlly(in PaladinOgcdContext ctx) =>
        PaladinDefense.AllyEmergency(ctx.Frame, ctx.Level) ?? ResolverResult.NoDecision;

    private static ResolverResult OgcdTrashMitigation(in PaladinOgcdContext ctx) =>
        PaladinDefense.TrashMitigation(ctx.Frame, ctx.IsSettled) ?? ResolverResult.NoDecision;

    private static ResolverResult OgcdInterrupt(in PaladinOgcdContext ctx) =>
        SettingQuery.ReadBoolOrDefault(ctx.Context, PaladinSettings.AutoInterrupt, true)
        && InterruptQuery.TryInterrupt(ctx.Frame, Interject, MeleeRange) is { } interrupt
            ? interrupt
            : ResolverResult.NoDecision;

    private static ResolverResult OgcdEnmity(in PaladinOgcdContext ctx) =>
        PaladinEnmity.Ogcd(ctx.Frame, ctx.Context) is { Outcome: ResolverOutcome.Execute } enmity
            ? enmity
            : ResolverResult.NoDecision;

    private static ResolverResult OgcdBladeOfHonor(in PaladinOgcdContext ctx)
    {
        if (!HasStatus(ctx.Frame, BladeOfHonorReadyStatus))
            return ResolverResult.NoDecision;

        return ReadyOnTarget(ctx.Frame, BladeOfHonor, ctx.Target, ctx.Distance is <= SpellRange)
            ? IntentBuild.Ogcd(BladeOfHonor.Key, target: ctx.Hostile)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult OgcdFightOrFlight(in PaladinOgcdContext ctx)
    {
        if (ctx.Frame.BurstDisabled || !ctx.HasUptime || ctx.DowntimeSoon || ctx.HoldBurstForDyingTrash || !Ready(ctx.Frame, FightOrFlight))
            return ResolverResult.NoDecision;

        // 起手放到第二拍暴乱剑后，使战逃反应完整覆盖悔罪四连、荣耀之剑与团辅窗口。
        var combo = ActiveCombo(ctx.Frame);
        var elapsed = ctx.Frame.Encounter.CombatElapsedMs;
        var openerSettled = combo == RiotBlade.CanonicalId
            || elapsed is null or >= FightOrFlightHoldWindowMs
            || ctx.Level < RiotBladeLevel
            || ctx.Hits >= 3
            || ctx.Raid.RemainingMs > 0
            || ctx.Raid.ExpectedInMs <= ctx.GcdMs;

        return openerSettled ? SelfOgcd(FightOrFlight) : ResolverResult.NoDecision;
    }

    private static ResolverResult OgcdImperator(in PaladinOgcdContext ctx)
    {
        if (ctx.Frame.BurstDisabled || ctx.DowntimeSoon || ctx.HoldBurstForDyingTrash)
            return ResolverResult.NoDecision;

        var fofSoon = FrameQuery.ActionReadySoon(ctx.Frame, FightOrFlight.Key, 10_000);
        if (ctx.FightOrFlightRemainingMs <= 0 && (fofSoon || Ready(ctx.Frame, FightOrFlight)))
            return ResolverResult.NoDecision;

        return ReadyOnTarget(ctx.Frame, Requiescat, ctx.Target, ctx.Level >= ImperatorLevel ? ctx.Distance is <= SpellRange : ctx.WithinMeleeRange)
            ? IntentBuild.Ogcd(Requiescat.Key, target: ctx.Hostile)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult OgcdPotion(in PaladinOgcdContext ctx)
    {
        if (ctx.Frame.BurstDisabled || !ctx.Melee || ctx.FightOrFlightRemainingMs <= 0
            || ctx.Target is not ({ IsBoss: true } or { IsDummy: true })
            || PaladinPartyBurst.Phase(ctx.Frame) is not <= 22_000
            || !SettingQuery.ReadBoolOrDefault(ctx.Context, PaladinSettings.Potion, false)
            || !FrameQuery.ActionReady(ctx.Frame, Potion.Key))
            return ResolverResult.NoDecision;

        return IntentBuild.Potion(Potion.Key);
    }

    private static ResolverResult OgcdExpiacion(in PaladinOgcdContext ctx)
    {
        if (!ctx.HasUptime || !ReadyOnTarget(ctx.Frame, SpiritsWithin, ctx.Target, ctx.WithinMeleeRange))
            return ResolverResult.NoDecision;

        if (!ShouldHoldForFightOrFlight(in ctx))
            return IntentBuild.Ogcd(SpiritsWithin.Key, target: ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult OgcdCircleOfScorn(in PaladinOgcdContext ctx)
    {
        if ((!ctx.Melee && ctx.Hits == 0) || !Ready(ctx.Frame, CircleOfScorn))
            return ResolverResult.NoDecision;

        if (!ShouldHoldForFightOrFlight(in ctx))
            return SelfOgcd(CircleOfScorn);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult OgcdIntervene(in PaladinOgcdContext ctx)
    {
        if (!ctx.Melee || !ReadyOnTarget(ctx.Frame, Intervene, ctx.Target, ctx.WithinMeleeRange))
            return ResolverResult.NoDecision;

        if (ctx.Frame.Player.IsMoving == true
            && SettingQuery.ReadBoolOrDefault(ctx.Context, PaladinSettings.HoldInterveneWhileMoving, true))
            return ResolverResult.NoDecision;

        var intervene = FrameQuery.Action(ctx.Frame, Intervene.Key);
        if (ctx.HoldBurstForDyingTrash)
        {
            return NearChargeCap(intervene, 2 * ctx.GcdMs)
                ? IntentBuild.Ogcd(Intervene.Key, target: ctx.Hostile)
                : ResolverResult.NoDecision;
        }

        var expectedSoon = !ctx.DumpBeforeFightEnd && (ctx.Raid.ExpectedSoon(ctx.GcdMs) || ShouldHoldForFightOrFlight(in ctx));
        if (ctx.FightOrFlightRemainingMs > 0
            || ctx.Raid.RemainingMs > ProcMarginMs
            || ctx.DumpBeforeFightEnd
            || (ctx.DowntimeSoon && NearChargeCap(intervene, 15_000))
            || (!expectedSoon && NearChargeCap(intervene, 2 * ctx.GcdMs)))
            return IntentBuild.Ogcd(Intervene.Key, target: ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static bool TryPickBladeCombo(in PaladinGcdContext ctx, out ResolverResult result)
    {
        if (ReadyOnTarget(ctx.Frame, BladeOfValor, ctx.Target, ctx.WithinSpellRange))
        {
            result = IntentBuild.Gcd(BladeOfValor.Key, ctx.Hostile);
            return true;
        }
        if (ReadyOnTarget(ctx.Frame, BladeOfTruth, ctx.Target, ctx.WithinSpellRange))
        {
            result = IntentBuild.Gcd(BladeOfTruth.Key, ctx.Hostile);
            return true;
        }
        if (ReadyOnTarget(ctx.Frame, BladeOfFaith, ctx.Target, ctx.WithinSpellRange))
        {
            result = IntentBuild.Gcd(BladeOfFaith.Key, ctx.Hostile);
            return true;
        }
        if (HasStatus(ctx.Frame, ConfiteorReadyStatus)
            && ReadyOnTarget(ctx.Frame, Confiteor, ctx.Target, ctx.WithinSpellRange))
        {
            result = IntentBuild.Gcd(Confiteor.Key, ctx.Hostile);
            return true;
        }

        result = ResolverResult.NoDecision;
        return false;
    }

    private static bool TryPickDivineMightSpell(in PaladinGcdContext ctx, out ResolverResult result)
    {
        if (ctx.Hits > 0
            && (ctx.Hits * PaladinActionTable.HolyCircleDivineMightPotency > PaladinActionTable.HolySpiritDivineMightPotency(ctx.Level) || !ctx.WithinMeleeRange && !ReadyOnTarget(ctx.Frame, HolySpirit, ctx.Target, ctx.WithinSpellRange))
            && Ready(ctx.Frame, HolyCircle))
        {
            result = IntentBuild.Gcd(HolyCircle.Key, ActionTarget.Self);
            return true;
        }

        if (ReadyOnTarget(ctx.Frame, HolySpirit, ctx.Target, ctx.WithinSpellRange))
        {
            result = IntentBuild.Gcd(HolySpirit.Key, ctx.Hostile);
            return true;
        }

        if (ctx.Hits > 0 && Ready(ctx.Frame, HolyCircle))
        {
            result = IntentBuild.Gcd(HolyCircle.Key, ActionTarget.Self);
            return true;
        }

        result = ResolverResult.NoDecision;
        return false;
    }

    private static bool TryPickRequiescatSpell(in PaladinGcdContext ctx, out ResolverResult result)
    {
        if (ctx.Hits > 0
            && ctx.Hits * PaladinActionTable.HolyCircleRequiescatPotency > PaladinActionTable.HolySpiritRequiescatPotency(ctx.Level)
            && Ready(ctx.Frame, HolyCircle))
        {
            result = IntentBuild.Gcd(HolyCircle.Key, ActionTarget.Self);
            return true;
        }

        if (ReadyOnTarget(ctx.Frame, HolySpirit, ctx.Target, ctx.WithinSpellRange))
        {
            result = IntentBuild.Gcd(HolySpirit.Key, ctx.Hostile);
            return true;
        }

        if (ctx.Hits > 0 && Ready(ctx.Frame, HolyCircle))
        {
            result = IntentBuild.Gcd(HolyCircle.Key, ActionTarget.Self);
            return true;
        }

        result = ResolverResult.NoDecision;
        return false;
    }

    private static bool ShouldUseAreaCombo(in PaladinGcdContext ctx)
    {
        if (ctx.Hits >= 3)
            return true;
        if (ctx.Hits != 2)
            return false;
        return ctx.Level < AtonementLevel || ctx.Target is { IsHostile: true, IsBoss: not true, IsDummy: not true };
    }

    private static bool ShouldHoldForFightOrFlight(in PaladinOgcdContext ctx) =>
        !ctx.DumpBeforeFightEnd
        && !ctx.Frame.BurstDisabled
        && !ctx.DowntimeSoon
        && ctx.FightOrFlightRemainingMs <= 0
        && FrameQuery.ActionReadySoon(ctx.Frame, FightOrFlight.Key, ctx.GcdMs);

    private static bool CanCarryPastBurst(ICombatFrame frame, uint statusId, long gcdMs) =>
        Remaining(frame, statusId) > 2 * gcdMs + ProcMarginMs;

    private static uint ActiveCombo(ICombatFrame frame) =>
        frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0u;

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2500;

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Paladin, 1, 100, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id);

    // 无敌对标志的当前目标必须由游戏逐技能确认；超出常规射程时仍查原生射程和视线。
    private static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        Ready(frame, action) && CanReach(frame, action, target, withinRange);

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange);

    private static bool AllPartyHealersDead(ICombatFrame frame)
    {
        var hasHealer = false;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.Role != JobRole.Healer
                && member.JobId is not (JobId.WhiteMage or JobId.Scholar or JobId.Astrologian or JobId.Sage))
            {
                continue;
            }

            hasHealer = true;
            if (member.IsDead != true && member.CurrentHp is not 0)
                return false;
        }

        return hasHealer;
    }

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId)?.RemainingMs ?? 0;

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

    private int GetNearbyTargets(ICombatFrame frame)
    {
        if (_nearbySampledAtMs == frame.Header.SampledAtMs
            && _nearbyRuntimeSessionId == frame.Header.RuntimeSessionId
            && _nearbySamplerGeneration == frame.Header.SamplerGeneration
            && _nearbyAoeDisabled == frame.AoeDisabled
            && _nearbyPlayerPosition == frame.Player.PositionYalms
            && _nearbyEntities.Equals(frame.Entities))
        {
            return _nearbyHits;
        }

        _nearbyHits = NearbyTargets(frame);
        _nearbySampledAtMs = frame.Header.SampledAtMs;
        _nearbyRuntimeSessionId = frame.Header.RuntimeSessionId;
        _nearbySamplerGeneration = frame.Header.SamplerGeneration;
        _nearbyAoeDisabled = frame.AoeDisabled;
        _nearbyPlayerPosition = frame.Player.PositionYalms;
        _nearbyEntities = frame.Entities;
        return _nearbyHits;
    }

    private DungeonPackMetrics GetPackMetrics(ICombatFrame frame, EntitySnapshot? target)
    {
        if (target is not { } targetEntity)
            return default;

        if (_packSampledAtMs == frame.Header.SampledAtMs
            && _packRuntimeSessionId == frame.Header.RuntimeSessionId
            && _packSamplerGeneration == frame.Header.SamplerGeneration
            && _packTargetObjectId == targetEntity.ObjectId
            && _packTargetCurrentHp == targetEntity.CurrentHp
            && _packTargetMaxHp == targetEntity.MaxHp
            && _packTargetIsBoss == targetEntity.IsBoss
            && _packTargetIsDummy == targetEntity.IsDummy
            && _packIsDungeon == frame.Encounter.IsDungeon
            && _packInBossBattle == frame.Encounter.InBossBattle
            && _packEntities.Equals(frame.Entities))
        {
            return _packMetrics;
        }

        _packMetrics = DungeonTrashQuery.Measure(frame, in targetEntity);
        _packSampledAtMs = frame.Header.SampledAtMs;
        _packRuntimeSessionId = frame.Header.RuntimeSessionId;
        _packSamplerGeneration = frame.Header.SamplerGeneration;
        _packTargetObjectId = targetEntity.ObjectId;
        _packTargetCurrentHp = targetEntity.CurrentHp;
        _packTargetMaxHp = targetEntity.MaxHp;
        _packTargetIsBoss = targetEntity.IsBoss;
        _packTargetIsDummy = targetEntity.IsDummy;
        _packIsDungeon = frame.Encounter.IsDungeon;
        _packInBossBattle = frame.Encounter.InBossBattle;
        _packEntities = frame.Entities;
        return _packMetrics;
    }

    private static int NearbyTargets(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return 0;

        var circle = new AoeCircle(position, CircleRadius);
        var hits = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (TargetQuery.CanBeHitByAoe(entity) && circle.Contains(entity))
                hits++;
        }

        return hits;
    }

    private readonly ref struct PaladinGcdContext(
        ICombatFrame frame,
        IResolverContext context,
        byte level,
        EntitySnapshot? target,
        ActionTarget hostile,
        float? distance,
        bool withinMeleeRange,
        bool withinRangedReach,
        bool withinSpellRange,
        int hits,
        long gcdMs,
        long fightRemainingMs,
        long downtimeInMs,
        bool dumpBeforeFightEnd,
        bool downtimeSoon,
        long fightOrFlightRemainingMs,
        long requiescatRemainingMs,
        int requiescatStacks,
        bool inOwnBurst,
        PaladinPartyBurst raid)
    {
        public readonly ICombatFrame Frame = frame;
        public readonly IResolverContext Context = context;
        public readonly byte Level = level;
        public readonly EntitySnapshot? Target = target;
        public readonly ActionTarget Hostile = hostile;
        public readonly float? Distance = distance;
        public readonly bool WithinMeleeRange = withinMeleeRange;
        public readonly bool WithinRangedReach = withinRangedReach;
        public readonly bool WithinSpellRange = withinSpellRange;
        public readonly int Hits = hits;
        public readonly long GcdMs = gcdMs;
        public readonly long FightRemainingMs = fightRemainingMs;
        public readonly long DowntimeInMs = downtimeInMs;
        public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
        public readonly bool DowntimeSoon = downtimeSoon;
        public readonly long FightOrFlightRemainingMs = fightOrFlightRemainingMs;
        public readonly long RequiescatRemainingMs = requiescatRemainingMs;
        public readonly int RequiescatStacks = requiescatStacks;
        public readonly bool InOwnBurst = inOwnBurst;
        public readonly PaladinPartyBurst Raid = raid;
    }

    private readonly ref struct PaladinOgcdContext(
        ICombatFrame frame,
        IResolverContext context,
        byte level,
        EntitySnapshot? target,
        ActionTarget hostile,
        float? distance,
        bool withinMeleeRange,
        bool melee,
        bool hasUptime,
        int hits,
        long gcdMs,
        bool dumpBeforeFightEnd,
        bool downtimeSoon,
        long fightOrFlightRemainingMs,
        int requiescatStacks,
        PaladinPartyBurst raid,
        bool isSettled,
        bool holdBurstForDyingTrash)
    {
        public readonly ICombatFrame Frame = frame;
        public readonly IResolverContext Context = context;
        public readonly byte Level = level;
        public readonly EntitySnapshot? Target = target;
        public readonly ActionTarget Hostile = hostile;
        public readonly float? Distance = distance;
        public readonly bool WithinMeleeRange = withinMeleeRange;
        public readonly bool Melee = melee;
        public readonly bool HasUptime = hasUptime;
        public readonly int Hits = hits;
        public readonly long GcdMs = gcdMs;
        public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
        public readonly bool DowntimeSoon = downtimeSoon;
        public readonly long FightOrFlightRemainingMs = fightOrFlightRemainingMs;
        public readonly int RequiescatStacks = requiescatStacks;
        public readonly PaladinPartyBurst Raid = raid;
        public readonly bool IsSettled = isSettled;
        public readonly bool HoldBurstForDyingTrash = holdBurstForDyingTrash;
    }
}
