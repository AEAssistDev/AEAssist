using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Dragoon;

namespace AEAssist.ACR.DragoonAI;

/// <summary>
/// 龙骑士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示天龙眼/苍天龙血进度、
/// 龙枪/猛枪/战斗连祷/武神枪状态、预备状态与近期决策轨迹。
/// </summary>
internal sealed class DragoonDebugPanel : PriorityDebugPanelBase
{
    private readonly DragoonPolicy _policy;

    /// <summary>创建龙骑士调试面板实例。</summary>
    public DragoonDebugPanel(DragoonPolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "drg.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.drg.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.drg.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.drg.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.drg.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.drg.debug.bar_focus"),
            Math.Clamp(_policy.FirstmindsFocus / (float)DragoonJobFacts.FirstmindsFocusCap, 0f, 1f),
            $"{_policy.FirstmindsFocus}/{DragoonJobFacts.FirstmindsFocusCap}"));

        var lifeRatio = _policy.LifeActive
            ? Math.Clamp(_policy.LifeRemainingMs / (float)DragoonJobFacts.LifeDurationMs, 0f, 1f)
            : 0f;
        var lifeText = _policy.LifeActive
            ? context.Resolve("ai.drg.debug.active_sec", _policy.LifeRemainingMs / 1000.0)
            : context.Resolve("ai.drg.debug.inactive");
        snapshot.Bars.Add(new ProgressEntry(context.Resolve("ai.drg.debug.bar_life"), lifeRatio, lifeText));

        var surgeText = _policy.PowerSurgeRemainingMs > 0
            ? context.Resolve("ai.drg.debug.sec", _policy.PowerSurgeRemainingMs / 1000.0)
            : context.Resolve("ai.drg.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.drg.debug.power_surge"), surgeText, _policy.PowerSurgeRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.drg.debug.lance_charge"),
            FormatCooldownOrActive(context, _policy.LanceChargeRemainingMs, _policy.LanceChargeCooldownMs),
            _policy.LanceChargeRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.drg.debug.battle_litany"),
            FormatCooldownOrActive(context, _policy.BattleLitanyRemainingMs, _policy.BattleLitanyCooldownMs),
            _policy.BattleLitanyRemainingMs > 0));

        var geirText = _policy.GeirskogulCooldownMs <= 0
            ? context.Resolve("ai.drg.debug.ready")
            : _policy.GeirskogulCooldownMs < long.MaxValue
                ? context.Resolve("ai.drg.debug.cd_sec", _policy.GeirskogulCooldownMs / 1000.0)
                : context.Resolve("ai.drg.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.drg.debug.geirskogul"), geirText));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.drg.debug.procs"),
            context.Resolve(
                "ai.drg.debug.procs_fmt",
                _policy.HasDiveReady ? 1 : 0,
                _policy.HasNastrondReady ? 1 : 0,
                _policy.HasDragonsFlight ? 1 : 0,
                _policy.HasStarcrossReady ? 1 : 0,
                _policy.HasDraconianFire ? 1 : 0)));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "drg-trace-capture",
            context.Resolve("ai.drg.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }

    private static string FormatCooldownOrActive(IAcrPanelContext context, long activeMs, long cooldownMs)
    {
        if (activeMs > 0)
            return context.Resolve("ai.drg.debug.active_sec", activeMs / 1000.0);
        if (cooldownMs <= 0)
            return context.Resolve("ai.drg.debug.ready");
        return cooldownMs < long.MaxValue
            ? context.Resolve("ai.drg.debug.cd_sec", cooldownMs / 1000.0)
            : context.Resolve("ai.drg.debug.inactive");
    }
}
