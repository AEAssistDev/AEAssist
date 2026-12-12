using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Machinist;

// 机工真机读数面：从宿主给的量谱来源里读当前机工量谱，装成契约载荷。
// 机工现网诊断没有钳位上界（越界计数只有诗人有），所以 `GaugeBounds` 为空；
// 探针输出 AoE 诊断行（`mchAoe`），时间轴/调试字段尚未定义，保持空实现。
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

    /// <summary>AoE 诊断行的 tracker；每探针一个实例，包本身无状态。</summary>
    public IJobProbeTracker CreateProbeTracker() => new MachinistProbeTracker();

    /// <summary>时间轴 `jobGauge` 字段一律读不到：机工没有声明过这类字段。</summary>
    public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
    {
        value = 0;
        return false;
    }

    /// <summary>没有调试面板字段：机工的量谱还没有进调试面板。</summary>
    public IReadOnlyList<JobStatsDebugField> StatsDebugFields => [];
}
