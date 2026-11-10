using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine;

// 把 Core 的**计算时钟**暴露成 ACR 包能拿到的只读面。
//
// 为什么需要这一层而不是让包直接用 `IClock`：`AEAssist4.CombatRoutine.Contracts` 不引用 Core，
// 包只依赖契约程序集，`IClock` 对它不可见。这个 provider 就是那座桥——形状照
// `CombatTimelineProvider` 抄：主构造器注入 Core 服务、`public sealed`、根命名空间。
//
// **服务的是搜索预算，不是调度链时间轴。** `Modules/CombatRoutine/AGENTS.md` 那条
// "调度链的时间只来自帧、不注入 IClock"一个字都没有松：这条路径只回答"这次搜索还能花多久"，
// 不回答"现在是什么时候"。拿它当帧时间戳用，会让同一帧里的两次读数不一致。
//
// **注入的是 `IComputeClock` 而不是 `IClock`，这是本类唯一容易读错的地方。**
// `IClock` 是环境时基，模拟器会整体换成只随 `world.Advance()` 前进的虚拟时钟；
// 一次 `PlanDeadlineSearch.Run` 内部时钟读数恒定 ⇒ `PlanDeadline.IsExpired` 恒假 ⇒
// `Deadline` 这一档结构上不可达，搜索会把前沿吃穿才回来，而读数表现为 `stop=Exhausted`。
// 接错不会报错，只会让搜索把前沿吃穿才回来：读数表现为 `stop=Exhausted`，与"问题很小"同形。
// 计算预算必须来自**任何环境都不替换**的那个时钟，见 `Framework/Services/IComputeClock.cs`。
[Service(typeof(ICombatRoutineClock))]
public sealed class CombatRoutineClockProvider(IComputeClock clock) : ICombatRoutineClock
{
    /// <summary>宿主启动以来经过的微秒；单调，且**不会被虚拟时间替换**。</summary>
    public long ElapsedMicroseconds => clock.ElapsedMicroseconds;
}
