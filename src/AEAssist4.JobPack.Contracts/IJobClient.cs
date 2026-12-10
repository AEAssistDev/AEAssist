using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

// 一个职业在真机侧的读数面：把宿主的量谱来源转换成契约载荷，并给出调试/时间轴读取所需的字段表。
public interface IJobClient
{
    /// <summary>读本职业量谱；当前分区不可读或形状不认识时返回 false。</summary>
    bool TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload);

    /// <summary>量谱字段的钳位上界（调试面与 UI 条使用）。</summary>
    IReadOnlyList<JobGaugeBound> GaugeBounds { get; }

    /// <summary>为本帧新建一个探针记录器。</summary>
    IJobProbeTracker CreateProbeTracker();

    /// <summary>按时间轴字段名从量谱载荷取一个整数值（时间轴条件求值用）。</summary>
    bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value);

    /// <summary>调试面板要展示的字段表。</summary>
    IReadOnlyList<JobStatsDebugField> StatsDebugFields { get; }

    /// <summary>开启盾姿的动作和常驻状态；没有盾姿时返回 null。</summary>
    (uint ActionId, uint StatusId)? TankStance => null;

    /// <summary>时间轴 `jobGauge` 条件可查询的字段名集合。</summary>
    IReadOnlyList<string> TimelineGaugeFields => [];
}

// 一个量谱字段的钳位上界：FieldId 为强类型字段标识，Field 为诊断日志展示名。
public sealed record JobGaugeBound(SimulatedGaugeFieldId FieldId, string Field, int Max);

// 调试面板的一行：key 是展示名，Read 从载荷里取值（取不到给 null）。
public sealed record JobStatsDebugField(string Key, Func<JobGaugePayload, object?> Read);
