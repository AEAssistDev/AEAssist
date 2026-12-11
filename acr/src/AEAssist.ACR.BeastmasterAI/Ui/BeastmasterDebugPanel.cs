using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Beastmaster;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>
/// 驯兽师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示 TP/魔兽 TP 进度条、
/// 活跃兽笛、兽心属性、协作连击与本能之心层数及近期决策轨迹。
/// </summary>
internal sealed class BeastmasterDebugPanel : PriorityDebugPanelBase
{
    private readonly BeastmasterDebugState _state;

    /// <summary>创建驯兽师调试面板实例。</summary>
    public BeastmasterDebugPanel(BeastmasterDebugState state)
        : base(traceCapacity: 24)
    {
        _state = state;
    }

    /// <inheritdoc />
    public override string PanelKey => "bst.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.bst.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.bst.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.bst.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.bst.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.bst.debug.bar_tp"),
            Math.Clamp(_state.TpGauge / (float)BeastmasterJobFacts.TpCap, 0f, 1f),
            $"{_state.TpGauge}/{BeastmasterJobFacts.TpCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.bst.debug.bar_pet_tp"),
            Math.Clamp(_state.PetTpGauge / (float)BeastmasterJobFacts.PetTpCap, 0f, 1f),
            $"{_state.PetTpGauge}/{BeastmasterJobFacts.PetTpCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.bst.debug.battlehorn"),
            _state.ActiveBattlehorn > 0
                ? context.Resolve("ai.bst.debug.horn_fmt", _state.ActiveBattlehorn)
                : context.Resolve("ai.bst.debug.inactive"),
            _state.ActiveBattlehorn > 0));

        var affinityKey = _state.CurrentAffinity switch
        {
            BeastmasterAffinity.Volant => "ai.bst.debug.affinity_volant",
            BeastmasterAffinity.Rampant => "ai.bst.debug.affinity_rampant",
            BeastmasterAffinity.Durant => "ai.bst.debug.affinity_durant",
            BeastmasterAffinity.Eldritch => "ai.bst.debug.affinity_eldritch",
            BeastmasterAffinity.Sunstrider => "ai.bst.debug.affinity_sunstrider",
            BeastmasterAffinity.Moonstalker => "ai.bst.debug.affinity_moonstalker",
            _ => "ai.bst.debug.inactive"
        };
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.bst.debug.affinity"),
            context.Resolve(affinityKey),
            _state.CurrentAffinity != BeastmasterAffinity.None));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.bst.debug.chain"),
            context.Resolve("ai.bst.debug.chain_fmt", _state.ChainCount, _state.NaturalInstinct, _state.MasteredInstinct)));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.bst.debug.kinship"),
            context.Resolve(_state.HasKinship ? "ai.bst.debug.state_on" : "ai.bst.debug.state_off"),
            _state.HasKinship));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "bst-trace-capture",
            context.Resolve("ai.bst.debug.switch_trace"),
            !_state.TraceCapturePaused,
            enabled => _state.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_state.Trace);
    }
}
