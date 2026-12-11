using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine;

// 将宿主的墙钟计算计时器（IComputeClock）暴露给 ACR 包做搜索预算使用：
// Contracts 不引用 Core，故经此桥接；必须注入 IComputeClock 而非 IClock，
// 避免模拟器下虚拟时钟冻结导致搜索预算永远不过期（触发 Exhausted）。
// 仅用于搜索预算，严禁用于调度链时间轴。
[Service(typeof(ICombatRoutineClock))]
public sealed class CombatRoutineClockProvider(IComputeClock clock) : ICombatRoutineClock
{
    /// <summary>宿主启动以来经过的微秒；单调，且**不会被虚拟时间替换**。</summary>
    public long ElapsedMicroseconds => clock.ElapsedMicroseconds;
}
