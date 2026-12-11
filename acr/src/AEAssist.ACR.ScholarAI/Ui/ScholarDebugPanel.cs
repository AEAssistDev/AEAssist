using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Scholar;

namespace AEAssist.ACR.ScholarAI;

/// <summary>
/// 学者独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示以太超流/异想以太/炽天召唤进度条、
/// 连环计/埋伏之毒/炽天附体/MP 状态与近期优先级决策轨迹。
/// </summary>
internal sealed class ScholarDebugPanel : PriorityDebugPanelBase
{
    private readonly ScholarPolicy _policy;

    /// <summary>创建学者调试面板实例。</summary>
    public ScholarDebugPanel(ScholarPolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "sch.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.sch.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.sch.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.sch.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.sch.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var aetherFraction = Math.Clamp(_policy.Aetherflow / (float)ScholarJobFacts.AetherflowCap, 0f, 1f);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.sch.debug.bar_aetherflow"),
            aetherFraction,
            $"{_policy.Aetherflow}/{ScholarJobFacts.AetherflowCap}"));

        var fairyFraction = Math.Clamp(_policy.FairyGauge / (float)ScholarJobFacts.FairyGaugeCap, 0f, 1f);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.sch.debug.bar_fairy"),
            fairyFraction,
            $"{_policy.FairyGauge}/{ScholarJobFacts.FairyGaugeCap}"));

        var seraphFraction = Math.Clamp(_policy.SeraphRemainingMs / (float)ScholarJobFacts.SeraphMaxDurationMs, 0f, 1f);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.sch.debug.bar_seraph"),
            seraphFraction,
            $"{_policy.SeraphRemainingMs / 1000.0:F1}s/{ScholarJobFacts.SeraphMaxDurationMs / 1000.0:F0}s"));

        var aetherText = _policy.AetherflowCooldownMs <= 0
            ? context.Resolve("ai.sch.debug.ready")
            : context.Resolve("ai.sch.debug.cd_sec", _policy.AetherflowCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sch.debug.aetherflow_cd"),
            aetherText,
            _policy.AetherflowCooldownMs <= 0));

        string chainText;
        bool chainHighlight;
        if (_policy.ChainRemainingMs > 0)
        {
            chainText = context.Resolve("ai.sch.debug.active_sec", _policy.ChainRemainingMs / 1000.0);
            chainHighlight = true;
        }
        else if (_policy.ChainCooldownMs <= 0)
        {
            chainText = context.Resolve("ai.sch.debug.ready");
            chainHighlight = false;
        }
        else
        {
            chainText = context.Resolve("ai.sch.debug.cd_sec", _policy.ChainCooldownMs / 1000.0);
            chainHighlight = false;
        }

        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.sch.debug.chain"), chainText, chainHighlight));
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sch.debug.impact_imminent"),
            context.Resolve(_policy.ImpactImminent ? "ai.sch.debug.ready" : "ai.sch.debug.inactive"),
            _policy.ImpactImminent));
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sch.debug.seraphism"),
            context.Resolve(_policy.SeraphismActive ? "ai.sch.debug.ready" : "ai.sch.debug.inactive"),
            _policy.SeraphismActive));
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sch.debug.mp"),
            $"{_policy.PlayerMp}/10000"));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "sch-trace-capture",
            context.Resolve("ai.sch.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
