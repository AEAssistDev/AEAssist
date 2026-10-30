namespace AEAssist4.Framework.Services;

// **计算时钟**：回答"这次计算还能花多久"，与"现在是什么时候"无关。
//
// 为什么需要它与 `IClock` 分开：`IClock` 是**环境时基**，模拟器会把它整体换成一个
// 只随 `world.Advance()` 前进的虚拟时钟（`SimulatorEnvironment.Face` 里 `IClock` 那一行）。
// 那对帧时间轴是对的——一场战斗的时间就该由世界决定。但对搜索预算是致命的：
// 一次 `PlanDeadlineSearch.Run` 内部，虚拟时钟的读数恒为常量，于是
// `remaining = budget − 0` 永远为正、`PlanDeadline.IsExpired` 恒假、`Deadline` 这一档
// **结构上不可达**，搜索会把前沿吃穿才回来，而读数上表现为 `stop=Exhausted`——
// 与"问题很小、一帧就搜完了"完全同形。
//
// 所以这两个问题必须由两个服务回答，而不是一个：
//   · 帧时间轴 → `frame.Header.SampledAtMs`（调度链、计划推进、作者回调）；
//   · 计算预算 → 本接口（真实单调时间，**任何环境都不替换**）。
//
// 实现只有一个：`Clock`（全仓唯一允许直接取时间的类型，AEAS0008 白名单）。
// 同一个 `Stopwatch` 实例同时以两个服务身份注册：`IClock` 可被环境替换，本接口不会。
public interface IComputeClock
{
    /// <summary>插件启动以来经过的微秒。单调，不受系统时钟调整影响。</summary>
    long ElapsedMicroseconds { get; }
}
