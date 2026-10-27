namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 已知环境事件的种类。P0 只覆盖契约列出的那几类；加种类必须同时给等待生成器与约束评估一个语义，
/// 不能只是枚举里多一行。
/// </summary>
public enum PlanTimelineEventKind : byte
{
    /// <summary>空槽位。</summary>
    None = 0,
    /// <summary>已知伤害事件（需要存活余量）。</summary>
    Damage = 1,
    /// <summary>已知击退事件（需要防击退效果有效）。</summary>
    Knockback = 2,
    /// <summary>可攻击区间（<see cref="PlanTimelineEvent.EndMs"/> 是终点）。</summary>
    TargetableWindow = 3,
    /// <summary>阶段切换。</summary>
    PhaseChange = 4,
    /// <summary>战斗终点估计。</summary>
    CombatEnd = 5
}
