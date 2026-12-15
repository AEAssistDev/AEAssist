using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Pictomancer;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>绘灵法师调试面板冷路径指标快照。</summary>
internal readonly record struct PictomancerDebugMetrics(
    byte PaletteGauge,
    byte PaintCharges,
    PictomancerCanvasFlags CanvasFlags,
    long StarryRemainingMs,
    long StarryCooldownMs,
    bool SubtractiveActive);

/// <summary>
/// 绘灵法师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示调色板/白画颜料进度、
/// 画布/肖像、星空窗口与减色混合状态，以及近期决策轨迹。
/// </summary>
internal sealed class PictomancerDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<PictomancerDebugMetrics> _monitor;

    /// <summary>静态无分配调试采样委托。</summary>
    internal static readonly Func<ICombatFrame, PictomancerDebugMetrics> SampleMetrics = static frame =>
    {
        var gauge = frame.JobGauge?.Pictomancer;
        var starryRemaining = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, PictomancerJobFacts.Starry) ?? 0);
        var starryCooldown = Math.Max(0, FrameQuery.Action(frame, PictomancerActions.StarryMuse.Key)?.CooldownRemainingMs ?? 0);
        var subtractive = FrameQuery.Status(frame, frame.Player.ObjectId, PictomancerJobFacts.Subtractive) is { SourceObjectId: var src }
            && src == frame.Player.ObjectId;
        return new(
            gauge?.Palette ?? 0,
            gauge?.Paint ?? 0,
            gauge?.CanvasFlags ?? PictomancerCanvasFlags.None,
            starryRemaining,
            starryCooldown,
            subtractive);
    };

    /// <summary>创建绘灵法师调试面板实例。</summary>
    public PictomancerDebugPanel(AcrDebugMonitor<PictomancerDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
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
        var metrics = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.pct.debug.bar_palette"),
            Math.Clamp(metrics.PaletteGauge / (float)PictomancerJobFacts.PaletteCap, 0f, 1f),
            $"{metrics.PaletteGauge}/{PictomancerJobFacts.PaletteCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.pct.debug.bar_paint"),
            Math.Clamp(metrics.PaintCharges / (float)PictomancerJobFacts.PaintCap, 0f, 1f),
            $"{metrics.PaintCharges}/{PictomancerJobFacts.PaintCap}"));

        AddActiveOrCooldownMetric(
            context,
            snapshot,
            "ai.pct.debug.starry",
            metrics.StarryRemainingMs,
            metrics.StarryCooldownMs,
            "ai.pct.debug.active_sec",
            "ai.pct.debug.ready",
            "ai.pct.debug.cd_sec");

        var creatureReady = (metrics.CanvasFlags & PictomancerJobFacts.CreatureCanvas) != 0;
        var weaponReady = (metrics.CanvasFlags & PictomancerCanvasFlags.Weapon) != 0;
        var landscapeReady = (metrics.CanvasFlags & PictomancerCanvasFlags.Landscape) != 0;
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.pct.debug.canvases"),
            context.Resolve(
                "ai.pct.debug.canvases_fmt",
                creatureReady ? 1 : 0,
                weaponReady ? 1 : 0,
                landscapeReady ? 1 : 0)));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.pct.debug.subtractive"),
            context.Resolve(metrics.SubtractiveActive ? "ai.pct.debug.state_on" : "ai.pct.debug.state_off"),
            metrics.SubtractiveActive));

        AddTraceSwitch(context, snapshot, _monitor, "pct-trace-capture", "ai.pct.debug.switch_trace");
    }
}
