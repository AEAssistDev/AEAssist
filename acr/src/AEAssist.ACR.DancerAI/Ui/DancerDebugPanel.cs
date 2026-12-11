using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Dancer;

namespace AEAssist.ACR.DancerAI;

/// <summary>
/// 舞者独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示伶俐与幻扇进度、
/// 标准/技巧舞步与进攻之探戈状态、舞伴与近期优先级决策轨迹。
/// </summary>
internal sealed class DancerDebugPanel : PriorityDebugPanelBase
{
    private readonly DancerPolicy _policy;

    /// <summary>创建舞者调试面板实例。</summary>
    public DancerDebugPanel(DancerPolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "dnc.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.dnc.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.dnc.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.dnc.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.dnc.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.dnc.debug.bar_esprit"),
            Math.Clamp(_policy.Esprit / (float)DancerJobFacts.EspritCap, 0f, 1f),
            $"{_policy.Esprit}/{DancerJobFacts.EspritCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.dnc.debug.bar_feathers"),
            Math.Clamp(_policy.Feathers / (float)DancerJobFacts.FeatherCap, 0f, 1f),
            $"{_policy.Feathers}/{DancerJobFacts.FeatherCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.dnc.debug.partner"),
            context.Resolve(_policy.HasDancePartner ? "ai.dnc.debug.partner_active" : "ai.dnc.debug.partner_none"),
            _policy.HasDancePartner));

        var danceText = _policy.IsDancing
            ? context.Resolve("ai.dnc.debug.dancing_fmt", _policy.CompletedSteps, _policy.NextStepActionId)
            : context.Resolve("ai.dnc.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.dnc.debug.dance"), danceText, _policy.IsDancing));

        var stdText = _policy.StandardFinishRemainingMs > 0
            ? context.Resolve("ai.dnc.debug.active_sec", _policy.StandardFinishRemainingMs / 1000.0)
            : context.Resolve("ai.dnc.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.dnc.debug.standard"), stdText, _policy.StandardFinishRemainingMs > 0));

        string techText;
        bool techHighlight;
        if (_policy.TechnicalFinishRemainingMs > 0)
        {
            techText = context.Resolve("ai.dnc.debug.active_sec", _policy.TechnicalFinishRemainingMs / 1000.0);
            techHighlight = true;
        }
        else if (_policy.TechnicalStepCooldownMs <= 0)
        {
            techText = context.Resolve("ai.dnc.debug.ready");
            techHighlight = false;
        }
        else
        {
            techText = context.Resolve("ai.dnc.debug.cd_sec", _policy.TechnicalStepCooldownMs / 1000.0);
            techHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.dnc.debug.technical"), techText, techHighlight));

        string devText;
        bool devHighlight;
        if (_policy.DevilmentRemainingMs > 0)
        {
            devText = context.Resolve("ai.dnc.debug.active_sec", _policy.DevilmentRemainingMs / 1000.0);
            devHighlight = true;
        }
        else if (_policy.DevilmentCooldownMs <= 0)
        {
            devText = context.Resolve("ai.dnc.debug.ready");
            devHighlight = false;
        }
        else
        {
            devText = context.Resolve("ai.dnc.debug.cd_sec", _policy.DevilmentCooldownMs / 1000.0);
            devHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.dnc.debug.devilment"), devText, devHighlight));

        var flourishText = _policy.FlourishCooldownMs <= 0
            ? context.Resolve("ai.dnc.debug.ready")
            : context.Resolve("ai.dnc.debug.cd_sec", _policy.FlourishCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.dnc.debug.flourish"), flourishText));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "dnc-trace-capture",
            context.Resolve("ai.dnc.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
