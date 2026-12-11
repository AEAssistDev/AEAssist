using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Machinist;

namespace AEAssist.ACR.MachinistAI;

/// <summary>
/// 机工士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，实时展示热量与电能进度条、
/// 过热/人偶/野火/钻头状态、近期优先级决策轨迹及采样开关。
/// </summary>
internal sealed class MachinistDebugPanel : PriorityDebugPanelBase
{
    private readonly MachinistPolicy _policy;

    /// <summary>创建机工士调试面板实例。</summary>
    public MachinistDebugPanel(MachinistPolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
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
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.mch.debug.bar_heat"),
            Math.Clamp(_policy.Heat / (float)MachinistJobFacts.GaugeMax, 0f, 1f),
            $"{_policy.Heat}/{MachinistJobFacts.GaugeMax}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.mch.debug.bar_battery"),
            Math.Clamp(_policy.Battery / (float)MachinistJobFacts.GaugeMax, 0f, 1f),
            $"{_policy.Battery}/{MachinistJobFacts.GaugeMax}"));

        var overheatText = _policy.OverheatRemainingMs > 0
            ? context.Resolve("ai.mch.debug.active_sec", _policy.OverheatRemainingMs / 1000.0)
            : context.Resolve("ai.mch.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.mch.debug.overheat"), overheatText, _policy.OverheatRemainingMs > 0));

        var queenText = _policy.QueenRemainingMs > 0
            ? context.Resolve("ai.mch.debug.active_sec", _policy.QueenRemainingMs / 1000.0)
            : context.Resolve("ai.mch.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.mch.debug.queen"), queenText, _policy.QueenRemainingMs > 0));

        string wildfireText;
        bool wildfireHighlight;
        if (_policy.WildfireRemainingMs > 0)
        {
            wildfireText = context.Resolve("ai.mch.debug.active_sec", _policy.WildfireRemainingMs / 1000.0);
            wildfireHighlight = true;
        }
        else if (_policy.WildfireCooldownMs <= 0)
        {
            wildfireText = context.Resolve("ai.mch.debug.ready");
            wildfireHighlight = false;
        }
        else
        {
            wildfireText = context.Resolve("ai.mch.debug.cd_sec", _policy.WildfireCooldownMs / 1000.0);
            wildfireHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.mch.debug.wildfire"), wildfireText, wildfireHighlight));

        var drillText = _policy.DrillCooldownMs <= 0
            ? context.Resolve("ai.mch.debug.ready")
            : context.Resolve("ai.mch.debug.cd_sec", _policy.DrillCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.mch.debug.drill"), drillText));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "mch-trace-capture",
            context.Resolve("ai.mch.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
