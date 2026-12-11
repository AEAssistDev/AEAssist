using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Reaper;

namespace AEAssist.ACR.ReaperAI;

/// <summary>
/// 钐镰客独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示灵魂/魂衣进度条、
/// 虚空魂/夜游魂、死亡烙印、神秘环、暴食与近期决策轨迹。
/// </summary>
internal sealed class ReaperDebugPanel : PriorityDebugPanelBase
{
    private readonly ReaperPolicy _policy;

    /// <summary>创建钐镰客调试面板实例。</summary>
    public ReaperDebugPanel(ReaperPolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "rpr.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.rpr.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.rpr.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.rpr.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.rpr.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.rpr.debug.bar_soul"),
            Math.Clamp(_policy.Soul / (float)ReaperJobFacts.SoulCap, 0f, 1f),
            $"{_policy.Soul}/{ReaperJobFacts.SoulCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.rpr.debug.bar_shroud"),
            Math.Clamp(_policy.Shroud / (float)ReaperJobFacts.ShroudCap, 0f, 1f),
            $"{_policy.Shroud}/{ReaperJobFacts.ShroudCap}"));

        var enshroudText = _policy.EnshroudedRemainingMs > 0
            ? context.Resolve("ai.rpr.debug.enshroud_fmt", _policy.LemureShroud, _policy.VoidShroud, _policy.EnshroudedRemainingMs / 1000.0)
            : context.Resolve("ai.rpr.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.rpr.debug.enshroud"), enshroudText, _policy.EnshroudedRemainingMs > 0));

        var ddText = _policy.DeathsDesignRemainingMs > 0
            ? context.Resolve("ai.rpr.debug.active_sec", _policy.DeathsDesignRemainingMs / 1000.0)
            : context.Resolve("ai.rpr.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.rpr.debug.deaths_design"), ddText, _policy.DeathsDesignRemainingMs > 0));

        string arcaneText;
        bool arcaneHighlight;
        if (_policy.ArcaneCircleRemainingMs > 0)
        {
            arcaneText = context.Resolve("ai.rpr.debug.active_sec", _policy.ArcaneCircleRemainingMs / 1000.0);
            arcaneHighlight = true;
        }
        else if (_policy.ArcaneCircleCooldownMs <= 0)
        {
            arcaneText = context.Resolve("ai.rpr.debug.ready");
            arcaneHighlight = false;
        }
        else
        {
            arcaneText = context.Resolve("ai.rpr.debug.cd_sec", _policy.ArcaneCircleCooldownMs / 1000.0);
            arcaneHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.rpr.debug.arcane_circle"), arcaneText, arcaneHighlight));

        var gluttonyText = _policy.GluttonyCooldownMs <= 0
            ? context.Resolve("ai.rpr.debug.ready")
            : context.Resolve("ai.rpr.debug.cd_sec", _policy.GluttonyCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.rpr.debug.gluttony"), gluttonyText));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.rpr.debug.soul_slice"),
            context.Resolve("ai.rpr.debug.charges_fmt", _policy.SoulSliceCharges)));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "rpr-trace-capture",
            context.Resolve("ai.rpr.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
