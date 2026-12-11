using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Ninja;

namespace AEAssist.ACR.NinjaAI;

/// <summary>
/// 忍者独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示忍气与风缠进度条、
/// 忍隐状态、百雷铳/介毒之术冷却、结印充能及近期决策轨迹。
/// </summary>
internal sealed class NinjaDebugPanel : PriorityDebugPanelBase
{
    private readonly NinjaDebugState _state;

    /// <summary>创建忍者调试面板实例。</summary>
    public NinjaDebugPanel(NinjaDebugState state)
        : base(traceCapacity: 24)
    {
        _state = state;
    }

    /// <inheritdoc />
    public override string PanelKey => "nin.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.nin.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.nin.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.nin.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.nin.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.nin.debug.bar_ninki"),
            Math.Clamp(_state.Ninki / (float)NinjaJobFacts.NinkiCap, 0f, 1f),
            $"{_state.Ninki}/{NinjaJobFacts.NinkiCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.nin.debug.bar_kazematoi"),
            Math.Clamp(_state.Kazematoi / (float)NinjaJobFacts.KazematoiCap, 0f, 1f),
            $"{_state.Kazematoi}/{NinjaJobFacts.KazematoiCap}"));

        var shadowText = _state.ShadowWalkerRemainingMs > 0
            ? context.Resolve("ai.nin.debug.sec", _state.ShadowWalkerRemainingMs / 1000.0)
            : context.Resolve("ai.nin.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.nin.debug.shadow_walker"), shadowText, _state.ShadowWalkerRemainingMs > 0));

        var kunaiText = _state.KunaiCooldownMs <= 0
            ? context.Resolve("ai.nin.debug.ready")
            : context.Resolve("ai.nin.debug.cd_sec", _state.KunaiCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.nin.debug.kunai"), kunaiText, _state.KunaiCooldownMs <= 0));

        var dokumoriText = _state.DokumoriCooldownMs <= 0
            ? context.Resolve("ai.nin.debug.ready")
            : context.Resolve("ai.nin.debug.cd_sec", _state.DokumoriCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.nin.debug.dokumori"), dokumoriText, _state.DokumoriCooldownMs <= 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.nin.debug.mudra"),
            context.Resolve("ai.nin.debug.charges_fmt", _state.MudraCharges)));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "nin-trace-capture",
            context.Resolve("ai.nin.debug.switch_trace"),
            !_state.TraceCapturePaused,
            enabled => _state.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_state.Trace);
    }
}
