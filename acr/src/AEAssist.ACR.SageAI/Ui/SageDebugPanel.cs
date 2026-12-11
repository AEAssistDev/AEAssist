using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Sage;

namespace AEAssist.ACR.SageAI;

/// <summary>
/// 贤者独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示蛇胆与蛇刺进度条、
/// 均衡/心关/发炎/心神风息/MP 状态及近期优先级决策轨迹。
/// </summary>
internal sealed class SageDebugPanel : PriorityDebugPanelBase
{
    private readonly SagePolicy _policy;

    /// <summary>创建贤者调试面板实例。</summary>
    public SageDebugPanel(SagePolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "sge.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.sge.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.sge.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.sge.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.sge.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var gallFraction = Math.Clamp(_policy.Addersgall / (float)SageJobFacts.AddersgallCap, 0f, 1f);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.sge.debug.bar_addersgall"),
            gallFraction,
            $"{_policy.Addersgall}/{SageJobFacts.AddersgallCap} ({_policy.AddersgallTimerMs / 1000.0:F1}s)"));

        var stingFraction = Math.Clamp(_policy.Addersting / (float)SageJobFacts.AdderstingCap, 0f, 1f);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.sge.debug.bar_addersting"),
            stingFraction,
            $"{_policy.Addersting}/{SageJobFacts.AdderstingCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sge.debug.eukrasia"),
            context.Resolve(_policy.EukrasiaActive ? "ai.sge.debug.active" : "ai.sge.debug.inactive"),
            _policy.EukrasiaActive));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sge.debug.kardia"),
            context.Resolve(_policy.HasKardia ? "ai.sge.debug.assigned" : "ai.sge.debug.missing"),
            _policy.HasKardia));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sge.debug.phlegma"),
            _policy.PhlegmaCharges >= 2
                ? context.Resolve("ai.sge.debug.charges_full", _policy.PhlegmaCharges)
                : context.Resolve("ai.sge.debug.charges_fmt", _policy.PhlegmaCharges, _policy.PhlegmaNextChargeMs / 1000.0),
            _policy.PhlegmaCharges >= 2));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sge.debug.psyche"),
            _policy.PsycheCooldownMs <= 0
                ? context.Resolve("ai.sge.debug.ready")
                : context.Resolve("ai.sge.debug.cd_sec", _policy.PsycheCooldownMs / 1000.0),
            _policy.PsycheCooldownMs <= 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sge.debug.mp"),
            $"{_policy.PlayerMp}/10000"));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "sge-trace-capture",
            context.Resolve("ai.sge.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
