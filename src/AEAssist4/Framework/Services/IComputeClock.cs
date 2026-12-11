namespace AEAssist4.Framework.Services;

// 计算预算专用单调时钟：任何环境都不被替换。
// 模拟器会将 IClock 替换为帧内静止的虚拟时钟，若搜索预算共用 IClock 会导致 Deadline 永不触发；
// 因此帧时间轴用 frame.Header.SampledAtMs，计算预算用本接口（与 Clock 共用同一 Stopwatch）。
public interface IComputeClock
{
    /// <summary>插件启动以来经过的微秒。单调，不受系统时钟调整影响。</summary>
    long ElapsedMicroseconds { get; }
}
