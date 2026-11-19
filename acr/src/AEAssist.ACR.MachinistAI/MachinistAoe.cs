using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>按朝向当前目标的扇形统计群攻覆盖与自身毒菌状态，不保存借用帧。</summary>
internal static class MachinistAoe
{
    public static int ConeHits(ICombatFrame frame)
        => TryCone(frame, out var cone) ? FrameQuery.CountHostileHits(frame, cone) : 0;

    public static bool PreferCrossbow(ICombatFrame frame, byte? level, int coneHits)
    {
        if (coneHits < MachinistJobFacts.AoeMinimumTargets)
            return false;
        var heatShot = FrameQuery.Action(frame, MachinistActions.HeatShot.Key);
        if (heatShot is not { IsUnlocked: true })
            return true;

        var crossbow = level >= MachinistJobFacts.EnhancedDrillLevel
            ? MachinistJobFacts.AutoCrossbowPotency : MachinistJobFacts.BasicAutoCrossbowPotency;
        var shot = level < MachinistJobFacts.BlazingShotLevel ? MachinistJobFacts.HeatBlastPotency
            : level >= MachinistJobFacts.EnhancedDrillLevel ? MachinistJobFacts.BlazingPotency : MachinistJobFacts.BasicBlazingPotency;
        var circleHits = FrameQuery.TryCurrentEntity(frame, out var target) && target.PositionYalms is { } position
            ? FrameQuery.CountHostileHits(frame, new AoeCircle(position, MachinistJobFacts.AbilityAoeRadiusYalms)) : 1;
        var splash = 1 + Math.Max(0, circleHits - 1) * MachinistJobFacts.ChargeShotSplashMultiplier;
        // 每次单体过热弹缩短两组各半层充能；升级后的两组能力技都带溅射。
        var renewedShots = (ChargeDamage(frame, MachinistActions.Gauss, splash)
            + ChargeDamage(frame, MachinistActions.Ricochet, splash))
            * MachinistJobFacts.BlazingRecastAdvanceMs / MachinistJobFacts.ChargeShotRecastMs;
        return crossbow * coneHits >= shot + MachinistJobFacts.OverheatedPotencyBonus + renewedShots;
    }

    private static float ChargeDamage(ICombatFrame frame, ActionCatalogEntry entry, float splash)
    {
        if (FrameQuery.Action(frame, entry.Key) is not
            { Availability: Availability.Available, IsUnlocked: true, ResolvedId: { } actual }
            || !MachinistActions.Accepts(entry, actual))
            return 0;
        var upgraded = actual is MachinistJobFacts.DoubleCheck or MachinistJobFacts.Checkmate;
        var potency = upgraded ? MachinistJobFacts.ChargeShotPotency : MachinistJobFacts.BasicChargeShotPotency;
        return potency * (actual == MachinistJobFacts.GaussRound ? 1 : splash);
    }

    public static bool NeedsBioblaster(ICombatFrame frame, long deadlineMs)
    {
        if (!TryCone(frame, out var cone))
            return false;

        var count = 0;
        foreach (var entity in frame.Entities.Span)
        {
            if (entity is not { IsHostile: true, IsTargetable: true, IsDead: false } || !cone.Contains(entity))
                continue;
            var remaining = FrameQuery.OwnedStatusRemaining(frame, entity.ObjectId, MachinistJobFacts.BioblasterStatus) ?? 0;
            if (remaining <= deadlineMs + MachinistJobFacts.BioblasterRefreshMs
                && ++count >= MachinistJobFacts.AoeMinimumTargets)
                return true;
        }

        return false;
    }

    private static bool TryCone(ICombatFrame frame, out AoeCone cone)
    {
        cone = default;
        if (frame.Player.PositionYalms is not { } origin
            || !FrameQuery.TryCurrentEntity(frame, out var target) || target.PositionYalms is not { } position)
            return false;

        var direction = position - origin;
        var facing = direction.X != 0 || direction.Z != 0
            ? MathF.Atan2(direction.X, direction.Z)
            : frame.Player.FacingRadians ?? float.NaN;
        cone = new(origin, facing, MachinistJobFacts.AoeRangeYalms, MachinistJobFacts.AoeHalfAngleRadians);
        // 当前目标也必须在范围内，不能因近处杂怪而向远处目标提交短射程技能。
        return cone.Contains(target);
    }
}
