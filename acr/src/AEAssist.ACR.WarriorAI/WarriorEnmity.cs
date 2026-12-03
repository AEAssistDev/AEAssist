using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Warrior.WarriorActions;
using static AEAssist4.JobPack.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>在迷宫道中拉住新小怪，并根据每只敌人的一仇状态补仇恨。</summary>
internal static class WarriorEnmity
{
    public static ResolverResult Pull(ICombatFrame frame, IResolverContext context)
    {
        if (!Enabled(frame, context) || !WarriorPolicy.TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var attack = frame.ExecutionWindow.CanSubmitGcd ? PickGcd(frame, level) : ResolverResult.NoDecision;
        if (!frame.ExecutionWindow.CanSubmitOgcd && !frame.ExecutionWindow.CanSubmitIdleOgcd)
            return attack;

        if (attack.Outcome == ResolverOutcome.NoDecision)
            attack = PickProvoke(frame);
        return attack.Outcome == ResolverOutcome.Execute && NeedsDefiance(frame) ? EnableDefiance() : attack;
    }

    public static ResolverResult Gcd(ICombatFrame frame, IResolverContext context) =>
        Enabled(frame, context) && WarriorPolicy.TryLevel(frame, out var level) ? PickGcd(frame, level) : ResolverResult.NoDecision;

    public static ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext context) =>
        frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false }
            ? PickOgcd(frame, context, beyondTomahawk: true)
            : ResolverResult.NoDecision;

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext context) => PickOgcd(frame, context, beyondTomahawk: false);

    private static ResolverResult PickOgcd(ICombatFrame frame, IResolverContext context, bool beyondTomahawk)
    {
        if (!Enabled(frame, context) || !WarriorPolicy.TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        if (NeedsDefiance(frame))
            foreach (ref readonly var enemy in frame.Entities.Span)
                if (TargetSelection.IsDungeonTrash(enemy)
                    && (frame.EnemyList.Contains(enemy.ObjectId) || Priority(frame, enemy, near: false) > 0)
                    && TargetSelection.AdmitDungeonTrash(frame, enemy.ObjectId) == TargetAdmission.Admitted)
                    return EnableDefiance();

        var provoke = PickProvoke(frame, beyondTomahawk);
        return beyondTomahawk && provoke.Outcome == ResolverOutcome.Execute && frame.ExecutionWindow.CanSubmitGcd
            && PickGcd(frame, level).Outcome == ResolverOutcome.Execute ? ResolverResult.NoDecision : provoke;
    }

    public static EntitySnapshot? OwnedTarget(ICombatFrame frame, IResolverContext context)
    {
        if (!Enabled(frame, context) || !frame.EnemyList.IsAvailable)
            return null;

        EntitySnapshot? best = null;
        var bestDistance = float.PositiveInfinity;
        foreach (ref readonly var entry in frame.EnemyList.Entries.Span)
        {
            if (entry.HasTopEnmity != true || !TargetSelection.TryFindEntity(frame, entry.ObjectId, out var enemy)
                || !TargetSelection.IsDungeonTrash(enemy) || TargetSelection.Admit(frame, entry.ObjectId) != TargetAdmission.Admitted
                || FrameQuery.HitboxDistanceYalms(frame.Player, enemy) is not { } distance || !float.IsFinite(distance)
                || distance > bestDistance || distance == bestDistance && best is { } previous && enemy.ObjectId >= previous.ObjectId)
                continue;
            best = enemy;
            bestDistance = distance;
        }
        return best;
    }

    private static bool Enabled(ICombatFrame frame, IResolverContext context) =>
        context.ReadBool(WarriorSettings.AutoPull) && TargetSelection.IsDungeonTrashPhase(frame.Encounter);

    private static bool NeedsDefiance(ICombatFrame frame) =>
        !WarriorPolicy.HasStatus(frame, DefianceStatus) && WarriorPolicy.Ready(frame, Defiance);

    private static ResolverResult EnableDefiance() => ResolverResult.Execute(
        new(Defiance.Key, ActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self) { AllowIdleOgcd = true });

    private static ResolverResult PickGcd(ICombatFrame frame, byte level)
    {
        var area = AreaAction(frame);
        var canThrow = TargetedReady(frame, Tomahawk);
        var canSwing = TargetedReady(frame, HeavySwing);
        if (area is null && !canThrow && !canSwing)
            return ResolverResult.NoDecision;

        var best = ResolverResult.NoDecision;
        (int Priority, bool Area, float Distance, ulong Id) bestRank = default;
        foreach (ref readonly var enemy in frame.Entities.Span)
        {
            if (!TargetSelection.IsDungeonTrash(enemy))
                continue;
            var nearby = IsNearby(frame, enemy);
            var priority = Priority(frame, enemy, nearby);
            if (priority == 0 || priority < bestRank.Priority
                || FrameQuery.HitboxDistanceYalms(frame.Player, enemy) is not { } distance || !float.IsFinite(distance)
                || TargetSelection.AdmitDungeonTrash(frame, enemy.ObjectId) != TargetAdmission.Admitted)
                continue;

            var throwInRange = distance <= RangedReach && (canThrow || area is not null && nearby && level >= TomahawkLevel)
                && frame.IsActionTargetReachable(Tomahawk.Key, enemy.ObjectId) == true;
            var useArea = area is not null && nearby && (level < TomahawkLevel || throwInRange);
            var rank = (priority, useArea, -distance, ulong.MaxValue - enemy.ObjectId);
            if (rank.CompareTo(bestRank) <= 0)
                continue;

            if (useArea && area is { } aoe)
                best = IntentBuild.Gcd(aoe.Key, ActionTarget.Self);
            else if (canThrow && throwInRange)
                best = TargetedIntent(Tomahawk, enemy.ObjectId);
            else if (canSwing && distance <= MeleeRange && frame.IsActionTargetReachable(HeavySwing.Key, enemy.ObjectId) == true)
                best = TargetedIntent(HeavySwing, enemy.ObjectId);
            else
                continue;

            bestRank = rank;
        }
        return best;
    }

    private static ResolverResult PickProvoke(ICombatFrame frame, bool beyondTomahawk = false)
    {
        if (!TargetedReady(frame, Provoke))
            return ResolverResult.NoDecision;

        // 给刚交出去的武器技留出敌人列表更新的时间；别对同一只怪紧接着交挑衅。
        var since = frame.Header.SampledAtMs - 650;
        var recentThrow = RecentActionUse.Find(frame.ExecutionHistory, Tomahawk.Key, since);
        var recentArea = RecentActionUse.Find(frame.ExecutionHistory, Overpower.Key, since) is { Submitted: not null } or { Confirmed: not null }
            || RecentActionUse.Find(frame.ExecutionHistory, Tempest.Key, since) is { Submitted: not null } or { Confirmed: not null };
        var bestId = 0UL;
        (bool OutsideArea, float Distance, ulong Id) bestRank = default;
        foreach (ref readonly var enemy in frame.Entities.Span)
        {
            var nearby = IsNearby(frame, enemy);
            if (!TargetSelection.IsDungeonTrash(enemy) || Priority(frame, enemy, near: false) != 2
                || recentArea && nearby
                || recentThrow.Submitted?.TargetObjectId == enemy.ObjectId || recentThrow.Confirmed?.TargetObjectId == enemy.ObjectId
                || FrameQuery.HitboxDistanceYalms(frame.Player, enemy) is not { } distance
                || !float.IsFinite(distance) || distance > ProvokeRange || beyondTomahawk && distance <= RangedReach)
                continue;

            var rank = (!nearby, -distance, ulong.MaxValue - enemy.ObjectId);
            if (bestId != 0 && rank.CompareTo(bestRank) <= 0
                || TargetSelection.AdmitDungeonTrash(frame, enemy.ObjectId) != TargetAdmission.Admitted
                || frame.IsActionTargetReachable(Provoke.Key, enemy.ObjectId) != true)
                continue;

            bestId = enemy.ObjectId;
            bestRank = rank;
        }

        return bestId != 0 ? TargetedIntent(Provoke, bestId) : ResolverResult.NoDecision;
    }

    private static int Priority(ICombatFrame frame, in EntitySnapshot enemy, bool near)
    {
        if (frame.EnemyList.TryGetEntry(enemy.ObjectId, out var entry) && entry.HasTopEnmity is { } top)
            return top ? 0 : 2;

        // 队友被打而这只怪还没进入本地敌人列表时，也要能补到它。
        if (enemy is { InCombat: true, CurrentTargetObjectId: > 0 and var victim } && victim != frame.Player.ObjectId)
            foreach (ref readonly var member in frame.Party.Span)
                if (member.ObjectId == victim && member.IsDead == false)
                    return 2;

        return enemy.InCombat == false && (near || enemy.ObjectId == frame.CurrentTarget.ObjectId) ? 1 : 0;
    }

    private static ActionCatalogEntry? AreaAction(ICombatFrame frame)
    {
        if (!WarriorPolicy.Ready(frame, Overpower) || AreaHitsProtectedTarget(frame))
            return null;
        return frame.Player.Combo is { LastActionId: var previous, RemainingMs: > 0 } && previous == Overpower.CanonicalId
            && WarriorPolicy.Ready(frame, Tempest)
            ? Tempest : Overpower;
    }

    private static bool AreaHitsProtectedTarget(ICombatFrame frame)
    {
        foreach (ref readonly var enemy in frame.Entities.Span)
            if (enemy is { IsDead: false, IsTargetable: true }
                && (enemy.IsDummy == true || enemy.IsHostile == true && (enemy.IsBoss != false || enemy.HasIgnoreMarker))
                && IsNearby(frame, enemy))
                return true;
        return false;
    }

    private static bool IsNearby(ICombatFrame frame, in EntitySnapshot enemy) =>
        frame.Player.PositionYalms is { } center && enemy.PositionYalms is { } position
        && MathF.Abs(center.Y - position.Y) <= CircleRadius && new AoeCircle(center, CircleRadius).Contains(enemy);

    // 当前没有硬目标时，动作采样可能报不可用。显式目标仍走原生射程和宿主提交时的就绪复检。
    private static bool TargetedReady(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key) is { Availability: Availability.Available, IsUnlocked: true,
            IsResourceSufficient: not false, ResolvedId: { } id } state && Accepts(action, id)
        && (state.IsUsable == true || state.IsOffCooldown == true || action.Kind == ActionKind.Gcd
            && state.CooldownRemainingMs is >= 0 and { } remaining && remaining <= frame.ExecutionWindow.GcdQueueOpenMs);

    private static ResolverResult TargetedIntent(in ActionCatalogEntry action, ulong id) =>
        ResolverResult.Execute(new(action.Key, action.Kind, action.Kind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd,
            ActionTarget.ForObjectId(id)) { DungeonTrash = true, AllowIdleOgcd = action.Kind == ActionKind.Ogcd });
}
