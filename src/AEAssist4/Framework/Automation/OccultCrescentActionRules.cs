using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Framework.Automation;

// 新月岛触发条件只读同期战斗快照。可用技能槽和目标射程以游戏当前状态为准。
internal sealed class OccultCrescentActionRules(IMemApiAction actions, IMemApiData? data)
{
    private const uint Predict = 41636;
    private const uint Dance = 46598;
    private const uint KnowledgeCrystal = 2013856;
    private const uint RaisePending = 148;
    private const uint VampireStatus = 5326;

    public static bool InOccultCrescent(uint territoryId) => territoryId is 1252 or 1346;

    public PhantomActionSlots ReadActions(in CombatFrame frame)
    {
        var active = actions.ReadPhantomActions();
        for (var index = 0; index < PhantomActionSlots.Count; index++)
        {
            var id = active[index];
            if (id == 0)
                continue;
            // 变招占用原来的槽；已显示的变招优先，部分客户端仍在副本槽报告基础动作。
            var actual = actions.CheckActionChange(id);
            active[index] = actual != id && OccultCrescentCatalog.Actions.ContainsKey(actual) ? actual : id switch
            {
                Predict => StatusAction(frame, 4265, 41637, Predict),
                Dance => StatusAction(frame, 4794, 46599, Dance),
                _ => id
            };
        }
        return active;
    }

    private static uint StatusAction(in CombatFrame frame, uint firstStatus, uint firstAction, uint fallback)
    {
        for (uint offset = 0; offset < 4; offset++)
            if (HasStatus(frame, frame.Player.ObjectId, firstStatus + offset))
                return firstAction + offset;
        return fallback;
    }

    public static int Priority(in CombatFrame frame, PhantomAction action)
    {
        var priority = action.Trigger switch
        {
            PhantomTrigger.Raise => 100,
            PhantomTrigger.EmergencyGuard => 95,
            PhantomTrigger.Cleanse or PhantomTrigger.Dispel => 85,
            PhantomTrigger.SelfHeal or PhantomTrigger.Heal or PhantomTrigger.PartyHeal or PhantomTrigger.AreaHealTarget
                or PhantomTrigger.WhiteWind or PhantomTrigger.PartyElixir or PhantomTrigger.Chakra => 75,
            PhantomTrigger.SelfDefense or PhantomTrigger.PartyDefense => 65,
            PhantomTrigger.Vampire => 60,
            PhantomTrigger.CombatBuff or PhantomTrigger.MeleeBuff or PhantomTrigger.Dance or PhantomTrigger.Predict
                or PhantomTrigger.ExposeWeakness or PhantomTrigger.ResetCooldowns => 50,
            PhantomTrigger.EnemyControl or PhantomTrigger.PointBlankControl or PhantomTrigger.EnemyDebuff => 40,
            PhantomTrigger.Attack or PhantomTrigger.HpCostAttack or PhantomTrigger.Missile => 30,
            _ => 35
        };
        if (action.Id is 49076 or 49084 or 49101)
            priority += 2;
        var weakStatus = action.Id switch
        {
            49065 or 49072 or 49080 or 49092 => 5322u,
            49073 or 49095 or 49098 => 5323u,
            49064 or 49074 or 49081 or 49096 or 49100 => 5324u,
            49083 or 49085 or 49089 or 49091 or 49099 => 5325u,
            _ => 0u
        };
        if (weakStatus != 0 && frame.CurrentTarget.ObjectId is { } target && HasStatus(frame, target, weakStatus))
            priority += 5;
        return priority;
    }

