using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>统一的攻击目标解析（含友好机制目标的原生准入回退）与圆形范围准入计数查询。</summary>
public static class TargetQuery
{
    /// <summary>
    /// 尝试读取当前可攻击目标；当目标为敌对时 <paramref name="nativeTargetObjectId"/> 为 null，
    /// 当目标为 <see cref="CombatEntityCategory.Friendly"/> 且某条动作快照已原生接受时回退为该目标 ID。
    /// </summary>
    public static bool TryAttackTarget(
        ICombatFrame frame,
        out EntitySnapshot target,
        out ulong? nativeTargetObjectId,
        float? maxRangeYalms = null)
    {
        nativeTargetObjectId = null;
        if (!FrameQuery.TryCurrentEntity(frame, out target)
            || TargetSelection.Admit(frame, target.ObjectId) != TargetAdmission.Admitted)
        {
            target = default;
            return false;
        }

        if (maxRangeYalms is { } maxRange
            && FrameQuery.HitboxDistanceYalms(frame.Player, target) is { } distance
            && distance > maxRange)
        {
            target = default;
            return false;
        }

        if (target.IsHostile == true)
            return true;

        if (target.Category != CombatEntityCategory.Friendly)
        {
            target = default;
            return false;
        }

        // 无敌对标志的友好机制目标：只要存在原生接受的动作即建立攻击上下文，具体技能仍须逐项复核。
        foreach (ref readonly var action in frame.ActionStates.Span)
        {
            if (action.NativeAcceptedTargetObjectId != target.ObjectId)
                continue;

            nativeTargetObjectId = target.ObjectId;
            return true;
        }

        target = default;
        return false;
    }

    /// <summary>统计帧内位于指定圆形范围且通过 <see cref="TargetSelection.Admit{TFrame}"/> 准入校验的敌对实体数量。</summary>
    public static int CountAdmittedInCircle(ICombatFrame frame, Vector3? center, float radiusYalms) =>
        CountAdmittedInCircle(frame, frame.Entities.Span, center, radiusYalms);

    /// <summary>统计给定实体切片中位于指定圆形范围且通过 <see cref="TargetSelection.Admit{TFrame}"/> 准入校验的敌对实体数量。</summary>
    public static int CountAdmittedInCircle(
        ICombatFrame frame,
        ReadOnlySpan<EntitySnapshot> entities,
        Vector3? center,
        float radiusYalms)
    {
        if (center is not { } origin)
            return 0;

        var circle = new AoeCircle(origin, radiusYalms);
        var count = 0;
        foreach (ref readonly var entity in entities)
        {
            if (entity.IsHostile == true
                && circle.Contains(entity)
                && TargetSelection.Admit(frame, entity.ObjectId) == TargetAdmission.Admitted)
                count++;
        }

        return count;
    }
}
