namespace AEAssist4.Framework.Services;

// 插件级单调时钟（毫秒起点为插件启动）。
// 帧时间轴内统一使用 frame.Header.SampledAtMs；帧外定时器、节流与采样源本身注入 IClock。
public interface IClock
{
    /// <summary>插件启动以来经过的毫秒。单调、不受系统时钟调整影响，日志与诊断里读出来是"启动后 12.3 秒"这种量级。</summary>
    long ElapsedMs { get; }

    /// <summary>插件启动以来经过的微秒，仅用于帧内搜索计算预算；调度链与作者回调仍只认 <c>frame.Header.SampledAtMs</c>。</summary>
    long ElapsedMicroseconds { get; }
}