    public ResolvedActionTarget? SelectTarget(in CombatFrame frame, PhantomAction rule, HashSet<uint> enabled)
    {
        var player = frame.Player;
        var playerId = player.ObjectId;
        if (!TargetSelection.TryFindEntity(frame, playerId, out var self))
            return null;
        var inCombat = player.InCombat == true;
        var target = CurrentEnemy(frame);
        var current = target ?? default;
        var engaged = inCombat && current.InCombat == true;
        var hp = FrameQuery.HpPercent(player) ?? 101;
        var mp = FrameQuery.MpPercent(player) ?? 101;
        var gap = FrameQuery.HitboxDistanceYalms(player, current) ?? float.PositiveInfinity;
        var status = rule.Parameter;
        var displaced = rule.Trigger is PhantomTrigger.GapCloser or PhantomTrigger.GroundGapCloser;

        if (displaced)
            return engaged && IsApproaching(player, current, gap, status)
                ? rule.Trigger == PhantomTrigger.GapCloser ? Lock(self) : DashLocation(player, current, status)
                : null;

        return rule.Trigger switch
        {
            PhantomTrigger.Attack => engaged ? Lock(current) : null,
            PhantomTrigger.Missile => engaged && current.IsBoss == false && (FrameQuery.HpPercent(current) ?? 0) >= 50 ? Lock(current) : null,
            PhantomTrigger.HpCostAttack => engaged && hp >= 35 && !HasStatus(frame, playerId, VampireStatus) ? Lock(current) : null,
            PhantomTrigger.Vampire => engaged && hp <= 55 && IsThreatened(frame, self) && !HasStatus(frame, playerId, status) ? Lock(current) : null,
            PhantomTrigger.EnemyDebuff => engaged && !HasStatus(frame, current.ObjectId, status)
                && (rule.Id != 41642 || current.IsBoss == false)
                && (rule.Id != 41630 || !HasStatus(frame, current.ObjectId, 4802))
                && (rule.Id != 46605 || !HasStatus(frame, current.ObjectId, 4264)) ? Lock(current) : null,
            PhantomTrigger.EnemyControl => engaged && current.IsCasting == true && current.IsBoss == false
                && !HasStatus(frame, current.ObjectId, status) ? Lock(current) : null,
            PhantomTrigger.Dispel => engaged && HasDispellableBuff(frame, current.ObjectId) ? Lock(current) : null,
            PhantomTrigger.ExposeWeakness => engaged && !HasKnownWeakness(frame, current.ObjectId) ? Lock(current) : null,
            PhantomTrigger.GroundDamage => engaged && Within(player.PositionYalms, current.PositionYalms, status) ? Location(current.PositionYalms) : null,
            PhantomTrigger.PointBlankDamage => engaged && gap <= status ? Lock(self) : null,
            PhantomTrigger.PointBlankControl => engaged && gap <= status && current.IsCasting == true && !HasStatus(frame, current.ObjectId, 4248) ? Lock(self) : null,
            PhantomTrigger.Starfall => engaged && gap <= status && hp >= 99 && !IsThreatened(frame, self) ? Lock(self) : null,
            PhantomTrigger.CombatBuff => engaged && !HasStatus(frame, playerId, status)
                && (rule.Id != 41599 || !HasStatus(frame, playerId, 4241))
                && (rule.Id != 41608 || !HasStatus(frame, playerId, 4250)) ? Lock(self) : null,
            PhantomTrigger.MeleeBuff => engaged && gap <= 5 && !HasStatus(frame, playerId, status) ? Lock(self) : null,
            PhantomTrigger.SelfHeal => hp <= status ? Lock(self) : null,
            PhantomTrigger.SelfRegen => hp <= 75 && !HasStatus(frame, playerId, status) ? Lock(self) : null,
            PhantomTrigger.Chakra => hp <= status || mp <= status ? Lock(self) : null,
            PhantomTrigger.Heal or PhantomTrigger.ManaHeal or PhantomTrigger.Raise or PhantomTrigger.Cleanse
                or PhantomTrigger.DelayedHeal or PhantomTrigger.AreaHealTarget or PhantomTrigger.ThreatenedAlly
                or PhantomTrigger.EmergencyGuard => SelectAlly(frame, rule, self),
            PhantomTrigger.PartyHeal => PartyNeedsRecovery(frame, self, status, 70) ? Lock(self) : null,
            PhantomTrigger.WhiteWind => hp >= 45 && PartyNeedsRecovery(frame, self, status, 65) ? Lock(self) : null,
            PhantomTrigger.PartyElixir => PartyNeedsRecovery(frame, self, status, 35, checkMp: true) ? Lock(self) : null,
            PhantomTrigger.SelfDefense => inCombat && (IsThreatened(frame, self) || hp <= 45) && !HasStatus(frame, playerId, status) ? Lock(self) : null,
            PhantomTrigger.PartyDefense => inCombat && PartyUnderThreat(frame, self) && !HasStatus(frame, playerId, status) ? Lock(self) : null,
            PhantomTrigger.SelfMaintenance => inCombat && !HasStatus(frame, playerId, status, 5000) ? Lock(self) : null,
            PhantomTrigger.PreEngage => player.InCombat == false && target.HasValue && gap <= 15 && !HasStatus(frame, playerId, status) ? Lock(self) : null,
            PhantomTrigger.Travel => player.InCombat == false && player.IsMoving == true && !HasStatus(frame, playerId, status) ? Lock(self) : null,
            PhantomTrigger.Float => player.InCombat == false && NearTrapControl(frame)
                && !HasStatus(frame, playerId, status) ? Lock(self) : null,
            PhantomTrigger.Treasure => player.InCombat == false && player.IsMoving == true ? Lock(self) : null,
            PhantomTrigger.Traps => player.InCombat == false && (NearTrapControl(frame) || player.IsMoving == true) ? Lock(self) : null,
            PhantomTrigger.Crystal => player.InCombat == false && NearObject(frame, 4, KnowledgeCrystal)
                && !HasStatus(frame, playerId, 4233) && !HasStatus(frame, playerId, 4239)
                && !HasStatus(frame, playerId, 4244) && !HasStatus(frame, playerId, 4799) ? Lock(self) : null,
            PhantomTrigger.Weather => frame.Encounter.WeatherId is 1 or 2
                ? PartyNeedsRecovery(frame, self, 15, 70) ? Lock(self) : null
                : engaged ? Lock(self) : null,
            PhantomTrigger.Predict => engaged && !HasStatus(frame, playerId, 4269)
                && ((gap <= 20 && (enabled.Contains(41637) || enabled.Contains(41638) || enabled.Contains(41640) && hp >= 99))
                    || enabled.Contains(41639) && PartyNeedsRecovery(frame, self, 20, 70)) ? Lock(self) : null,
            PhantomTrigger.Dance => engaged && gap <= 30
                && (enabled.Contains(46599) || enabled.Contains(46600) || enabled.Contains(46601) || enabled.Contains(46602)) ? Lock(self) : null,
            PhantomTrigger.ResetCooldowns => engaged && HasJobCooldownsToReset(frame) ? Lock(self) : null,
            _ => null
        };
    }

