using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Warrior;
using static AEAssist4.JobPack.Warrior.WarriorActions;
using static AEAssist4.JobPack.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>按游戏连击、实际范围命中数和可用资源选择战士动作。</summary>
internal static class WarriorPolicy
{
    private const long ProcMarginMs = 250;
    private const long TomahawkLeadMs = 500;
    // 解放的三次消耗在 15 秒窗口内额外回转 15 秒战嚎。
    private const long ReleaseChargeHorizonMs = ReleaseDurationMs + ReleaseStacks * InfuriateReductionMs;

    public static ResolverResult Gcd(ICombatFrame frame, IResolverContext context)
    {
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var target = AttackTarget(frame) ?? WarriorEnmity.OwnedTarget(frame, context);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
            return countdown <= TomahawkLeadMs && target is ({ IsBoss: true } or { IsDummy: true })
                && context.ReadBool(WarriorSettings.CountdownPull) && ReadyOnTarget(frame, Tomahawk, target, distance is <= RangedReach)
                ? IntentBuild.Gcd(Tomahawk.Key, hostile, prePull: true)
                : ResolverResult.NoDecision;

        var hits = CountNearby(frame);
        var gcdMs = GcdDuration(frame);
        var raid = WarriorPartyBurst.Read(frame, target);
        var expectedSoon = raid.ExpectedSoon(gcdMs);
        var tempest = Remaining(frame, TempestStatus);
        var release = FrameQuery.Status(frame, frame.Player.ObjectId, ReleaseStatus);
        var releaseStacks = release is { RemainingMs: null or > 0 } ? release.Value.Stacks ?? 1 : 0;
        var beast = frame.JobGauge?.Warrior?.Beast;
        var infuriateNeedsRoom = NeedsInfuriateRoom(frame, beast, InfuriateCapHorizon(level, gcdMs));
        var roomBeforeRelease = NeedsRoomBeforeRelease(frame, level, beast, gcdMs);
        var extendWithRelease = !frame.BurstDisabled && tempest > gcdMs + ProcMarginMs && Ready(frame, Burst)
            && !roomBeforeRelease && releaseStacks == 0;
        var refreshTempest = tempest <= Math.Clamp(4 * gcdMs, 7000, 15_000) && !extendWithRelease;
        var combo = PickCombo(frame, level, target, withinMeleeRange, hits, refreshTempest);
        var overflow = combo is { } next && beast + WarriorActionTable.ComboBeastGain(next, level) > BeastCap;

        var ruinationReady = HasStatus(frame, RuinationReadyStatus)
            && CanReach(frame, HeavySwing, target, withinMeleeRange)
            && ReadyOnTarget(frame, Ruination, target, withinMeleeRange);
        var rendReady = HasStatus(frame, RendReadyStatus)
            && CanReach(frame, HeavySwing, target, withinMeleeRange)
            && ReadyOnTarget(frame, Rend, target, withinMeleeRange);
        var chaos = beast is >= BeastCost && HasStatus(frame, NascentChaosStatus)
            ? PickChaos(frame, level, target, withinMeleeRange, hits) : null;
        var spender = beast is >= BeastCost || releaseStacks > 0
            ? PickSpender(frame, level, target, withinMeleeRange, hits) : null;

        var releaseDeadline = releaseStacks * gcdMs + ProcMarginMs;
        if (releaseStacks > 0 && spender is { } urgentSpender && release?.RemainingMs <= releaseDeadline)
            return WeaponSkill(urgentSpender, hostile);
        // 混沌可能把两个消费按钮都替换掉，先留一拍解锁剩余的免费消费。
        if (releaseStacks > 0 && spender is null && chaos is { } clearChaos && release?.RemainingMs <= releaseDeadline + gcdMs)
            return WeaponSkill(clearChaos, hostile);
        if (ruinationReady && Remaining(frame, RuinationReadyStatus) <= gcdMs + ProcMarginMs)
            return IntentBuild.Gcd(Ruination.Key, hostile);
        if (rendReady && Remaining(frame, RendReadyStatus) <= gcdMs + ProcMarginMs)
            return IntentBuild.Gcd(Rend.Key, hostile);
        if (chaos is { } urgentChaos && Remaining(frame, NascentChaosStatus) <= gcdMs + ProcMarginMs)
            return WeaponSkill(urgentChaos, hostile);
        // 先完成能建立战场风暴的连击，并在有余裕时把混沌留到团辅。
        if (tempest == 0 && !overflow && combo is { } setup && (setup == StormsEye || setup == Tempest))
            return WeaponSkill(setup, hostile);
        if (chaos is { } chaosAction && (overflow || tempest > 0
            && !raid.CanCarry(Remaining(frame, NascentChaosStatus), gcdMs + ProcMarginMs)))
            return WeaponSkill(chaosAction, hostile);
        if (raid.RemainingMs > ProcMarginMs && ruinationReady)
            return IntentBuild.Gcd(Ruination.Key, hostile);
        if (raid.RemainingMs > ProcMarginMs && rendReady)
            return IntentBuild.Gcd(Rend.Key, hostile);
        if (spender is { } spend && (releaseStacks > 0 || overflow || roomBeforeRelease
            || tempest > 0 && (raid.RemainingMs > ProcMarginMs || infuriateNeedsRoom && !expectedSoon)))
            return WeaponSkill(spend, hostile);
        if (ruinationReady && !raid.CanCarry(Remaining(frame, RuinationReadyStatus), gcdMs + ProcMarginMs))
            return IntentBuild.Gcd(Ruination.Key, hostile);
        if (rendReady && !raid.CanCarry(Remaining(frame, RendReadyStatus), gcdMs + ProcMarginMs))
            return IntentBuild.Gcd(Rend.Key, hostile);
        if (combo is { } comboAction)
            return WeaponSkill(comboAction, hostile);

        return ReadyOnTarget(frame, Tomahawk, target, distance is <= RangedReach)
            ? IntentBuild.Gcd(Tomahawk.Key, hostile) : ResolverResult.NoDecision;
    }

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext context)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        if (WarriorDefense.Personal(frame) is { } defense)
            return defense;
        if (WarriorDefense.AllyEmergency(frame, level) is { } allyDefense)
            return allyDefense;
        if (WarriorEnmity.Ogcd(frame, context) is { Outcome: ResolverOutcome.Execute } enmity)
            return enmity;
        if (context.ReadBool(WarriorSettings.Defiance)
            && FrameQuery.Status(frame, frame.Player.ObjectId, DefianceStatus) is null && Ready(frame, Defiance))
            return SelfOgcd(Defiance);

        var target = AttackTarget(frame) ?? WarriorEnmity.OwnedTarget(frame, context);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var melee = CanReach(frame, HeavySwing, target, withinMeleeRange);
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var hits = CountNearby(frame);
        var tempest = HasStatus(frame, TempestStatus);
        var canApplyTempest = level >= (frame.AoeDisabled ? TempestSingleLevel : TempestAoeLevel);
        var hasUptime = melee || hits > 0;
        var gcdMs = GcdDuration(frame);
        var raid = WarriorPartyBurst.Read(frame, target);
        var expectedSoon = raid.ExpectedSoon(gcdMs);
        var beast = frame.JobGauge?.Warrior?.Beast;
        var releasing = HasStatus(frame, ReleaseStatus);
        if (hits > 0 && HasStatus(frame, WrathReadyStatus) && Ready(frame, Wrath)
            && (!expectedSoon || Remaining(frame, WrathReadyStatus) <= gcdMs || Ready(frame, Burst)))
            return SelfOgcd(Wrath);

        if (!frame.BurstDisabled && hasUptime && (!canApplyTempest || tempest)
            && !releasing && !HasStatus(frame, BerserkStatus) && !HasStatus(frame, WrathReadyStatus)
            && Ready(frame, Burst) && !NeedsRoomBeforeRelease(frame, level, beast, gcdMs))
            return SelfOgcd(Burst);

        if (!frame.BurstDisabled && melee && releasing && target is ({ IsBoss: true } or { IsDummy: true })
            && WarriorPartyBurst.Phase(frame) is <= 22_000 && context.ReadBool(WarriorSettings.Potion)
            && FrameQuery.ActionReady(frame, Potion.Key))
            return IntentBuild.Potion(Potion.Key);

        // 第一层战嚎可在飞斧之后开始回转，原初混沌留到战场风暴建立。
        var infuriate = FrameQuery.Action(frame, Infuriate.Key);
        var capSoon = NearChargeCap(infuriate, InfuriateCapHorizon(level, gcdMs));
        if ((hasUptime || distance is <= RangedReach) && beast is <= BeastCap - BeastCost
            && !HasStatus(frame, NascentChaosStatus) && Ready(frame, Infuriate)
            && (capSoon || hasUptime && tempest && raid.RemainingMs > gcdMs))
            return SelfOgcd(Infuriate);

        if (hasUptime && (!canApplyTempest || tempest) && !expectedSoon)
        {
            if (hits * WarriorActionTable.OrogenyPotency > WarriorActionTable.UpheavalPotency(level)
                && Ready(frame, Orogeny))
                return SelfOgcd(Orogeny);
            if (ReadyOnTarget(frame, Upheaval, target, withinMeleeRange))
                return IntentBuild.Ogcd(Upheaval.Key, target: hostile);
            if (!melee && hits > 0 && Ready(frame, Orogeny))
                return SelfOgcd(Orogeny);
        }

        // 团辅中倾泻猛攻，平时只防充能停转，给下一轮团辅蓄层。
        if (melee && tempest && ReadyOnTarget(frame, Onslaught, target, withinMeleeRange)
            && (raid.RemainingMs > ProcMarginMs || !expectedSoon && NearChargeCap(FrameQuery.Action(frame, Onslaught.Key), gcdMs)))
            return IntentBuild.Ogcd(Onslaught.Key, target: hostile);

        return ResolverResult.NoDecision;
    }

    private static ActionCatalogEntry? PickCombo(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits, bool refreshTempest)
    {
        var combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;
        if (hits > 0 && combo == Overpower.CanonicalId && Ready(frame, Tempest))
            return Tempest;

        // 拉小怪时覆盖两只即可起手打范围连击。40–49 级也可用秘银暴风建立战场风暴。
        var preferAreaCombo = hits >= 3 || hits == 2
            && (level < 26 || target is { IsHostile: true, IsBoss: not true, IsDummy: not true });
        var needsAreaTempest = hits > 0 && refreshTempest && level is >= TempestAoeLevel and < TempestSingleLevel;
        if ((preferAreaCombo || needsAreaTempest) && Ready(frame, Overpower))
            return Overpower;

        if (combo == Maim.CanonicalId)
        {
            if (refreshTempest && ReadyOnTarget(frame, StormsEye, target, withinMeleeRange))
                return StormsEye;
            if (ReadyOnTarget(frame, StormsPath, target, withinMeleeRange))
                return StormsPath;
        }
        if (combo == HeavySwing.CanonicalId && ReadyOnTarget(frame, Maim, target, withinMeleeRange))
            return Maim;
        return ReadyOnTarget(frame, HeavySwing, target, withinMeleeRange) ? HeavySwing : null;
    }

    private static ActionCatalogEntry? PickSpender(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits)
    {
        var singleReady = ReadyOnTarget(frame, SingleSpender, target, withinMeleeRange);
        var singleInRange = withinMeleeRange || singleReady;
        if (hits > 0 && (!singleInRange
            || hits * WarriorActionTable.AreaSpenderPotency(level) > WarriorActionTable.SingleSpenderPotency(level))
            && Ready(frame, AreaSpender))
            return AreaSpender;
        return singleReady ? SingleSpender : null;
    }

    private static ActionCatalogEntry? PickChaos(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits)
    {
        var singleReady = ReadyOnTarget(frame, InnerChaos, target, withinMeleeRange);
        var singleInRange = withinMeleeRange || singleReady;
        if (hits > 0 && (!singleInRange || level < InnerChaosLevel
            || hits * WarriorActionTable.ChaoticCyclonePotency > WarriorActionTable.InnerChaosPotency)
            && Ready(frame, ChaoticCyclone))
            return ChaoticCyclone;
        return singleReady ? InnerChaos : null;
    }

    private static bool NeedsInfuriateRoom(ICombatFrame frame, byte? beast, long horizon) =>
        beast is > BeastCap - BeastCost && !HasStatus(frame, NascentChaosStatus)
        && NearChargeCap(FrameQuery.Action(frame, Infuriate.Key), horizon);

    private static bool NeedsRoomBeforeRelease(ICombatFrame frame, byte level, byte? beast, long gcdMs) =>
        !frame.BurstDisabled && level >= ReleaseLevel
        && !HasStatus(frame, ReleaseStatus) && !HasStatus(frame, WrathReadyStatus)
        && FrameQuery.ActionReadySoon(frame, Burst.Key, gcdMs)
        && NeedsInfuriateRoom(frame, beast, ReleaseChargeHorizonMs);

    private static long InfuriateCapHorizon(byte level, long gcdMs) =>
        gcdMs + (level >= InfuriateMasteryLevel ? InfuriateReductionMs : 0);

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2500;

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level)
    {
        level = (frame.Encounter.IsLevelSynced == true ? frame.Encounter.SyncedLevel : frame.Player.Level) ?? 0;
        return frame.Player is { JobId: JobId.Warrior, IsDead: false } && frame.Encounter.IsPvp != true
            && level is >= 1 and <= 100;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key) is
            { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: { } id }
        && Accepts(action, id)
        && (!frame.AoeDisabled || !action.HasOffensiveAoe(id));

    // 无敌对标志的当前目标必须由游戏逐技能确认；超出常规射程时仍查原生射程和视线。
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

    private static EntitySnapshot? AttackTarget(ICombatFrame frame)
    {
        if (!FrameQuery.TryCurrentEntity(frame, out var target)
            || TargetSelection.Admit(frame, target.ObjectId) != TargetAdmission.Admitted)
            return null;
        if (target.IsHostile == true)
            return target;
        if (target.Category != CombatEntityCategory.Friendly)
            return null;

        foreach (ref readonly var action in frame.ActionStates.Span)
            if (action.NativeAcceptedTargetObjectId == target.ObjectId)
                return target;
        return null;
    }

    private static int CountNearby(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return 0;

        var circle = new AoeCircle(position, CircleRadius);
        var result = 0;
        foreach (ref readonly var enemy in frame.Entities.Span)
            if (enemy.IsHostile == true && circle.Contains(enemy)
                && TargetSelection.Admit(frame, enemy.ObjectId) == TargetAdmission.Admitted)
                result++;
        return result;
    }
}
