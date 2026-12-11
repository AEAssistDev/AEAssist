using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Paladin;

namespace AEAssist.ACR.PaladinAI;

/// <summary>
/// 骑士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示忠义进度条、战逃反应、
/// 安魂祈祷/绝对统治、神圣魔法效果提高/赎罪剑段数/钢铁信念及近期决策轨迹。
/// </summary>
internal sealed class PaladinDebugPanel : PriorityDebugPanelBase
{
    private readonly PaladinDebugState _state;

    /// <summary>创建骑士调试面板实例。</summary>
    public PaladinDebugPanel(PaladinDebugState state)
        : base(traceCapacity: 24)
    {
        _state = state;
    }

    /// <inheritdoc />
    public override string PanelKey => "pld.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.pld.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.pld.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.pld.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.pld.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.pld.debug.bar_oath"),
            Math.Clamp(_state.Oath / (float)PaladinJobFacts.OathCap, 0f, 1f),
            $"{_state.Oath}/{PaladinJobFacts.OathCap}"));

        var fofText = _state.FightOrFlightRemainingMs > 0
            ? context.Resolve("ai.pld.debug.sec", _state.FightOrFlightRemainingMs / 1000.0)
            : _state.FightOrFlightCooldownMs <= 0
                ? context.Resolve("ai.pld.debug.ready")
                : context.Resolve("ai.pld.debug.cd_sec", _state.FightOrFlightCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.pld.debug.fof"), fofText, _state.FightOrFlightRemainingMs > 0));

        var reqText = _state.RequiescatStacks > 0
            ? context.Resolve("ai.pld.debug.stacks", _state.RequiescatStacks)
            : _state.RequiescatCooldownMs <= 0
                ? context.Resolve("ai.pld.debug.ready")
                : context.Resolve("ai.pld.debug.cd_sec", _state.RequiescatCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.pld.debug.requiescat"), reqText, _state.RequiescatStacks > 0));

        var dmText = _state.DivineMightRemainingMs > 0
            ? context.Resolve("ai.pld.debug.sec", _state.DivineMightRemainingMs / 1000.0)
            : context.Resolve("ai.pld.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.pld.debug.divine_might"), dmText, _state.DivineMightRemainingMs > 0));

        var atonementText = _state.AtonementStep switch
        {
            3 => context.Resolve("ai.pld.debug.atonement_sepulchre"),
            2 => context.Resolve("ai.pld.debug.atonement_supplication"),
            1 => context.Resolve("ai.pld.debug.atonement_atonement"),
            _ => context.Resolve("ai.pld.debug.inactive")
        };
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.pld.debug.atonement"), atonementText, _state.AtonementStep > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.pld.debug.iron_will"),
            context.Resolve(_state.HasIronWill ? "ai.pld.debug.state_on" : "ai.pld.debug.state_off"),
            _state.HasIronWill));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "pld-trace-capture",
            context.Resolve("ai.pld.debug.switch_trace"),
            !_state.TraceCapturePaused,
            enabled => _state.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_state.Trace);
    }
}
