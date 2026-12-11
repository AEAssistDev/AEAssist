using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.DarkKnight;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>
/// 暗黑骑士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示暗血进度条、暗黑与掠影时长、
/// 血乱/暗技/暗影使者/深恶痛绝及近期决策轨迹。
/// </summary>
internal sealed class DarkKnightDebugPanel : PriorityDebugPanelBase
{
    private readonly DarkKnightDebugState _state;

    /// <summary>创建暗黑骑士调试面板实例。</summary>
    public DarkKnightDebugPanel(DarkKnightDebugState state)
        : base(traceCapacity: 24)
    {
        _state = state;
    }

    /// <inheritdoc />
    public override string PanelKey => "drk.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.drk.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.drk.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.drk.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.drk.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.drk.debug.bar_blood"),
            Math.Clamp(_state.Blood / (float)DarkKnightJobFacts.BloodCap, 0f, 1f),
            $"{_state.Blood}/{DarkKnightJobFacts.BloodCap}"));

        var darksideText = _state.DarksideRemainingMs > 0
            ? context.Resolve("ai.drk.debug.sec", _state.DarksideRemainingMs / 1000.0)
            : context.Resolve("ai.drk.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.drk.debug.darkside"), darksideText, _state.DarksideRemainingMs > 0));

        var shadowText = _state.ShadowRemainingMs > 0
            ? context.Resolve("ai.drk.debug.sec", _state.ShadowRemainingMs / 1000.0)
            : _state.LivingShadowCooldownMs <= 0
                ? context.Resolve("ai.drk.debug.ready")
                : context.Resolve("ai.drk.debug.cd_sec", _state.LivingShadowCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.drk.debug.living_shadow"), shadowText, _state.ShadowRemainingMs > 0));

        var deliriumText = _state.DeliriumStacks > 0
            ? context.Resolve("ai.drk.debug.stacks_step", _state.DeliriumStacks, (byte)_state.DeliriumStep)
            : _state.DeliriumCooldownMs <= 0
                ? context.Resolve("ai.drk.debug.ready")
                : context.Resolve("ai.drk.debug.cd_sec", _state.DeliriumCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.drk.debug.delirium"), deliriumText, _state.DeliriumStacks > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.drk.debug.dark_arts"),
            context.Resolve(_state.HasDarkArts ? "ai.drk.debug.state_on" : "ai.drk.debug.state_off"),
            _state.HasDarkArts));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.drk.debug.shadowbringer"),
            context.Resolve("ai.drk.debug.charges_fmt", _state.ShadowbringerCharges)));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.drk.debug.grit"),
            context.Resolve(_state.HasGrit ? "ai.drk.debug.state_on" : "ai.drk.debug.state_off"),
            _state.HasGrit));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "drk-trace-capture",
            context.Resolve("ai.drk.debug.switch_trace"),
            !_state.TraceCapturePaused,
            enabled => _state.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_state.Trace);
    }
}
