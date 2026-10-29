using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine;

// 把 Core 的 IClock 暴露成 ACR 包能拿到的只读面。
//
// 为什么需要这一层而不是让包直接用 IClock：`AEAssist4.CombatRoutine.Contracts` 不引用 Core，
// 包只依赖契约程序集，`IClock` 对它不可见。这个 provider 就是那座桥——形状照
// `CombatTimelineProvider` 抄：主构造器注入 Core 服务、`public sealed`、根命名空间。
//
// **服务的是搜索预算，不是调度链时间轴。** `Modules/CombatRoutine/AGENTS.md` 那条
// "调度链的时间只来自帧、不注入 IClock"一个字都没有松：这条路径只回答"这次搜索还能花多久"，
// 不回答"现在是什么时候"。拿它当帧时间戳用，会让同一帧里的两次读数不一致。
[Service(typeof(ICombatRoutineClock))]
public sealed class CombatRoutineClockProvider(IClock clock) : ICombatRoutineClock
{
    public long ElapsedMicroseconds => clock.ElapsedMicroseconds;
}
