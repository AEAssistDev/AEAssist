using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Reaper;
using static AEAssist4.Jobs.Reaper.ReaperActions;
using static AEAssist4.Jobs.Reaper.ReaperJobFacts;

namespace AEAssist.ACR.ReaperAI;

/// <summary>钐镰客调试面板展示用的纯值遥测指标快照。</summary>
internal readonly record struct ReaperDebugMetrics(
    byte Soul,
    byte Shroud,
    byte VoidShroud,
    byte LemureShroud,
    long EnshroudedRemainingMs,
    long DeathsDesignRemainingMs,
    long ArcaneCircleRemainingMs,
    long ArcaneCircleCooldownMs,
    long GluttonyCooldownMs,
    uint SoulSliceCharges);

/// <summary>
/// 钐镰客独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示灵魂/魂衣进度条、
/// 虚空魂/夜游魂、死亡烙印、神秘环、暴食与近期决策轨迹。
/// </summary>
internal sealed class ReaperDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<ReaperDebugMetrics> _monitor;

    /// <summary>复用静态委托采样单帧钐镰客调试指标（零堆分配）。</summary>
    public static readonly Func<ICombatFrame, ReaperDebugMetrics> Sample = SampleMetrics;

    /// <summary>创建钐镰客调试面板实例。</summary>
    public ReaperDebugPanel(AcrDebugMonitor<ReaperDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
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

    private static ReaperDebugMetrics SampleMetrics(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Reaper;
        return new ReaperDebugMetrics(
            Soul: gauge?.Soul ?? 0,
            Shroud: gauge?.Shroud ?? 0,
            VoidShroud: gauge?.VoidShroud ?? 0,
            LemureShroud: gauge?.LemureShroud ?? 0,
            EnshroudedRemainingMs: Math.Max(0, gauge?.EnshroudedRemainingMs ?? 0),
            DeathsDesignRemainingMs: TargetQuery.TryAttackTarget(frame, out var target, out _)
                ? Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, DeathsDesignStatus) ?? 0)
                : 0,
            ArcaneCircleRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, ArcaneCircleStatus) ?? 0),
            ArcaneCircleCooldownMs: Math.Max(0, FrameQuery.Action(frame, ArcaneCircle.Key)?.CooldownRemainingMs ?? 0),
            GluttonyCooldownMs: Math.Max(0, FrameQuery.Action(frame, Gluttony.Key)?.CooldownRemainingMs ?? 0),
            SoulSliceCharges: FrameQuery.Action(frame, SoulSlice.Key)?.CurrentCharges ?? 0);
    }

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var m = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.rpr.debug.bar_soul"),
            Math.Clamp(m.Soul / (float)SoulCap, 0f, 1f),
            $"{m.Soul}/{SoulCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.rpr.debug.bar_shroud"),
            Math.Clamp(m.Shroud / (float)ShroudCap, 0f, 1f),
            $"{m.Shroud}/{ShroudCap}"));

        var enshroudText = m.EnshroudedRemainingMs > 0
            ? context.Resolve("ai.rpr.debug.enshroud_fmt", m.LemureShroud, m.VoidShroud, m.EnshroudedRemainingMs / 1000.0)
            : context.Resolve("ai.rpr.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.rpr.debug.enshroud"), enshroudText, m.EnshroudedRemainingMs > 0));

        var ddText = m.DeathsDesignRemainingMs > 0
            ? context.Resolve("ai.rpr.debug.active_sec", m.DeathsDesignRemainingMs / 1000.0)
            : context.Resolve("ai.rpr.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.rpr.debug.deaths_design"), ddText, m.DeathsDesignRemainingMs > 0));

        AddActiveOrCooldownMetric(context, snapshot, "ai.rpr.debug.arcane_circle", m.ArcaneCircleRemainingMs, m.ArcaneCircleCooldownMs,
            "ai.rpr.debug.active_sec", "ai.rpr.debug.ready", "ai.rpr.debug.cd_sec");

        var gluttonyText = m.GluttonyCooldownMs <= 0
            ? context.Resolve("ai.rpr.debug.ready")
            : context.Resolve("ai.rpr.debug.cd_sec", m.GluttonyCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.rpr.debug.gluttony"), gluttonyText));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.rpr.debug.soul_slice"),
            context.Resolve("ai.rpr.debug.charges_fmt", m.SoulSliceCharges)));

        AddTraceSwitch(context, snapshot, _monitor, "rpr-trace-capture", "ai.rpr.debug.switch_trace");
    }
}
