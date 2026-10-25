using AEAssist4.CombatRoutine.Contracts;
// 逐类型别名，避免把 MemApi 的 ActionKind 引进来源自 Contracts 的同名枚举歧义。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine;

// 把未解析的 ActionTarget 解析为具体目标（ObjectId 或地面坐标），返回稳定错误码的结果。
// 已发布的帧保证采样连贯，因此不存在"分区不可用"分支：目标缺失/不可用用 TargetMissing/TargetUnavailable 表达。
public static class ActionTargetResolver
{
    /// <summary>
    /// 这一发实际该锁给谁：**catalog 里声明的目标形态优先于作者写在意图里的目标**。
    /// 声明为 <see cref="ActionTargetCompatibility.Self"/> 的动作一律锁给自己——它是射程 0 的自身技，
    /// 拿别人做射程/视线判定必然得到"超出技能距离"（真机：切歌意图默认对当前目标 → 566 →
    /// 那首歌每帧提交、每帧被拒，整场无歌）。作者漏写一次不该等于静默失效。
    /// 其余兼容性（敌对/友好）不动作者的意图——那几种目标是作者的合法自由。
    /// 条目缺失或这一帧没采到兼容性时照抄意图："读不到"不构成改目标的理由。
    /// </summary>
    public static ActionTarget DeclaredTarget(ActionStateSnapshot? state, ActionTarget declared)
        => state is { TargetCompatibility: ActionTargetCompatibility.Self } ? ActionTarget.Self : declared;

    public static TargetResolution Resolve(in CombatFrame frame, ActionTarget target)
    {
        if (target.Kind == ActionTargetKind.Location)
            return Geometry.IsFinite(target.Location) ? TargetResolution.Success(ResolvedActionTarget.ForLocation(target.Location)) : TargetResolution.Error(ErrorCode.InvalidTarget);

        ulong objectId;
        CombatEntityCategory? category = null;
        switch (target.Kind)
        {
            case ActionTargetKind.Self:
                objectId = frame.Player.ObjectId;
                break;
            case ActionTargetKind.CurrentTarget:
                objectId = frame.CurrentTarget.ObjectId ?? 0;
                if (objectId == 0) return TargetResolution.Error(ErrorCode.TargetMissing);
                break;
            case ActionTargetKind.ObjectId:
                objectId = target.Value;
                break;
            case ActionTargetKind.PartySlot:
                objectId = 0;
                foreach (var member in frame.Party.Span)
                    if (member.Slot == target.Value) { objectId = member.ObjectId; break; }
                if (objectId == 0) return TargetResolution.Error(ErrorCode.TargetMissing);
                category = CombatEntityCategory.PartyMember;
                break;
            default:
                var entry = target.Kind switch
                {
                    ActionTargetKind.LastSelectedHostile => frame.TargetMemory.Hostile,
                    ActionTargetKind.LastSelectedPartyMember => frame.TargetMemory.PartyMember,
                    _ => frame.TargetMemory.Friendly
                };
                if (entry is not { } memory || memory.TerritoryId != frame.Header.TerritoryId) return TargetResolution.Error(ErrorCode.TargetMissing);
                objectId = memory.ObjectId;
                category = memory.Category;
                break;
        }

        if (objectId == 0)
            return TargetResolution.Error(ErrorCode.InvalidTarget);

        foreach (var entity in frame.Entities.Span)
            if (entity.ObjectId == objectId)
                return (entity.IsTargetable != true || entity.IsDead != false ||
                        (category.HasValue && entity.Category != category.Value) ||
                        (category == CombatEntityCategory.PartyMember && !IsPartyMember(frame, objectId)))
                    ? TargetResolution.Error(ErrorCode.TargetUnavailable)
                    // DataId 一起锁进来：ObjectId 会被回收，提交前的 live 校验靠它确认"还是那个单位"。
                    // 地面坐标形态没有这个可比项，那边的 FrozenDataId 留 null（见 MemApiInterface/ActionTarget.cs）。
                    : TargetResolution.Success(ResolvedActionTarget.ForObjectId(objectId) with { FrozenDataId = entity.DataId });
        return TargetResolution.Error(ErrorCode.TargetMissing);
    }

    private static bool IsPartyMember(in CombatFrame frame, ulong objectId)
    {
        foreach (var member in frame.Party.Span)
            if (member.ObjectId == objectId)
                return true;

        return false;
    }
}
