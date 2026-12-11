using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Gunbreaker;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>
/// 绝枪战士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示晶壤进度条、无情、
/// 血壤/烈牙/倍攻冷却、心有灵狮、王室亲卫及近期决策轨迹。
/// </summary>
internal sealed class GunbreakerDebugPanel : PriorityDebugPanelBase
{
    private readonly GunbreakerDebugState _state;

    /// <summary>创建绝枪战士调试面板实例。</summary>
    public GunbreakerDebugPanel(GunbreakerDebugState state)
        : base(traceCapacity: 24)
    {
        _state = state;
    }

    /// <inheritdoc />
    public override string PanelKey => "gnb.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.gnb.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.gnb.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.gnb.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.gnb.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.gnb.debug.bar_ammo"),
            Math.Clamp(_state.Ammo / (float)GunbreakerJobFacts.AmmoCap, 0f, 1f),
            $"{_state.Ammo}/{GunbreakerJobFacts.AmmoCap}"));

        var noMercyText = _state.NoMercyRemainingMs > 0
            ? context.Resolve("ai.gnb.debug.sec", _state.NoMercyRemainingMs / 1000.0)
            : _state.NoMercyCooldownMs <= 0
                ? context.Resolve("ai.gnb.debug.ready")
                : context.Resolve("ai.gnb.debug.cd_sec", _state.NoMercyCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.gnb.debug.no_mercy"), noMercyText, _state.NoMercyRemainingMs > 0));

        var bloodfestText = _state.BloodfestCooldownMs <= 0
            ? context.Resolve("ai.gnb.debug.ready")
            : context.Resolve("ai.gnb.debug.cd_sec", _state.BloodfestCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.gnb.debug.bloodfest"), bloodfestText, _state.BloodfestCooldownMs <= 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.gnb.debug.gnashing_fang"),
            context.Resolve("ai.gnb.debug.charges_fmt", _state.GnashingFangCharges)));

        var doubleDownText = _state.DoubleDownCooldownMs <= 0
            ? context.Resolve("ai.gnb.debug.ready")
            : context.Resolve("ai.gnb.debug.cd_sec", _state.DoubleDownCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.gnb.debug.double_down"), doubleDownText, _state.DoubleDownCooldownMs <= 0));

        var reignText = _state.ReadyToReignRemainingMs > 0
            ? context.Resolve("ai.gnb.debug.sec", _state.ReadyToReignRemainingMs / 1000.0)
            : context.Resolve("ai.gnb.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.gnb.debug.reign"), reignText, _state.ReadyToReignRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.gnb.debug.royal_guard"),
            context.Resolve(_state.HasRoyalGuard ? "ai.gnb.debug.state_on" : "ai.gnb.debug.state_off"),
            _state.HasRoyalGuard));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "gnb-trace-capture",
            context.Resolve("ai.gnb.debug.switch_trace"),
            !_state.TraceCapturePaused,
            enabled => _state.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_state.Trace);
    }
}
