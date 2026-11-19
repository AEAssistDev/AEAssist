namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 状态七组 + 版本的位标记。用于"这个状态里哪几组还是未知"这类诊断：
/// 只有 oracle 用到的那几组有真实读数，其余组必须以"未知"显式存在，
/// 不能靠"字段是 0"含糊过去（<c>docs/contracts/planner-v1.md</c> "状态"）。
/// </summary>
[Flags]
public enum PlannerStateGroups : ushort
{
    /// <summary>没有任何组未知。</summary>
    None = 0,
    /// <summary>自己组：GCD/动画锁/读条/资源/连击。</summary>
    Self = 1 << 0,
    /// <summary>状态组：buff/proc/DoT。</summary>
    Statuses = 1 << 1,
    /// <summary>复唱组/充能。</summary>
    Recasts = 1 << 2,
    /// <summary>执行组：在途动作与三时刻。</summary>
    Execution = 1 << 3,
    /// <summary>生存组：HP/护盾/减伤/免疫/死亡。</summary>
    Survival = 1 << 4,
    /// <summary>每个敌人组。</summary>
    Enemies = 1 << 5,
    /// <summary>环境组：阶段/可攻击区间/伤害事件/战斗终点。</summary>
    Environment = 1 << 6
}
