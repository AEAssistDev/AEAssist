using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Machinist;

// 机工真机读数面：从宿主给的量谱来源里读当前机工量谱，装成契约载荷。
// 机工现网诊断没有钳位上界（宿主以前只为诗人做越界计数），所以 `GaugeBounds` 为空；
// 探针只有群攻复盘行，时间轴/调试字段尚未定义，保持空实现。
public sealed class MachinistJobClient : IJobClient
{
    /// <summary>读机工量谱；装成 `JobGaugePayload`（SchemaVersion 固定 1）。</summary>
    public bool TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload)
    {
        payload = new(JobGaugeKind.Machinist, 1, null) { Machinist = source.Machinist };
        return true;
    }

    /// <summary>机工没有钳位诊断。</summary>
    public IReadOnlyList<JobGaugeBound> GaugeBounds => [];

    /// <summary>群攻复盘行的 tracker；每探针一只，包本身无状态。</summary>
    public IJobProbeTracker CreateProbeTracker() => new MachinistProbeTracker();

    /// <summary>过渡桩：时间轴字段一律读不到。</summary>
    public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
    {
        value = 0;
        return false;
    }

    /// <summary>过渡桩：没有调试字段。</summary>
    public IReadOnlyList<JobStatsDebugField> StatsDebugFields => [];
}
