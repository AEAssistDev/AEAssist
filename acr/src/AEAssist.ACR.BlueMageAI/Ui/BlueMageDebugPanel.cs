using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.BlueMage;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>青魔法师调试面板冷路径指标快照。</summary>
internal readonly record struct BlueMageDebugMetrics(
    bool WaxingActive,
    bool WaningActive,
    long WaxingRemainingMs,
    long NightbloomCooldownMs,
    int SurpanakhaCharges,
    int WingedStacks,
    int PlayerMp);

/// <summary>
/// 青魔法师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示月之笛窗口状态、
/// 月下彼岸花冷却、穿甲散弹充能、断罪飞翔层数、MP 与近期优先级决策轨迹。
/// </summary>
internal sealed class BlueMageDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<BlueMageDebugMetrics> _monitor;

    /// <summary>静态无分配调试采样委托。</summary>
    internal static readonly Func<ICombatFrame, BlueMageDebugMetrics> SampleMetrics = static frame =>
    {
        var playerId = frame.Player.ObjectId;
        var waxingRemaining = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, BlueMageJobFacts.WaxingNocturneStatus) ?? 0);
        var waning = FrameQuery.Status(frame, playerId, BlueMageJobFacts.WaningNocturneStatus) is { SourceObjectId: var src }
            && src == playerId;
        return new(
            waxingRemaining > 0,
            waning,
            waxingRemaining,
            Math.Max(0, FrameQuery.Action(frame, BlueMageActions.Nightbloom.Key)?.CooldownRemainingMs ?? 0),
            FrameQuery.Action(frame, BlueMageActions.Surpanakha.Key)?.CurrentCharges ?? 0,
            FrameQuery.Status(frame, playerId, BlueMageJobFacts.WingedReprobationStatus)?.Stacks ?? 0,
            (int)(frame.Player.CurrentMp ?? 0));
    };

    /// <summary>创建青魔法师调试面板实例。</summary>
    public BlueMageDebugPanel(AcrDebugMonitor<BlueMageDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
    }

    /// <inheritdoc />
    public override string PanelKey => "blu.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.blu.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.blu.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.blu.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.blu.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var metrics = _monitor.Metrics;
        string fluteText;
        bool fluteHighlight;
        if (metrics.WaxingActive)
        {
            fluteText = context.Resolve("ai.blu.debug.waxing_sec", metrics.WaxingRemainingMs / 1000.0);
            fluteHighlight = true;
        }
        else if (metrics.WaningActive)
        {
            fluteText = context.Resolve("ai.blu.debug.waning");
            fluteHighlight = true;
        }
        else
        {
            fluteText = context.Resolve("ai.blu.debug.ready");
            fluteHighlight = false;
        }

        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.blu.debug.moon_flute"), fluteText, fluteHighlight));

        var nightbloomText = metrics.NightbloomCooldownMs <= 0
            ? context.Resolve("ai.blu.debug.ready")
            : context.Resolve("ai.blu.debug.cd_sec", metrics.NightbloomCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.blu.debug.nightbloom"), nightbloomText, metrics.NightbloomCooldownMs <= 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.blu.debug.surpanakha"),
            $"{metrics.SurpanakhaCharges}/4"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.blu.debug.winged"),
            $"{metrics.WingedStacks}/4"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.blu.debug.bar_mp"),
            Math.Clamp(metrics.PlayerMp / 10_000f, 0f, 1f),
            $"{metrics.PlayerMp}/10000"));

        AddTraceSwitch(context, snapshot, _monitor, "blu-trace-capture", "ai.blu.debug.switch_trace");
    }
}
