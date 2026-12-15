using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs;

/// <summary>职业在真机侧的读数面：将宿主量谱来源转为契约载荷，并提供调试与时间轴查询字段。</summary>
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

    /// <summary>本职业复活技能的规范动作 ID；没有复活技能时返回 null。</summary>
    uint? RaiseActionId => null;
}

/// <summary>量谱字段钳位上界声明（<c>FieldId</c> 为强类型字段标识，<c>Field</c> 为诊断展示名）。</summary>
public sealed record JobGaugeBound(SimulatedGaugeFieldId FieldId, string Field, int Max);

/// <summary>调试面板字段读取条目（<c>Key</c> 为展示名，<c>Read</c> 从载荷取值）。</summary>
public sealed record JobStatsDebugField(string Key, Func<JobGaugePayload, object?> Read);
