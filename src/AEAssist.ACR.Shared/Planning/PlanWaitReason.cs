namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一次等待的**理由**。等待只允许围绕有意义事件生成（<c>docs/contracts/planner-v1.md</c> "动作与等待"），
/// 所以每个等待都必须能说出它等的是哪一类事——没有理由的等待就是毫秒级穷举。
///
/// <para>
/// 数值即"保留优先级"：同一个时刻被多个理由命中时保留**数值小**的那个（更接近机制事实）。
/// </para>
/// </summary>
public enum PlanWaitReason : byte
{
    /// <summary>等到下一次动作就绪（GCD/复唱/充能）。</summary>
    NextReadiness = 0,
    /// <summary>等到下一次状态到期（buff/proc/连击/DoT）。</summary>
    NextExpiry = 1,
    /// <summary>等到义务截止点（必须在截止前完成效果）。</summary>
    ObligationDeadline = 2,
    /// <summary>等到敌人状态切换（出现/消失/可攻击性变化）。</summary>
    EnemyStateChange = 3,
    /// <summary>必要的延迟边界（可攻击区间开闭、爆发窗口开闭这类机制边界）。</summary>
    TransitionBoundary = 4,
    /// <summary>等到搜索视界末尾（不再行动）。</summary>
    Horizon = 5
}
