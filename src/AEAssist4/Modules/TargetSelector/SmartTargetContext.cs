using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.TargetSelector;

// 智能选敌取当前帧的一种活动范围，专用场景优先于通用副本与野外策略。
internal readonly record struct SmartTargetContext(SmartTargetScene Scene, ushort FateId = 0)
{
    private const float HuntEnterYalms = 20;
    private const float HuntRetainYalms = 25;

    public static SmartTargetContext Resolve(in CombatFrame frame)
    {
        if (frame.Encounter.InDeepDungeon == true)
            return new(SmartTargetScene.DeepDungeon);
        if (frame.Encounter.ActiveFateId is > 0 and { } fateId)
            return new(SmartTargetScene.Fate, FateId: fateId);
        if (frame.Encounter.DutyState == DutyState.InProgress || frame.Encounter.IsDutyStarted.HasValue || frame.Encounter.ContentId is > 0)
            return default;
        var hunt = new SmartTargetContext(SmartTargetScene.Hunt);
        foreach (ref readonly var entity in frame.Entities.Span)
            if (entity is { ObjectId: > 0, IsDead: false, CurrentHp: not 0, IsTargetable: true }
                && hunt.Allows(frame, entity))
                return hunt;

        return new(SmartTargetScene.Field);
    }

    public bool Allows(in CombatFrame frame, in EntitySnapshot entity) => Scene switch
    {
        SmartTargetScene.Fate => entity is { Category: CombatEntityCategory.Hostile, IsHostile: true }
            && entity.FateId == FateId,
        SmartTargetScene.DeepDungeon => entity.InCombat == true,
        SmartTargetScene.Hunt => entity is { Category: CombatEntityCategory.Hostile, IsHostile: true, IsHuntMark: true, FateId: not > 0 }
            && IsHuntNearby(frame.Player, entity,
                entity.ObjectId == frame.CurrentTarget.ObjectId ? HuntRetainYalms : HuntEnterYalms),
        _ => true
    };

    // 只给同一策略内的敌人排序，副本机制优先级仍在这一层之前比较。
    public int PriorityOf(in CombatFrame frame, in EntitySnapshot entity, bool onEnemyList) => Scene switch
    {
        SmartTargetScene.Fate when onEnemyList => 2,
        SmartTargetScene.Fate or SmartTargetScene.Field when entity.CurrentTargetObjectId == frame.Player.ObjectId => 1,
        SmartTargetScene.Hunt when entity.ObjectId == frame.CurrentTarget.ObjectId => 1,
        _ => 0
    };

    // 训练假人通常在被攻击后才进入仇恨列表，列表不可用或为空时允许预先选中。
    public static bool CanSelectUnlistedFieldTarget(in CombatFrame frame, in EntitySnapshot entity) =>
        entity.IsDummy == true && (!frame.EnemyList.IsAvailable || frame.EnemyList.Entries.IsEmpty);

    // 野外挖宝也会触发副本绑定，区域没有匹配副本的内容 ID。
    public static bool IsFieldTreasureHuntArea(in CombatFrame frame) =>
        frame.Encounter is { ContentId: null or 0, InDeepDungeon: not true };

    public static bool IsFieldTreasureHuntEnemy(in CombatFrame frame, in EntitySnapshot entity) =>
        entity is { IsTreasureHuntEnemy: true, Category: CombatEntityCategory.Hostile, IsHostile: true }
        && IsFieldTreasureHuntArea(frame);

    private static bool IsHuntNearby(in PlayerSnapshot player, in EntitySnapshot entity, float range)
    {
        if (player.PositionYalms is not { } playerPosition || entity.PositionYalms is not { } position)
            return false;

        // 狩猎的接近范围包含高度差。保留当前标记时放宽距离，避免在边缘来回切换。
        var distance = Vector3.Distance(playerPosition, position)
            - (player.HitboxRadiusYalms ?? 0) - (entity.HitboxRadiusYalms ?? 0);
        return float.IsFinite(distance) && distance <= range;
    }
}

// 智能选敌的活动类型，默认值保留原有固定优先级。
internal enum SmartTargetScene
{
    Fixed,
    Fate,
    Hunt,
    DeepDungeon,
    Field
}
