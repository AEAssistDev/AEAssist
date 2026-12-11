namespace AEAssist4.ACR.Common;

/// <summary>独立调试面板的单条键值指标。</summary>
public readonly record struct MetricEntry(
    string Label,
    string Value,
    bool Highlight = false);

/// <summary>独立调试面板的单条进度条读数。</summary>
public readonly record struct ProgressEntry(
    string Label,
    float Fraction,
    string? OverlayText = null);

/// <summary>独立调试面板的单条交互式开关描述。</summary>
public readonly record struct DebugSwitchEntry(
    string Key,
    string Label,
    bool IsOn,
    Action<bool> OnToggle);

/// <summary>
/// 独立调试面板的每帧只读快照容器，复用内部集合与轨迹缓冲区，避免在渲染/读取路径产生额外堆分配。
/// </summary>
public sealed class PriorityDebugSnapshot
{
    private readonly DecisionTraceEntry[] _traceBuffer;

    /// <summary>创建快照容器；<paramref name="traceCapacity"/> 为展示的轨迹上限。</summary>
    public PriorityDebugSnapshot(int traceCapacity = 32)
    {
        if (traceCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(traceCapacity), traceCapacity, "Trace capacity must be positive.");

        _traceBuffer = new DecisionTraceEntry[traceCapacity];
    }

    /// <summary>指标列表。</summary>
    public List<MetricEntry> Metrics { get; } = [];

    /// <summary>进度条列表。</summary>
    public List<ProgressEntry> Bars { get; } = [];

    /// <summary>调试开关列表。</summary>
    public List<DebugSwitchEntry> Switches { get; } = [];

    /// <summary>最近采集到的决策轨迹条数。</summary>
    public int TraceCount { get; private set; }

    /// <summary>最近采集到的决策轨迹切片（按时间从旧到新排列）。</summary>
    public ReadOnlySpan<DecisionTraceEntry> Traces => _traceBuffer.AsSpan(0, TraceCount);

    /// <summary>清空本帧指标、进度条、开关与轨迹计数（保留底层缓冲区容量）。</summary>
    public void Clear()
    {
        Metrics.Clear();
        Bars.Clear();
        Switches.Clear();
        TraceCount = 0;
    }

    /// <summary>从 <see cref="DecisionTraceRing"/> 零堆分配拷贝最新决策轨迹到内部缓冲区。</summary>
    public int CaptureTrace(DecisionTraceRing? ring)
    {
        TraceCount = ReadTrace(ring, _traceBuffer);
        return TraceCount;
    }

    /// <summary>零堆分配从 <see cref="DecisionTraceRing"/> 拷贝最新决策轨迹到调用方缓冲区。</summary>
    public static int ReadTrace(DecisionTraceRing? ring, Span<DecisionTraceEntry> destination)
        => ring is null ? 0 : ring.CopyTo(destination);
}
