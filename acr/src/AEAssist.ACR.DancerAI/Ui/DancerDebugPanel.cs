using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Dancer;

namespace AEAssist.ACR.DancerAI;

/// <summary>舞者调试面板冷路径指标快照。</summary>
internal readonly record struct DancerDebugMetrics(
    byte Esprit,
    byte Feathers,
    byte CompletedSteps,
    bool IsDancing,
    uint NextStepActionId,
    bool HasDancePartner,
    long StandardFinishRemainingMs,
    long TechnicalFinishRemainingMs,
    long TechnicalStepCooldownMs,
    long DevilmentRemainingMs,
    long DevilmentCooldownMs,
    long FlourishCooldownMs);

/// <summary>
/// 舞者独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示伶俐与幻扇进度、
/// 标准/技巧舞步与进攻之探戈状态、舞伴与近期优先级决策轨迹。
/// </summary>
internal sealed class DancerDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<DancerDebugMetrics> _monitor;

    /// <summary>静态无分配调试采样委托。</summary>
    internal static readonly Func<ICombatFrame, DancerDebugMetrics> SampleMetrics = static frame =>
    {
        var gauge = frame.JobGauge?.Dancer;
        var playerId = frame.Player.ObjectId;
        return new(
            gauge?.Esprit ?? 0,
            gauge?.Feathers ?? 0,
            gauge?.CompletedSteps ?? 0,
            gauge?.IsDancing ?? false,
            gauge?.NextStepActionId ?? 0,
            FrameQuery.Status(frame, playerId, DancerJobFacts.ClosedPositionStatus) is { SourceObjectId: var src }
                && src == playerId,
            Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, DancerJobFacts.StandardFinishStatus) ?? 0),
            Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, DancerJobFacts.TechnicalFinishStatus) ?? 0),
            Math.Max(0, FrameQuery.Action(frame, DancerActions.TechnicalStep.Key)?.CooldownRemainingMs ?? 0),
            Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, DancerJobFacts.DevilmentStatus) ?? 0),
            Math.Max(0, FrameQuery.Action(frame, DancerActions.Devilment.Key)?.CooldownRemainingMs ?? 0),
            Math.Max(0, FrameQuery.Action(frame, DancerActions.Flourish.Key)?.CooldownRemainingMs ?? 0));
    };

    /// <summary>创建舞者调试面板实例。</summary>
    public DancerDebugPanel(AcrDebugMonitor<DancerDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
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
        var metrics = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.dnc.debug.bar_esprit"),
            Math.Clamp(metrics.Esprit / (float)DancerJobFacts.EspritCap, 0f, 1f),
            $"{metrics.Esprit}/{DancerJobFacts.EspritCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.dnc.debug.bar_feathers"),
            Math.Clamp(metrics.Feathers / (float)DancerJobFacts.FeatherCap, 0f, 1f),
            $"{metrics.Feathers}/{DancerJobFacts.FeatherCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.dnc.debug.partner"),
            context.Resolve(metrics.HasDancePartner ? "ai.dnc.debug.partner_active" : "ai.dnc.debug.partner_none"),
            metrics.HasDancePartner));

        var danceText = metrics.IsDancing
            ? context.Resolve("ai.dnc.debug.dancing_fmt", metrics.CompletedSteps, metrics.NextStepActionId)
            : context.Resolve("ai.dnc.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.dnc.debug.dance"), danceText, metrics.IsDancing));

        var stdText = metrics.StandardFinishRemainingMs > 0
            ? context.Resolve("ai.dnc.debug.active_sec", metrics.StandardFinishRemainingMs / 1000.0)
            : context.Resolve("ai.dnc.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.dnc.debug.standard"), stdText, metrics.StandardFinishRemainingMs > 0));

        AddActiveOrCooldownMetric(
            context,
            snapshot,
            "ai.dnc.debug.technical",
            metrics.TechnicalFinishRemainingMs,
            metrics.TechnicalStepCooldownMs,
            "ai.dnc.debug.active_sec",
            "ai.dnc.debug.ready",
            "ai.dnc.debug.cd_sec");

        AddActiveOrCooldownMetric(
            context,
            snapshot,
            "ai.dnc.debug.devilment",
            metrics.DevilmentRemainingMs,
            metrics.DevilmentCooldownMs,
            "ai.dnc.debug.active_sec",
            "ai.dnc.debug.ready",
            "ai.dnc.debug.cd_sec");

        var flourishText = metrics.FlourishCooldownMs <= 0
            ? context.Resolve("ai.dnc.debug.ready")
            : context.Resolve("ai.dnc.debug.cd_sec", metrics.FlourishCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.dnc.debug.flourish"), flourishText));

        AddTraceSwitch(context, snapshot, _monitor, "dnc-trace-capture", "ai.dnc.debug.switch_trace");
    }
}
