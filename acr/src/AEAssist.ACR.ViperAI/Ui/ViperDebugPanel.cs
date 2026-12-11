using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Viper;

namespace AEAssist.ACR.ViperAI;

/// <summary>
/// 蝰蛇剑士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示灵力值与飞蛇之魂进度条、
/// 猛袭/疾速、祖灵降临/蛇灵气、强碎灵蛇充能与近期决策轨迹。
/// </summary>
internal sealed class ViperDebugPanel : PriorityDebugPanelBase
{
    private readonly ViperDebugState _state;

    /// <summary>创建蝰蛇剑士调试面板实例。</summary>
    public ViperDebugPanel(ViperDebugState state)
        : base(traceCapacity: 24)
    {
        _state = state;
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

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.vpr.debug.bar_offering"),
            Math.Clamp(_state.SerpentOffering / (float)ViperJobFacts.SerpentOfferingCap, 0f, 1f),
            $"{_state.SerpentOffering}/{ViperJobFacts.SerpentOfferingCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.vpr.debug.bar_coil"),
            Math.Clamp(_state.RattlingCoilStacks / (float)ViperJobFacts.RattlingCoilCap, 0f, 1f),
            $"{_state.RattlingCoilStacks}/{ViperJobFacts.RattlingCoilCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.vpr.debug.hunters"),
            _state.HuntersInstinctRemainingMs > 0
                ? context.Resolve("ai.vpr.debug.sec", _state.HuntersInstinctRemainingMs / 1000.0)
                : context.Resolve("ai.vpr.debug.inactive"),
            _state.HuntersInstinctRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.vpr.debug.swiftscaled"),
            _state.SwiftscaledRemainingMs > 0
                ? context.Resolve("ai.vpr.debug.sec", _state.SwiftscaledRemainingMs / 1000.0)
                : context.Resolve("ai.vpr.debug.inactive"),
            _state.SwiftscaledRemainingMs > 0));

        var reawakenText = _state.ReawakenedRemainingMs > 0
            ? context.Resolve("ai.vpr.debug.tribute_fmt", _state.AnguineTribute, _state.ReawakenedRemainingMs / 1000.0)
            : _state.SerpentsIreCooldownMs <= 0
                ? context.Resolve("ai.vpr.debug.ready")
                : context.Resolve("ai.vpr.debug.cd_sec", _state.SerpentsIreCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.vpr.debug.reawaken"),
            reawakenText,
            _state.ReawakenedRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.vpr.debug.vicewinder"),
            context.Resolve("ai.vpr.debug.charges_fmt", _state.VicewinderCharges)));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "vpr-trace-capture",
            context.Resolve("ai.vpr.debug.switch_trace"),
            !_state.TraceCapturePaused,
            enabled => _state.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_state.Trace);
    }
}
