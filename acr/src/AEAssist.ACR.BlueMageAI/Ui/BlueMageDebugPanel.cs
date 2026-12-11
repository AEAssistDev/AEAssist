using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>
/// 青魔法师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示月之笛窗口状态、
/// 月下彼岸花冷却、穿甲散弹充能、断罪飞翔层数、MP 与近期优先级决策轨迹。
/// </summary>
internal sealed class BlueMageDebugPanel : PriorityDebugPanelBase
{
    private readonly BlueMagePolicy _policy;

    /// <summary>创建青魔法师调试面板实例。</summary>
    public BlueMageDebugPanel(BlueMagePolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "blu.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.blu.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.blu.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.blu.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.blu.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        string fluteText;
        bool fluteHighlight;
        if (_policy.WaxingActive)
        {
            fluteText = context.Resolve("ai.blu.debug.waxing_sec", _policy.WaxingRemainingMs / 1000.0);
            fluteHighlight = true;
        }
        else if (_policy.WaningActive)
        {
            fluteText = context.Resolve("ai.blu.debug.waning");
            fluteHighlight = true;
        }
        else
        {
            fluteText = context.Resolve("ai.blu.debug.ready");
            fluteHighlight = false;
        }

        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.blu.debug.moon_flute"), fluteText, fluteHighlight));

        var nightbloomText = _policy.NightbloomCooldownMs <= 0
            ? context.Resolve("ai.blu.debug.ready")
            : context.Resolve("ai.blu.debug.cd_sec", _policy.NightbloomCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.blu.debug.nightbloom"), nightbloomText, _policy.NightbloomCooldownMs <= 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.blu.debug.surpanakha"),
            $"{_policy.SurpanakhaCharges}/4"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.blu.debug.winged"),
            $"{_policy.WingedStacks}/4"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.blu.debug.bar_mp"),
            Math.Clamp(_policy.PlayerMp / 10_000f, 0f, 1f),
            $"{_policy.PlayerMp}/10000"));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "blu-trace-capture",
            context.Resolve("ai.blu.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
