using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Paladin.PaladinActions;
using static AEAssist4.Jobs.Paladin.PaladinJobFacts;

namespace AEAssist.ACR.PaladinAI;

/// <summary>在迷宫道中拉住新小怪，并根据每只敌人的一仇状态补仇恨。</summary>
internal static class PaladinEnmity
{
    public static ResolverResult Pull(ICombatFrame frame, IResolverContext context)
    {
        if (ChannelGuard.HoldIfChanneling(frame, PassageOfArmsStatus) is { } channelHold)
            return channelHold;

        if (!Enabled(frame, context) || !PaladinPolicy.TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        if (frame.ExecutionWindow.CanSubmitGcd && PickGcd(frame, level) is { Outcome: ResolverOutcome.Execute } attack)
            return attack;
        return frame.ExecutionWindow.CanSubmitOgcd || frame.ExecutionWindow.CanSubmitIdleOgcd
            ? PickProvoke(frame) : ResolverResult.NoDecision;
    }

    public static ResolverResult Gcd(ICombatFrame frame, IResolverContext context) =>
        ChannelGuard.HoldIfChanneling(frame, PassageOfArmsStatus) is { } channelHold
            ? channelHold
            : Enabled(frame, context) && PaladinPolicy.TryLevel(frame, out var level)
                ? PickGcd(frame, level)
                : ResolverResult.NoDecision;

    public static ResolverResult IdleOgcd(ICombatFrame frame, IResolverContext context) =>
        ChannelGuard.HoldIfChanneling(frame, PassageOfArmsStatus) is { } channelHold
            ? channelHold
            : frame.ExecutionWindow is { CanSubmitIdleOgcd: true, CanSubmitOgcd: false }
                ? PickOgcd(frame, context, beyondShieldLob: true)
                : ResolverResult.NoDecision;

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext context) =>
        ChannelGuard.HoldIfChanneling(frame, PassageOfArmsStatus) is { } channelHold
            ? channelHold
            : PickOgcd(frame, context, beyondShieldLob: false);

    private static ResolverResult PickOgcd(ICombatFrame frame, IResolverContext context, bool beyondShieldLob)
    {
        if (!Enabled(frame, context) || !PaladinPolicy.TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var provoke = PickProvoke(frame, beyondShieldLob);
        return beyondShieldLob && provoke.Outcome == ResolverOutcome.Execute && frame.ExecutionWindow.CanSubmitGcd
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
        SettingQuery.ReadBoolOrDefault(context, PaladinSettings.AutoPull, false)
        && TargetSelection.IsDungeonTrashPhase(frame.Encounter);

    private static ResolverResult PickGcd(ICombatFrame frame, byte level)
    {
        var area = AreaAction(frame);
        var canLob = TargetedReady(frame, ShieldLob);
        var canSwing = TargetedReady(frame, FastBlade);
        if (area is null && !canLob && !canSwing)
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

            var lobInRange = distance <= RangedReach && (canLob || area is not null && nearby && level >= ShieldLobLevel)
                && frame.IsActionTargetReachable(ShieldLob.Key, enemy.ObjectId) == true;
            var useArea = area is not null && nearby && (level < ShieldLobLevel || lobInRange);
            var rank = (priority, useArea, -distance, ulong.MaxValue - enemy.ObjectId);
            if (rank.CompareTo(bestRank) <= 0)
                continue;

            if (useArea && area is { } aoe)
                best = ResolverResult.Execute(new(aoe.Key, ActionKind.Gcd, ActionLane.Gcd, ActionTarget.Self) { DungeonTrash = true });
            else if (canLob && lobInRange)
                best = TargetedIntent(ShieldLob, enemy.ObjectId);
            else if (canSwing && distance <= MeleeRange && frame.IsActionTargetReachable(FastBlade.Key, enemy.ObjectId) == true)
                best = TargetedIntent(FastBlade, enemy.ObjectId);
            else
                continue;

            bestRank = rank;
        }
        return best;
    }

    private static ResolverResult PickProvoke(ICombatFrame frame, bool beyondShieldLob = false)
    {
        if (!TargetedReady(frame, Provoke))
            return ResolverResult.NoDecision;

        // 给刚交出去的武器技留出敌人列表更新的时间；别对同一只怪紧接着交挑衅。
        var since = frame.Header.SampledAtMs - 650;
        var recentLob = RecentActionUse.Find(frame.ExecutionHistory, ShieldLob.Key, since);
        var recentArea = RecentActionUse.Find(frame.ExecutionHistory, TotalEclipse.Key, since) is { Submitted: not null } or { Confirmed: not null }
            || RecentActionUse.Find(frame.ExecutionHistory, Prominence.Key, since) is { Submitted: not null } or { Confirmed: not null };
        var bestId = 0UL;
        (bool OutsideArea, float Distance, ulong Id) bestRank = default;
        foreach (ref readonly var enemy in frame.Entities.Span)
        {
            var nearby = IsNearby(frame, enemy);
            if (!TargetSelection.IsDungeonTrash(enemy) || Priority(frame, enemy, near: false) != 2
                || recentArea && nearby
                || recentLob.Submitted?.TargetObjectId == enemy.ObjectId || recentLob.Confirmed?.TargetObjectId == enemy.ObjectId
                || FrameQuery.HitboxDistanceYalms(frame.Player, enemy) is not { } distance
                || !float.IsFinite(distance) || distance > ProvokeRange || beyondShieldLob && distance <= RangedReach)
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
        if (!PaladinPolicy.Ready(frame, TotalEclipse) || AreaHitsProtectedTarget(frame))
            return null;
        return frame.Player.Combo is { LastActionId: var previous, RemainingMs: > 0 } && previous == TotalEclipse.CanonicalId
            && PaladinPolicy.Ready(frame, Prominence)
            ? Prominence : TotalEclipse;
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
