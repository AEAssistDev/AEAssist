using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerActions;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerJobFacts;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>在迷宫道中拉住新小怪，并根据每只敌人的一仇状态补仇恨。</summary>
internal static class GunbreakerEnmity
{
    public static ResolverResult Pull(ICombatFrame frame, IResolverContext context)
    {
        if (!Enabled(frame, context) || !GunbreakerPolicy.TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        if (frame.ExecutionWindow.CanSubmitGcd && PickGcd(frame, level) is { Outcome: ResolverOutcome.Execute } attack)
            return attack;

        return frame.ExecutionWindow.CanSubmitOgcd || frame.ExecutionWindow.CanSubmitIdleOgcd
            ? PickProvoke(frame)
            : ResolverResult.NoDecision;
    }

    public static ResolverResult Gcd(ICombatFrame frame, IResolverContext context) =>
        Enabled(frame, context) && GunbreakerPolicy.TryLevel(frame, out var level)
            ? PickGcd(frame, level)
            : ResolverResult.NoDecision;

    public static ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext context) =>
        frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false }
            ? PickOgcd(frame, context, beyondRanged: true)
            : ResolverResult.NoDecision;

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext context) =>
        PickOgcd(frame, context, beyondRanged: false);

    private static ResolverResult PickOgcd(ICombatFrame frame, IResolverContext context, bool beyondRanged)
    {
        if (!Enabled(frame, context) || !GunbreakerPolicy.TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var provoke = PickProvoke(frame, beyondRanged);
        return beyondRanged && provoke.Outcome == ResolverOutcome.Execute && frame.ExecutionWindow.CanSubmitGcd
            && PickGcd(frame, level).Outcome == ResolverOutcome.Execute
            ? ResolverResult.NoDecision
            : provoke;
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
        SettingQuery.ReadBoolOrDefault(context, GunbreakerSettings.AutoPull, false)
        && TargetSelection.IsDungeonTrashPhase(frame.Encounter);

    private static ResolverResult PickGcd(ICombatFrame frame, byte level)
    {
        var area = AreaAction(frame);
        var canRanged = TargetedReady(frame, LightningShot);
        var canMelee = TargetedReady(frame, KeenEdge);
        if (area is null && !canRanged && !canMelee)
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

            var rangedInRange = distance <= RangedReach && (canRanged || area is not null && nearby && level >= LightningShotLevel)
                && frame.IsActionTargetReachable(LightningShot.Key, enemy.ObjectId) == true;
            var useArea = area is not null && nearby && (level < LightningShotLevel || rangedInRange);
            var rank = (priority, useArea, -distance, ulong.MaxValue - enemy.ObjectId);
            if (rank.CompareTo(bestRank) <= 0)
                continue;

            if (useArea && area is { } aoe)
                best = ResolverResult.Execute(new(aoe.Key, ActionKind.Gcd, ActionLane.Gcd, ActionTarget.Self) { DungeonTrash = true });
            else if (canRanged && rangedInRange)
                best = TargetedIntent(LightningShot, enemy.ObjectId);
            else if (canMelee && distance <= MeleeRange && frame.IsActionTargetReachable(KeenEdge.Key, enemy.ObjectId) == true)
                best = TargetedIntent(KeenEdge, enemy.ObjectId);
            else
                continue;

            bestRank = rank;
        }

        return best;
    }

    private static ResolverResult PickProvoke(ICombatFrame frame, bool beyondRanged = false)
    {
        if (!TargetedReady(frame, Provoke))
            return ResolverResult.NoDecision;

        // 给刚交出去的武器技留出敌人列表更新的时间，不对同一只怪紧接着交挑衅。
        var since = frame.Header.SampledAtMs - 650;
        var recentThrow = RecentActionUse.Find(frame.ExecutionHistory, LightningShot.Key, since);
        var recentArea = RecentActionUse.Find(frame.ExecutionHistory, DemonSlice.Key, since) is { Submitted: not null } or { Confirmed: not null }
            || RecentActionUse.Find(frame.ExecutionHistory, DemonSlaughter.Key, since) is { Submitted: not null } or { Confirmed: not null };
        var bestId = 0UL;
        (bool OutsideArea, float Distance, ulong Id) bestRank = default;
        foreach (ref readonly var enemy in frame.Entities.Span)
        {
            var nearby = IsNearby(frame, enemy);
            if (!TargetSelection.IsDungeonTrash(enemy) || Priority(frame, enemy, near: false) != 2
                || recentArea && nearby
                || recentThrow.Submitted?.TargetObjectId == enemy.ObjectId || recentThrow.Confirmed?.TargetObjectId == enemy.ObjectId
                || FrameQuery.HitboxDistanceYalms(frame.Player, enemy) is not { } distance
                || !float.IsFinite(distance) || distance > ProvokeRange || beyondRanged && distance <= RangedReach)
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

        if (enemy is { InCombat: true, CurrentTargetObjectId: > 0 and var victim } && victim != frame.Player.ObjectId)
            foreach (ref readonly var member in frame.Party.Span)
                if (member.ObjectId == victim && member.IsDead == false)
                    return 2;

        return enemy.InCombat == false && (near || enemy.ObjectId == frame.CurrentTarget.ObjectId) ? 1 : 0;
    }

    private static ActionCatalogEntry? AreaAction(ICombatFrame frame)
    {
        if (!GunbreakerPolicy.Ready(frame, DemonSlice) || AreaHitsProtectedTarget(frame))
            return null;

        return frame.Player.Combo is { LastActionId: var previous, RemainingMs: > 0 } && previous == DemonSlice.CanonicalId
            && GunbreakerPolicy.Ready(frame, DemonSlaughter)
            ? DemonSlaughter
            : DemonSlice;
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

    private static bool TargetedReady(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key) is { Availability: Availability.Available, IsUnlocked: true,
            IsResourceSufficient: not false, ResolvedId: { } id } state && Accepts(action, id)
        && (state.IsUsable == true || state.IsOffCooldown == true || action.Kind == ActionKind.Gcd
            && state.CooldownRemainingMs is >= 0 and { } remaining && remaining <= frame.ExecutionWindow.GcdQueueOpenMs);

    private static ResolverResult TargetedIntent(in ActionCatalogEntry action, ulong id) =>
        ResolverResult.Execute(new(action.Key, action.Kind, action.Kind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd,
            ActionTarget.ForObjectId(id)) { DungeonTrash = true, AllowIdleOgcd = action.Kind == ActionKind.Ogcd });
}
