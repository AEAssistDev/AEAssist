namespace AEAssist4.Framework.Services;

// 插件级单调时钟。全仓只有一个"现在"，单位毫秒，起点是插件启动，只增不减。
//
// 为什么要有它：几处各取各的时间的话——`Environment.TickCount64`（自开机、15.6ms 粒度）、
// `DateTime.Now`（墙上时钟，会被 NTP/用户/时区回拨）、`Stopwatch.GetTimestamp()`（自开机）。
// 前两个用来看日志和诊断时数字大得没法读，混用还会让"同一件事的两个时间戳"落在不同时间轴上。
//
// 分工（见 Modules/CombatRoutine/AGENTS.md 的同名约定）：
// - **帧时间轴内**（scheduler / plan / attempt / priority / 作者回调）一律用 `frame.Header.SampledAtMs`，
//   那是这个时钟的每帧采样，不要另取一次；
// - **帧外**才注入 `IClock`：定时器堆的 deadline、渲染子进程的节流、帧采样源本身。
public interface IClock
{
    /// <summary>插件启动以来经过的毫秒。单调、不受系统时钟调整影响，日志与诊断里读出来是"启动后 12.3 秒"这种量级。</summary>
    long ElapsedMs { get; }

    /// <summary>
    /// 插件启动以来经过的微秒，与 <see cref="ElapsedMs"/> 同源、同单调。
    /// <para>
    /// 存在的理由只有一个：**帧内的搜索预算**。规划器一次 `Run` 要能在帧中途因为"这一帧的时间用完了"
    /// 而停下来，而帧能提供的唯一时间量 <c>frame.Header.SampledAtMs</c> 在一帧之内是常量——
    /// 用它做时钟，"预算用完了吗"这个判断永远返回"没有"，搜索会跑到前沿空为止。
    /// </para>
    /// <para>
    /// 它**不**替代帧时间戳：调度链、计划推进、作者回调仍然只认 <c>frame.Header.SampledAtMs</c>。
    /// 拿这个读数当"现在是什么时候"会制造出帧内不一致——同一帧里两次读数的差不是零。
    /// </para>
    /// </summary>
    long ElapsedMicroseconds { get; }
}
