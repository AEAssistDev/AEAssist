using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.BlackMage;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>
/// 黑魔法师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示通晓/星极魂/灵极心进度、
/// 星极火与灵极冰状态、悖论/云砧/火苗、黑魔纹冷却及近期决策轨迹。
/// </summary>
internal sealed class BlackMageDebugPanel : PriorityDebugPanelBase
{
    private readonly BlackMagePolicy _policy;

    /// <summary>创建黑魔法师调试面板实例。</summary>
    public BlackMageDebugPanel(BlackMagePolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "blm.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.blm.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.blm.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.blm.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.blm.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var polyCap = Math.Max((byte)1, _policy.MaxPolyglotStacks);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.blm.debug.bar_polyglot"),
            Math.Clamp(_policy.PolyglotStacks / (float)polyCap, 0f, 1f),
            $"{_policy.PolyglotStacks}/{_policy.MaxPolyglotStacks}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.blm.debug.bar_astral_soul"),
            Math.Clamp(_policy.AstralSoulStacks / (float)BlackMageJobFacts.AstralSoulCap, 0f, 1f),
            $"{_policy.AstralSoulStacks}/{BlackMageJobFacts.AstralSoulCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.blm.debug.bar_umbral_hearts"),
            Math.Clamp(_policy.UmbralHearts / (float)BlackMageJobFacts.UmbralHeartCap, 0f, 1f),
            $"{_policy.UmbralHearts}/{BlackMageJobFacts.UmbralHeartCap}"));

        var elementText = _policy.AstralFireStacks > 0
            ? context.Resolve("ai.blm.debug.element_af", _policy.AstralFireStacks)
            : _policy.UmbralIceStacks > 0
                ? context.Resolve("ai.blm.debug.element_ui", _policy.UmbralIceStacks)
                : context.Resolve("ai.blm.debug.element_none");
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.blm.debug.element"),
            elementText,
            _policy.AstralFireStacks > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.blm.debug.enochian"),
            context.Resolve("ai.blm.debug.sec_fmt", _policy.EnochianRemainingMs / 1000.0)));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.blm.debug.paradox"),
            context.Resolve(_policy.ParadoxActive ? "ai.blm.debug.state_on" : "ai.blm.debug.state_off"),
            _policy.ParadoxActive));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.blm.debug.procs"),
            context.Resolve(
                "ai.blm.debug.procs_fmt",
                _policy.ThunderheadActive ? 1 : 0,
                _policy.FirestarterActive ? 1 : 0),
            _policy.ThunderheadActive || _policy.FirestarterActive));

        string leyLinesText;
        bool leyLinesHighlight;
        if (_policy.LeyLinesRemainingMs > 0)
        {
            leyLinesText = context.Resolve("ai.blm.debug.active_sec", _policy.LeyLinesRemainingMs / 1000.0);
            leyLinesHighlight = true;
        }
        else if (_policy.LeyLinesCharges > 0)
        {
            leyLinesText = context.Resolve("ai.blm.debug.charges_ready", _policy.LeyLinesCharges);
            leyLinesHighlight = false;
        }
        else
        {
            leyLinesText = context.Resolve("ai.blm.debug.cd_sec", _policy.LeyLinesCooldownMs / 1000.0);
            leyLinesHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.blm.debug.ley_lines"), leyLinesText, leyLinesHighlight));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "blm-trace-capture",
            context.Resolve("ai.blm.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
