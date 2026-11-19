using AEAssist4.CombatRoutine.Contracts;
using Dalamud.Plugin.Services;

namespace AEAssist4.JobPack.Machinist;

// 机工真机读数面的过渡桩：P2 之前一律"读不到量谱"。它存在只是为了 `IJobPack` 的形状完整，
// 让宿主/P1-b 能先接线；真正的 Dalamud 量谱读取与探针在 P2 里实现。
public sealed class MachinistJobClient : IJobClient
{
    /// <summary>过渡桩：当前分区不可读。</summary>
    public bool TryReadGauge(IJobGauges gauges, out JobGaugePayload payload)
    {
        payload = default;
        return false;
    }

    /// <summary>过渡桩：没有钳位上界。</summary>
    public IReadOnlyList<JobGaugeBound> GaugeBounds => [];

    /// <summary>过渡桩：探针不记录任何东西。</summary>
    public IJobProbeTracker CreateProbeTracker() => new NoopProbeTracker();

    /// <summary>过渡桩：时间轴字段一律读不到。</summary>
    public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
    {
        value = 0;
        return false;
    }

    /// <summary>过渡桩：没有调试字段。</summary>
    public IReadOnlyList<JobStatsDebugField> StatsDebugFields => [];
}
