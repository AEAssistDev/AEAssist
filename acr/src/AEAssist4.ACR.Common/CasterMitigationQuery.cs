using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>法系五职业（黑魔/赤魔/画家/召唤/青魔）共用的昏乱减伤与职能命令零堆分配查询原语。</summary>
public static class CasterMitigationQuery
{
    /// <summary>减伤效果生效判定余量（毫秒）：命中前剩余时间不高于此值时不再补交减伤。</summary>
    public const long MitigationApplicationMs = 650;

    /// <summary>
    /// 尝试为团队伤害选择昏乱：
    /// 校验命中时间窗、施法者尚未被昏乱覆盖、准入、可达性、技能就绪与原生目标兼容性。
    /// </summary>
    public static bool TrySelectAddle(
        ICombatFrame frame,
        in MitigationRequest request,
        in ActionCatalogEntry addle,
        uint addleStatusId,
        float addleRange,
        out MitigationAction action) =>
        TargetedMitigationHelper.TrySelectHostileDebuff(
            frame, in request, in addle, addleRange, addleStatusId, MitigationApplicationMs, out action);

    /// <summary>执行对当前合法可攻击目标施放昏乱的职能命令。</summary>
    public static NamedCommandResult TryExecuteAddleCommand(
        ICombatFrame frame,
        in ActionCatalogEntry addle,
        float addleRange) =>
        TargetedMitigationHelper.TryExecuteHostileCommand(frame, in addle, addleRange);

    /// <summary>执行自身目标的法系减伤或防击退职能命令（如魔罩、抗死、守护之光、沉稳咏唱）。</summary>
    public static NamedCommandResult TryExecuteSelfDefense(ICombatFrame frame, in ActionCatalogEntry action) =>
        TargetedMitigationHelper.TryExecuteSelfOgcd(frame, in action);
}