    private ResolvedActionTarget? SelectAlly(in CombatFrame frame, PhantomAction rule, in EntitySnapshot self)
    {
        ResolvedActionTarget? best = null;
        var bestScore = int.MaxValue;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            var isSelf = entity.ObjectId == self.ObjectId;
            if (entity.IsTargetable != true || entity.IsDead != rule.TargetsDead
                || !isSelf && entity.Category != CombatEntityCategory.PartyMember
                || isSelf && rule.Id is 41634 or 41644 or 49070)
                continue;
            if (FrameQuery.HitboxDistanceYalms(frame.Player, entity) is not { } distance || distance > 30)
                continue;
            var score = AllyScore(frame, rule, entity);
            if (score >= bestScore)
                continue;
            if (Lock(entity) is not { } frozen || actions.CheckActionRange(rule.Id, frozen) != ActionRangeCheck.Ok)
                continue;
            best = frozen;
            bestScore = score;
        }
        return best;
    }

    private int AllyScore(in CombatFrame frame, PhantomAction rule, in EntitySnapshot entity)
    {
        var id = entity.ObjectId;
        var hp = FrameQuery.HpPercent(entity) ?? 101;
        var mp = FrameQuery.MpPercent(entity) ?? 101;
        var parameter = rule.Parameter;
        return rule.Trigger switch
        {
            PhantomTrigger.Heal when hp <= parameter => hp,
            PhantomTrigger.ManaHeal when mp <= parameter => mp,
            PhantomTrigger.Raise when !HasStatus(frame, id, RaisePending) && !HasStatus(frame, id, 4263) => entity.Role switch
            {
                JobRole.Healer => 0,
                JobRole.Tank => 1,
                _ => 2
            },
            PhantomTrigger.Cleanse when !HasStatus(frame, id, parameter) && FrameQuery.HasDispellableDebuff(frame, id) => hp,
            PhantomTrigger.DelayedHeal when !HasStatus(frame, id, parameter) && IsThreatened(frame, entity) => hp,
            PhantomTrigger.AreaHealTarget when PartyNeedsRecovery(frame, entity, parameter, 65) => hp,
            PhantomTrigger.ThreatenedAlly when !HasStatus(frame, id, parameter) && IsThreatened(frame, entity) => hp,
            PhantomTrigger.EmergencyGuard when hp <= 35 && !HasStatus(frame, id, parameter) && IsThreatened(frame, entity) => hp,
            _ => int.MaxValue
        };
    }

    private static EntitySnapshot? CurrentEnemy(in CombatFrame frame) =>
        frame.CurrentTarget.ObjectId is { } id && TargetSelection.TryFindEntity(frame, id, out var target)
            && target is { IsHostile: true, IsTargetable: true, IsDead: false, IsDummy: not true } ? target : null;

    private static bool IsThreatened(in CombatFrame frame, in EntitySnapshot ally)
    {
        foreach (ref readonly var enemy in frame.Entities.Span)
        {
            if (enemy is not { IsHostile: true, IsDead: false, InCombat: true })
                continue;
            if (enemy.CastTargetObjectId == ally.ObjectId && enemy.CastRemainingMs is > 0 and <= 5000
                || enemy.CurrentTargetObjectId == ally.ObjectId && Within(enemy.PositionYalms, ally.PositionYalms, 8))
                return true;
        }
        return false;
    }

    private static bool PartyUnderThreat(in CombatFrame frame, in EntitySnapshot self)
    {
        if (IsThreatened(frame, self))
            return true;
        foreach (ref readonly var member in frame.Party.Span)
            if (member.IsDead == false && Within(member.PositionYalms, self.PositionYalms, 20)
                && TargetSelection.TryFindEntity(frame, member.ObjectId, out var entity) && IsThreatened(frame, entity))
                return true;
        return false;
    }

    private static bool PartyNeedsRecovery(in CombatFrame frame, in EntitySnapshot center, float radius, int threshold, bool checkMp = false)
    {
        var player = frame.Player;
        if (Within(player.PositionYalms, center.PositionYalms, radius)
            && (FrameQuery.HpPercent(player) <= threshold || checkMp && FrameQuery.MpPercent(player) <= threshold))
            return true;
        foreach (ref readonly var member in frame.Party.Span)
            if (member.IsDead == false && Within(member.PositionYalms, center.PositionYalms, radius)
                && (FrameQuery.HpPercent(member) <= threshold || checkMp && FrameQuery.MpPercent(member) <= threshold))
                return true;
        return false;
    }

    private static bool HasJobCooldownsToReset(in CombatFrame frame)
    {
        var count = 0;
        foreach (ref readonly var action in frame.ActionStates.Span)
            if (action.IsUnlocked == true && action.CooldownRemainingMs is >= 30000 && ++count >= 2)
                return true;
        return false;
    }

    private bool HasDispellableBuff(in CombatFrame frame, ulong id)
    {
        foreach (ref readonly var status in frame.Statuses.Span)
            if (status.TargetObjectId == id &&
                (status.StatusId is 1706 or 2556 or 4539 || status.CanDispel == true && data?.GetStatusCategory(status.StatusId) == 1))
                return true;
        return false;
    }

    private static bool HasKnownWeakness(in CombatFrame frame, ulong id)
        => HasStatus(frame, id, 5322) || HasStatus(frame, id, 5323) || HasStatus(frame, id, 5324) || HasStatus(frame, id, 5325);

    private static bool HasStatus(in CombatFrame frame, ulong id, uint status, long minimumMs = 0)
        => status != 0 && FrameQuery.Status(frame, id, status) is { } value
            && (value.RemainingMs is not { } remaining || remaining > minimumMs);

    private static bool IsApproaching(in PlayerSnapshot player, in EntitySnapshot target, float gap, uint length)
    {
        if (player is not { IsMoving: true, PositionYalms: { } start, FacingRadians: { } facing }
            || target.PositionYalms is not { } end || gap < length + 2 || gap > length + 8
            || MathF.Abs(start.Y - end.Y) > 2)
            return false;
        var direction = Vector2.Normalize(new(end.X - start.X, end.Z - start.Z));
        return Vector2.Dot(direction, new(MathF.Sin(facing), MathF.Cos(facing))) >= 0.97f;
    }

    private static ResolvedActionTarget? DashLocation(in PlayerSnapshot player, in EntitySnapshot target, uint length)
    {
        if (player.PositionYalms is not { } start || target.PositionYalms is not { } end)
            return null;
        var direction = Vector3.Normalize(end - start);
        return Location(start + direction * length);
    }

    private static bool NearObject(in CombatFrame frame, float range, uint dataId)
    {
        foreach (ref readonly var entity in frame.Entities.Span)
            if (entity.DataId == dataId && Within(frame.Player.PositionYalms, entity.PositionYalms, range))
                return true;
        return false;
    }

    private static bool NearTrapControl(in CombatFrame frame)
    {
        foreach (ref readonly var entity in frame.Entities.Span)
            if (entity.DataId is >= 2014563 and <= 2014566 or 2014573 or 2014574
                && Within(frame.Player.PositionYalms, entity.PositionYalms, 15))
                return true;
        return false;
    }

    private static bool Within(Vector3? left, Vector3? right, float range) =>
        left is { } a && right is { } b && Vector3.DistanceSquared(a, b) <= range * range;

    private static ResolvedActionTarget? Lock(in EntitySnapshot entity) =>
        entity.ObjectId != 0 && entity.IsTargetable == true ? ActionTargetResolver.FreezeEntity(entity) : null;

    private static ResolvedActionTarget? Location(Vector3? position) =>
        position is { } value && Geometry.IsFinite(value) ? ResolvedActionTarget.ForLocation(value) : null;
}
