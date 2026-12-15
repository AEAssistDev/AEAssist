using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Viper;
using static AEAssist4.Jobs.Viper.ViperActions;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist.ACR.ViperAI;

/// <summary>蝰蛇剑士调试面板展示用的纯值遥测指标快照。</summary>
internal readonly record struct ViperDebugMetrics(
    byte RattlingCoilStacks,
    byte SerpentOffering,
    byte AnguineTribute,
    long HuntersInstinctRemainingMs,
    long SwiftscaledRemainingMs,
    long ReawakenedRemainingMs,
    long SerpentsIreCooldownMs,
    uint VicewinderCharges);

/// <summary>
/// 蝰蛇剑士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示灵力值与飞蛇之魂进度条、
/// 猛袭/疾速、祖灵降临/蛇灵气、强碎灵蛇充能与近期决策轨迹。
/// </summary>
internal sealed class ViperDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<ViperDebugMetrics> _monitor;

    /// <summary>复用静态委托采样单帧蝰蛇剑士调试指标（零堆分配）。</summary>
    public static readonly Func<ICombatFrame, ViperDebugMetrics> Sample = SampleMetrics;

    /// <summary>创建蝰蛇剑士调试面板实例。</summary>
    public ViperDebugPanel(AcrDebugMonitor<ViperDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
    }

    /// <inheritdoc />
    public override string PanelKey => "vpr.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.vpr.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.vpr.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.vpr.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.vpr.debug.switches";

    private static ViperDebugMetrics SampleMetrics(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Viper;
        var playerId = frame.Player.ObjectId;
        return new ViperDebugMetrics(
            RattlingCoilStacks: gauge?.RattlingCoilStacks ?? 0,
            SerpentOffering: gauge?.SerpentOffering ?? 0,
            AnguineTribute: gauge?.AnguineTribute ?? 0,
            HuntersInstinctRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, HuntersInstinctStatus) ?? 0),
            SwiftscaledRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, SwiftscaledStatus) ?? 0),
            ReawakenedRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, ReawakenedStatus) ?? 0),
            SerpentsIreCooldownMs: Math.Max(0, FrameQuery.Action(frame, SerpentsIre.Key)?.CooldownRemainingMs ?? 0),
            VicewinderCharges: FrameQuery.Action(frame, Vicewinder.Key)?.CurrentCharges ?? 0);
    }

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var m = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.vpr.debug.bar_offering"),
            Math.Clamp(m.SerpentOffering / (float)SerpentOfferingCap, 0f, 1f),
            $"{m.SerpentOffering}/{SerpentOfferingCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.vpr.debug.bar_coil"),
            Math.Clamp(m.RattlingCoilStacks / (float)RattlingCoilCap, 0f, 1f),
            $"{m.RattlingCoilStacks}/{RattlingCoilCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.vpr.debug.hunters"),
            m.HuntersInstinctRemainingMs > 0
                ? context.Resolve("ai.vpr.debug.sec", m.HuntersInstinctRemainingMs / 1000.0)
                : context.Resolve("ai.vpr.debug.inactive"),
            m.HuntersInstinctRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.vpr.debug.swiftscaled"),
            m.SwiftscaledRemainingMs > 0
                ? context.Resolve("ai.vpr.debug.sec", m.SwiftscaledRemainingMs / 1000.0)
                : context.Resolve("ai.vpr.debug.inactive"),
            m.SwiftscaledRemainingMs > 0));

        var reawakenText = m.ReawakenedRemainingMs > 0
            ? context.Resolve("ai.vpr.debug.tribute_fmt", m.AnguineTribute, m.ReawakenedRemainingMs / 1000.0)
            : m.SerpentsIreCooldownMs <= 0
                ? context.Resolve("ai.vpr.debug.ready")
                : context.Resolve("ai.vpr.debug.cd_sec", m.SerpentsIreCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.vpr.debug.reawaken"),
            reawakenText,
            m.ReawakenedRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.vpr.debug.vicewinder"),
            context.Resolve("ai.vpr.debug.charges_fmt", m.VicewinderCharges)));

        AddTraceSwitch(context, snapshot, _monitor, "vpr-trace-capture", "ai.vpr.debug.switch_trace");
    }
}
