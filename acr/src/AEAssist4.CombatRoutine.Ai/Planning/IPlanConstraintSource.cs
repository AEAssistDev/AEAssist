namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 约束的生产者：把玩家输入 / 时间轴 / 规划器推导变成一组带绝对时刻的 <see cref="PlanConstraint"/>。
/// 时间一律用绝对时刻而不是剩余量——剩余量在暂停、重载、时间倒退时会被重新锚定。
/// </summary>
public interface IPlanConstraintSource
{
    /// <summary>生产者身份，写进每条约束的 <see cref="PlanConstraint.Source"/>。</summary>
    string SourceName { get; }

    /// <summary>
    /// 把此刻仍然有效的约束写进 <paramref name="destination"/>，返回写入条数；过期清理由 <see cref="PlanConstraintSet.RemoveExpired"/> 负责。
    /// 表满且无可淘汰时**必须**通过 <paramref name="full"/> 报出，不许静默跳过——少一条约束的症状是某个限制忽然不生效。
    /// </summary>
    int Contribute(long nowMs, PlanConstraintSet destination, out int full);
}
