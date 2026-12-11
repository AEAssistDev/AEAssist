using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Warrior;

namespace AEAssist.ACR.WarriorAI;

/// <summary>
/// 战士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示兽魂进度条、战场风暴、
/// 原初解放/战嚎/守护姿态及近期决策轨迹。
/// </summary>
internal sealed class WarriorDebugPanel : PriorityDebugPanelBase
{
    private readonly WarriorDebugState _state;

    /// <summary>创建战士调试面板实例。</summary>
    public WarriorDebugPanel(WarriorDebugState state)
        : base(traceCapacity: 24)
    {
        _state = state;
    }

    /// <inheritdoc />
    public override string PanelKey => "war.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.war.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.war.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.war.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.war.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.war.debug.bar_beast"),
            Math.Clamp(_state.Beast / (float)WarriorJobFacts.BeastCap, 0f, 1f),
            $"{_state.Beast}/{WarriorJobFacts.BeastCap}"));

        var tempestText = _state.TempestRemainingMs > 0
            ? context.Resolve("ai.war.debug.sec", _state.TempestRemainingMs / 1000.0)
            : context.Resolve("ai.war.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.war.debug.tempest"), tempestText, _state.TempestRemainingMs > 0));

        var releaseText = _state.ReleaseStacks > 0
            ? context.Resolve("ai.war.debug.stacks", _state.ReleaseStacks)
            : _state.InnerReleaseCooldownMs <= 0
                ? context.Resolve("ai.war.debug.ready")
                : context.Resolve("ai.war.debug.cd_sec", _state.InnerReleaseCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.war.debug.release"), releaseText, _state.ReleaseStacks > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.war.debug.infuriate"),
            context.Resolve("ai.war.debug.charges_fmt", _state.InfuriateCharges)));
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.war.debug.defiance"),
            context.Resolve(_state.HasDefiance ? "ai.war.debug.state_on" : "ai.war.debug.state_off"),
            _state.HasDefiance));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "war-trace-capture",
            context.Resolve("ai.war.debug.switch_trace"),
            !_state.TraceCapturePaused,
            enabled => _state.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_state.Trace);
    }
}
