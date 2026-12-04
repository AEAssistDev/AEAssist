using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatRoutine;

// 敌对意图的准入判定：生产宿主与训练器共用这一份，"哪些兼容性算敌对意图"只写一遍。
public static class HostileTargetAdmission
{
    /// <summary>
    /// 敌对意图锁定的 ObjectId；不是敌对意图时返回 null。目录声明 <c>Hostile</c> 直接算；
    /// 声明缺失或 <c>Any</c> 时只有实体自己报敌对才算——<c>Self</c>/<c>Friendly</c>/<c>Ground</c>
    /// 一律不归目标选择管（治伤、上盾、地面 AoE 不该被这张表拦住）。
    /// </summary>
    public static ulong? ObjectIdOf<TFrame>(ActionStateSnapshot? query, in TFrame frame, ResolvedActionTarget? target)
        where TFrame : ICombatFrame
    {
        if (target is not { Kind: ResolvedActionTargetKind.ObjectId } resolved || resolved.ObjectId == 0)
            return null;

        var compatibility = query?.TargetCompatibility;
        if (compatibility == ActionTargetCompatibility.Hostile)
            return resolved.ObjectId;
        if (compatibility is not null and not ActionTargetCompatibility.Any)
            return null;

        return TargetSelection.TryFindEntity(frame, resolved.ObjectId, out var entity) && entity.IsHostile == true
            ? resolved.ObjectId
            : null;
    }

    /// <summary>准入结论；不是敌对意图时返回 Admitted（闸门只拦敌对意图）。</summary>
    public static TargetAdmission Check<TFrame>(ActionStateSnapshot? query, in TFrame frame, ResolvedActionTarget? target)
        where TFrame : ICombatFrame
        => Check(query, frame, target, dungeonTrash: false);

    /// <summary>对主动声明的仇恨动作使用迷宫小怪准入。</summary>
    public static TargetAdmission Check<TFrame>(ActionStateSnapshot? query, in TFrame frame, ResolvedActionTarget? target,
        bool dungeonTrash) where TFrame : ICombatFrame
        => ObjectIdOf(query, frame, target) is { } objectId
            ? (dungeonTrash ? TargetSelection.AdmitDungeonTrash(frame, objectId) : TargetSelection.Admit(frame, objectId))
            : TargetAdmission.Admitted;
}
