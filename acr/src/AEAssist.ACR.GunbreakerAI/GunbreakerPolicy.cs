using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Gunbreaker;
using static AEAssist4.JobPack.Gunbreaker.GunbreakerActions;
using static AEAssist4.JobPack.Gunbreaker.GunbreakerJobFacts;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>绝枪战士 7.58 纯优先级循环：续剑最高优先防吞、60s 无情+血壤、烈牙/倍攻/狮心爆发与防溢出晶壤倾泻。</summary>
internal static class GunbreakerPolicy
{
    private const long ProcMarginMs = 250;
    private const long LightningShotLeadMs = 500;
    private const long NoMercyHoldWindowMs = 5_000;
    private const long TimelineBurstHoldLimitMs = 10_000;

    public static ResolverResult Gcd(ICombatFrame frame, IResolverContext context, AcrTimelineView? timeline = null)
    {
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var target = AttackTarget(frame) ?? GunbreakerEnmity.OwnedTarget(frame, context);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;

        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
        {
            return countdown <= LightningShotLeadMs && target is ({ IsBoss: true } or { IsDummy: true })
                && context.ReadBool(GunbreakerSettings.CountdownPull)
                && ReadyOnTarget(frame, LightningShot, target, distance is <= RangedReach)
                ? IntentBuild.Gcd(LightningShot.Key, hostile, prePull: true)
                : ResolverResult.NoDecision;
        }

        var gauge = frame.JobGauge?.Gunbreaker;
        var ammo = gauge?.Ammo ?? 0;
        var ammoStep = gauge?.AmmoComboStep ?? 0;
        var maxAmmo = MaxAmmo(level);
        var hits = NearbyTargets(frame);
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var noMercyRemaining = Remaining(frame, NoMercyStatus);
        var inNoMercy = noMercyRemaining > 0;
        var noMercyCd = CooldownRemaining(frame, NoMercy);
        var noMercySoon = !frame.BurstDisabled && noMercyCd <= 2 * gcdMs && !inNoMercy && !dumpBeforeFightEnd;
        var readyToBreakMs = Remaining(frame, ReadyToBreakStatus);
        var readyToReignMs = Remaining(frame, ReadyToReignStatus);

        var inOwnBurst = inNoMercy
            || readyToBreakMs > 0
            || readyToReignMs > 0
            || ammoStep > 0
            || FrameQuery.RecentlyUsedAction(frame, NoMercy.Key, 20_000);
        var raid = GunbreakerPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
        var meleeTarget = CanReach(frame, KeenEdge, target, withinMeleeRange);

        // 1. 优先接续已进入的烈牙连击与狮心三连，避免被其他战技打断。
        if (ammoStep == 2 && ReadyOnTarget(frame, WickedTalon, target, withinMeleeRange))
            return IntentBuild.Gcd(WickedTalon.Key, hostile);
        if (ammoStep == 1 && ReadyOnTarget(frame, SavageClaw, target, withinMeleeRange))
            return IntentBuild.Gcd(SavageClaw.Key, hostile);
        if (ammoStep == 4 && ReadyOnTarget(frame, LionHeart, target, withinMeleeRange))
            return IntentBuild.Gcd(LionHeart.Key, hostile);
        if (ammoStep == 3 && ReadyOnTarget(frame, NobleBlood, target, withinMeleeRange))
            return IntentBuild.Gcd(NobleBlood.Key, hostile);

        // 2. 抢救临期预备状态（音速破预备 / 心有灵狮），避免过期浪费。
        if (readyToBreakMs is > 0 && readyToBreakMs <= gcdMs + ProcMarginMs
            && ReadyOnTarget(frame, SonicBreak, target, withinMeleeRange))
            return IntentBuild.Gcd(SonicBreak.Key, hostile);

        if (readyToReignMs is > 0 && readyToReignMs <= 4 * gcdMs + ProcMarginMs
            && ammoStep == 0
            && ReadyOnTarget(frame, ReignOfBeasts, target, withinMeleeRange))
            return IntentBuild.Gcd(ReignOfBeasts.Key, hostile);

        // 3. 计算基础连击与是否会晶壤溢出，以及血壤所需的空余晶壤槽位。
        var combo = PickCombo(frame, level, target, withinMeleeRange, hits);
        var comboWouldOvercap = maxAmmo > 0 && ammo >= maxAmmo
            && (combo == SolidBarrel || combo == DemonSlaughter);

        var bloodfestCooldown = CooldownRemaining(frame, Bloodfest);
        var bloodfestImminent = !frame.BurstDisabled && level >= BloodfestLevel && bloodfestCooldown <= gcdMs;

        var doubleDownReady = level >= DoubleDownLevel && hits > 0 && ammo >= 2 && Ready(frame, DoubleDown);
        var gnashingReady = level >= GnashingFangLevel && ammo >= 1 && ammoStep == 0
            && ReadyOnTarget(frame, GnashingFang, target, withinMeleeRange);
        var sonicBreakReady = readyToBreakMs > 0 && ReadyOnTarget(frame, SonicBreak, target, withinMeleeRange);
        var reignReady = readyToReignMs > 0 && ammoStep == 0
            && ReadyOnTarget(frame, ReignOfBeasts, target, withinMeleeRange);

        // 4. 终战或停手前倾泻全部高威资源。
        if (dumpBeforeFightEnd || downtimeSoon)
        {
            if (doubleDownReady)
                return IntentBuild.Gcd(DoubleDown.Key, ActionTarget.Self);
            if (gnashingReady)
                return IntentBuild.Gcd(GnashingFang.Key, hostile);
            if (reignReady)
                return IntentBuild.Gcd(ReignOfBeasts.Key, hostile);
            if (sonicBreakReady)
                return IntentBuild.Gcd(SonicBreak.Key, hostile);
            if (ammo >= 1 && PickCartridgeSpender(frame, level, target, withinMeleeRange, hits) is { } dumpSpender)
                return WeaponSkill(dumpSpender, hostile);
        }

        // 5. 无情爆发窗口内优先级（按单 GCD 期望威力降序）：倍攻(1000) -> 音速破(940) -> 狮心三连(900/GCD) -> 烈牙连击(760/GCD) -> 爆发击/命运之环。
        if (inNoMercy)
        {
            if (doubleDownReady)
                return IntentBuild.Gcd(DoubleDown.Key, ActionTarget.Self);

            if (sonicBreakReady)
                return IntentBuild.Gcd(SonicBreak.Key, hostile);

            if (reignReady)
                return IntentBuild.Gcd(ReignOfBeasts.Key, hostile);

            if (gnashingReady)
                return IntentBuild.Gcd(GnashingFang.Key, hostile);

            // 为即将到来的血壤腾出晶壤空间，或把剩余晶壤打进无情。
            if (ammo >= 1 && (!bloodfestImminent || ammo >= 2)
                && PickCartridgeSpender(frame, level, target, withinMeleeRange, hits) is { } burstSpender)
                return WeaponSkill(burstSpender, hostile);
        }

        // 6. 无情外：防止烈牙 2 层充能溢出（非即将进无情或即将满层时打出一轮烈牙）。
        if (gnashingReady && !noMercySoon && !expectedSoon
            && NearChargeCap(FrameQuery.Action(frame, GnashingFang.Key), 2 * gcdMs))
            return IntentBuild.Gcd(GnashingFang.Key, hostile);

        // 无情外且距离下一轮无情过远时，若心有灵狮无法活到下次无情则提前兑现。
        if (reignReady && readyToReignMs <= noMercyCd + 4 * gcdMs)
            return IntentBuild.Gcd(ReignOfBeasts.Key, hostile);

        // 无情外若音速破预备将在无情前结束且没在等马上到来的团辅，直接兑现。
        if (sonicBreakReady && !noMercySoon && !expectedSoon && readyToBreakMs <= 12_000)
            return IntentBuild.Gcd(SonicBreak.Key, hostile);

        // 7. 晶壤防溢出：下一段 1-2-3 / 恶魔杀会溢出，或血壤就绪但当前晶壤过满，或在无情外团辅窗口内倾泻。
        if (ammo >= 1 && PickCartridgeSpender(frame, level, target, withinMeleeRange, hits) is { } spender)
        {
            var holdForDoubleDown = level >= DoubleDownLevel && !frame.AoeDisabled
                && !frame.BurstDisabled && noMercyCd <= 3 * gcdMs && ammo <= 2;
            var makeRoomForBloodfest = bloodfestImminent && ammo >= Math.Min(2, (int)maxAmmo) && !holdForDoubleDown;
            var inExternalBuff = raid.RemainingMs > ProcMarginMs && !noMercySoon;
            var keepForUpcomingBurst = noMercySoon || expectedSoon;

            if (comboWouldOvercap
                || makeRoomForBloodfest
                || (inExternalBuff && !holdForDoubleDown))
                return WeaponSkill(spender, hostile);
        }

        // 8. 基础连击（1-2-3 / AoE 1-2），超出近战范围则使用闪雷弹。
        if (combo is { } comboAction)
            return WeaponSkill(comboAction, hostile);

        return ReadyOnTarget(frame, LightningShot, target, distance is <= RangedReach)
            ? IntentBuild.Gcd(LightningShot.Key, hostile)
            : ResolverResult.NoDecision;
    }

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext context, AcrTimelineView? timeline = null)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        if (GunbreakerDefense.Personal(frame) is { } defense)
            return defense;
        if (GunbreakerDefense.AllyEmergency(frame, level) is { } allyDefense)
            return allyDefense;
        if (GunbreakerEnmity.Ogcd(frame, context) is { Outcome: ResolverOutcome.Execute } enmity)
            return enmity;

        var target = AttackTarget(frame) ?? GunbreakerEnmity.OwnedTarget(frame, context);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var melee = CanReach(frame, KeenEdge, target, withinMeleeRange);
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var hits = NearbyTargets(frame);
        var hasUptime = melee || hits > 0;

        // 1. 续剑 oGCD 永远处于最高攻击优先级，确保绝不丢失或被下一发战技顶掉。
        if (HasStatus(frame, ReadyToRipStatus) && ReadyOnTarget(frame, JugularRip, target, withinMeleeRange))
            return IntentBuild.Ogcd(JugularRip.Key, target: hostile);
        if (HasStatus(frame, ReadyToTearStatus) && ReadyOnTarget(frame, AbdomenTear, target, withinMeleeRange))
            return IntentBuild.Ogcd(AbdomenTear.Key, target: hostile);
        if (HasStatus(frame, ReadyToGougeStatus) && ReadyOnTarget(frame, EyeGouge, target, withinMeleeRange))
            return IntentBuild.Ogcd(EyeGouge.Key, target: hostile);
        if (HasStatus(frame, ReadyToBlastStatus) && ReadyOnTarget(frame, Hypervelocity, target, withinMeleeRange))
            return IntentBuild.Ogcd(Hypervelocity.Key, target: hostile);
        if (hits > 0 && HasStatus(frame, ReadyToRazeStatus) && Ready(frame, FatedBrand))
            return SelfOgcd(FatedBrand);

        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var gauge = frame.JobGauge?.Gunbreaker;
        var ammo = gauge?.Ammo ?? 0;
        var ammoStep = gauge?.AmmoComboStep ?? 0;
        var maxAmmo = MaxAmmo(level);
        var inNoMercy = HasStatus(frame, NoMercyStatus);
        var noMercyCd = CooldownRemaining(frame, NoMercy);
        var readyToReign = HasStatus(frame, ReadyToReignStatus);

        var inOwnBurst = inNoMercy
            || HasStatus(frame, ReadyToBreakStatus)
            || readyToReign
            || ammoStep > 0
            || FrameQuery.RecentlyUsedAction(frame, NoMercy.Key, 20_000);
        var raid = GunbreakerPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);

        // 若小队有团辅职业且起手尚未打完第一套基础连击攒晶壤，或团辅将在 ~1 个 GCD 内落地，短暂延后无情对齐团辅。
        var openerWaitingForRaidBuff = frame.Encounter.CombatElapsedMs is >= 0 and < 7_000
            && raid.RemainingMs == 0
            && RaidBuffQuery.HasPartyBuffer(frame)
            && ammo == 0
            && level >= SolidBarrelLevel;
        var waitingForImminentRaidBuff = !dumpBeforeFightEnd
            && raid.RemainingMs == 0
            && raid.ExpectedInMs is > 0 and <= 3_500;
        var timelineBurstHold = timeline is { HasBurstWindows: true }
            && !timeline.IsBurstAllowed(timelineNowMs)
            && timeline.NextAllowedBurstInMs(timelineNowMs) <= TimelineBurstHoldLimitMs
            && (fightRemainingMs == long.MaxValue || fightRemainingMs > timeline.NextAllowedBurstInMs(timelineNowMs) + TimelineBurstHoldLimitMs);
        var downtimeBurstHold = downtimeInMs is > 0 and <= TimelineBurstHoldLimitMs;

        // 2. 60 秒核心爆发：无情（默认在 GCD 后半插以覆盖最多高威 GCD）。
        if (!frame.BurstDisabled && hasUptime && !inNoMercy && !openerWaitingForRaidBuff && !waitingForImminentRaidBuff
            && !timelineBurstHold && !downtimeBurstHold && fightRemainingMs > 8_000
            && Ready(frame, NoMercy))
        {
            var weave = frame.ExecutionWindow.CanSubmitIdleOgcd ? WeaveTiming.Asap : WeaveTiming.SecondHalf;
            return ResolverResult.Execute(new(NoMercy.Key, ActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self, Weave: weave)
            {
                AllowIdleOgcd = true
            });
        }

        // 3. 爆发药（开启开关、偶数分钟无情窗口、Boss/木桩目标）。
        if (!frame.BurstDisabled && melee && inNoMercy && target is ({ IsBoss: true } or { IsDummy: true })
            && GunbreakerPartyBurst.Phase(frame) is <= 22_000
            && context.ReadBool(GunbreakerSettings.Potion)
            && FrameQuery.ActionReady(frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        // 4. 血壤：对齐无情或终战，且不覆盖已有心有灵狮、不溢出晶壤（优先在空/低晶壤时使用）。
        if (!frame.BurstDisabled && !readyToReign && !timelineBurstHold
            && ReadyOnTarget(frame, Bloodfest, target, distance is <= BloodfestRange)
            && (inNoMercy || dumpBeforeFightEnd || (noMercyCd <= gcdMs && ammo <= 1 && !openerWaitingForRaidBuff))
            && (ammo <= 1 || maxAmmo == 0 || dumpBeforeFightEnd))
        {
            return IntentBuild.Ogcd(Bloodfest.Key, target: hostile);
        }

        // 5. 弓形冲波（60s CD）与危险领域/爆破领域（30s CD）：尽量吃无情 +20%，同时避免为等待无情而长时间空转。
        var holdForNoMercy = !frame.BurstDisabled && !dumpBeforeFightEnd && !inNoMercy
            && noMercyCd <= NoMercyHoldWindowMs && !openerWaitingForRaidBuff;

        if (hits > 0 && !holdForNoMercy && Ready(frame, BowShock)
            && (inNoMercy || dumpBeforeFightEnd || downtimeSoon || noMercyCd > 15_000 || frame.BurstDisabled))
            return SelfOgcd(BowShock);

        if (melee && !holdForNoMercy && ReadyOnTarget(frame, DangerZone, target, withinMeleeRange))
            return IntentBuild.Ogcd(DangerZone.Key, target: hostile);

        return ResolverResult.NoDecision;
    }

    private static ActionCatalogEntry? PickCombo(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits)
    {
        var combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;

        if (hits > 0 && combo == DemonSlice.CanonicalId && Ready(frame, DemonSlaughter))
            return DemonSlaughter;

        var preferAreaCombo = (hits >= 3 || (hits == 2 && level >= DemonSlaughterLevel && combo != BrutalShell.CanonicalId))
            && level >= DemonSliceLevel && Ready(frame, DemonSlice);
        if (preferAreaCombo)
            return DemonSlice;

        if (combo == BrutalShell.CanonicalId && ReadyOnTarget(frame, SolidBarrel, target, withinMeleeRange))
            return SolidBarrel;
        if (combo == KeenEdge.CanonicalId && ReadyOnTarget(frame, BrutalShell, target, withinMeleeRange))
            return BrutalShell;
        return ReadyOnTarget(frame, KeenEdge, target, withinMeleeRange) ? KeenEdge : null;
    }

    private static ActionCatalogEntry? PickCartridgeSpender(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits)
    {
        var singleReady = ReadyOnTarget(frame, BurstStrike, target, withinMeleeRange);
        var singleInRange = withinMeleeRange || singleReady;
        if (hits >= 2 || (hits > 0 && !singleInRange))
        {
            if (level >= FatedCircleLevel && Ready(frame, FatedCircle))
                return FatedCircle;
        }

        return singleReady ? BurstStrike : null;
    }

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2500;

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Gunbreaker, MinLevel, MaxLevel, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id);

    private static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        Ready(frame, action) && CanReach(frame, action, target, withinRange);

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && (withinRange || frame.IsActionTargetReachable(action.Key, enemy.ObjectId) == true);

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId)?.RemainingMs ?? 0;

    private static long CooldownRemaining(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms } ? Math.Max(0L, ms) : long.MaxValue;

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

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
}
