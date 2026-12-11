using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Pictomancer;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>
/// 绘灵法师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示调色板/白画颜料进度、
/// 画布/肖像、星空窗口与减色混合状态，以及近期决策轨迹。
/// </summary>
internal sealed class PictomancerDebugPanel : PriorityDebugPanelBase
{
    private readonly PictomancerPolicy _policy;

    /// <summary>创建绘灵法师调试面板实例。</summary>
    public PictomancerDebugPanel(PictomancerPolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "pct.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.pct.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.pct.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.pct.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.pct.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.pct.debug.bar_palette"),
            Math.Clamp(_policy.PaletteGauge / (float)PictomancerJobFacts.PaletteCap, 0f, 1f),
            $"{_policy.PaletteGauge}/{PictomancerJobFacts.PaletteCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.pct.debug.bar_paint"),
            Math.Clamp(_policy.PaintCharges / (float)PictomancerJobFacts.PaintCap, 0f, 1f),
            $"{_policy.PaintCharges}/{PictomancerJobFacts.PaintCap}"));

        string starryText;
        bool starryHighlight;
        if (_policy.StarryRemainingMs > 0)
        {
            starryText = context.Resolve("ai.pct.debug.active_sec", _policy.StarryRemainingMs / 1000.0);
            starryHighlight = true;
        }
        else if (_policy.StarryCooldownMs <= 0)
        {
            starryText = context.Resolve("ai.pct.debug.ready");
            starryHighlight = false;
        }
        else
        {
            starryText = context.Resolve("ai.pct.debug.cd_sec", _policy.StarryCooldownMs / 1000.0);
            starryHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.pct.debug.starry"), starryText, starryHighlight));

        var creatureReady = (_policy.CanvasFlags & PictomancerJobFacts.CreatureCanvas) != 0;
        var weaponReady = (_policy.CanvasFlags & PictomancerCanvasFlags.Weapon) != 0;
        var landscapeReady = (_policy.CanvasFlags & PictomancerCanvasFlags.Landscape) != 0;
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.pct.debug.canvases"),
            context.Resolve(
                "ai.pct.debug.canvases_fmt",
                creatureReady ? 1 : 0,
                weaponReady ? 1 : 0,
                landscapeReady ? 1 : 0)));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.pct.debug.subtractive"),
            context.Resolve(_policy.SubtractiveActive ? "ai.pct.debug.state_on" : "ai.pct.debug.state_off"),
            _policy.SubtractiveActive));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "pct-trace-capture",
            context.Resolve("ai.pct.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
