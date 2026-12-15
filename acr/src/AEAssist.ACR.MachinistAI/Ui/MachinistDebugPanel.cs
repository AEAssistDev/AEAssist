using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士调试面板冷路径指标快照。</summary>
internal readonly record struct MachinistDebugMetrics(
    byte Heat,
    byte Battery,
    long OverheatRemainingMs,
    long QueenRemainingMs,
    long WildfireRemainingMs,
    long WildfireCooldownMs,
    long DrillCooldownMs);

/// <summary>
/// 机工士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，实时展示热量与电能进度条、
/// 过热/人偶/野火/钻头状态、近期优先级决策轨迹及采样开关。
/// </summary>
internal sealed class MachinistDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<MachinistDebugMetrics> _monitor;

    /// <summary>静态无分配调试采样委托。</summary>
    internal static readonly Func<ICombatFrame, MachinistDebugMetrics> SampleMetrics = static frame =>
    {
        var gauge = frame.JobGauge?.Machinist;
        var wildfireRemainingMs = frame.CurrentTarget.ObjectId is { } targetId
            ? Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, targetId, MachinistJobFacts.WildfireStatus) ?? 0)
            : 0L;
        if (wildfireRemainingMs == 0 && frame.Encounter.InCombat == true)
        {
            var entries = frame.ExecutionHistory.Entries.Span;
            for (var i = entries.Length - 1; i >= 0; i--)
            {
                ref readonly var entry = ref entries[i];
                if (entry.ActualId == MachinistJobFacts.Wildfire
                    && entry.State == ExecutionHistoryState.Confirmed
                    && entry.ActorObjectId == frame.Player.ObjectId)
                {
                    var atMs = entry.EffectiveAtMs == ExecutionHistoryEntry.UnknownEffectiveAtMs
                        ? entry.OccurredAtMs
                        : entry.EffectiveAtMs;
                    var remaining = atMs + MachinistJobFacts.WildfireDurationMs - frame.Header.SampledAtMs;
                    if (remaining > 0)
                        wildfireRemainingMs = remaining;
                    break;
                }
            }
        }

        return new(
            gauge?.Heat ?? 0,
            gauge?.Battery ?? 0,
            gauge is { IsOverheated: true } ? Math.Max(0, gauge.Value.OverheatRemainingMs) : 0,
            gauge is { IsRobotActive: true } ? Math.Max(0, gauge.Value.RobotRemainingMs) : 0,
            wildfireRemainingMs,
            Math.Max(0, FrameQuery.Action(frame, MachinistActions.Wildfire.Key)?.CooldownRemainingMs ?? 0),
            Math.Max(0, FrameQuery.Action(frame, MachinistActions.Drill.Key)?.CooldownRemainingMs ?? 0));
    };

    /// <summary>创建机工士调试面板实例。</summary>
    public MachinistDebugPanel(AcrDebugMonitor<MachinistDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
    }

    /// <inheritdoc />
    public override string PanelKey => "mch.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.mch.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.mch.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.mch.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.mch.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var metrics = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.mch.debug.bar_heat"),
            Math.Clamp(metrics.Heat / (float)MachinistJobFacts.GaugeMax, 0f, 1f),
            $"{metrics.Heat}/{MachinistJobFacts.GaugeMax}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.mch.debug.bar_battery"),
            Math.Clamp(metrics.Battery / (float)MachinistJobFacts.GaugeMax, 0f, 1f),
            $"{metrics.Battery}/{MachinistJobFacts.GaugeMax}"));

        var overheatText = metrics.OverheatRemainingMs > 0
            ? context.Resolve("ai.mch.debug.active_sec", metrics.OverheatRemainingMs / 1000.0)
            : context.Resolve("ai.mch.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.mch.debug.overheat"), overheatText, metrics.OverheatRemainingMs > 0));

        var queenText = metrics.QueenRemainingMs > 0
            ? context.Resolve("ai.mch.debug.active_sec", metrics.QueenRemainingMs / 1000.0)
            : context.Resolve("ai.mch.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.mch.debug.queen"), queenText, metrics.QueenRemainingMs > 0));

        AddActiveOrCooldownMetric(
            context,
            snapshot,
            "ai.mch.debug.wildfire",
            metrics.WildfireRemainingMs,
            metrics.WildfireCooldownMs,
            "ai.mch.debug.active_sec",
            "ai.mch.debug.ready",
            "ai.mch.debug.cd_sec");

        var drillText = metrics.DrillCooldownMs <= 0
            ? context.Resolve("ai.mch.debug.ready")
            : context.Resolve("ai.mch.debug.cd_sec", metrics.DrillCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.mch.debug.drill"), drillText));

        AddTraceSwitch(context, snapshot, _monitor, "mch-trace-capture", "ai.mch.debug.switch_trace");
    }
}
