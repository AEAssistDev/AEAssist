using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Samurai;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>
/// 武士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示剑气与剑压进度条、
/// 雪月花闪、燕回返、风月/风花、明镜止水/意气冲天冷却及近期决策轨迹。
/// </summary>
internal sealed class SamuraiDebugPanel : PriorityDebugPanelBase
{
    private readonly SamuraiDebugState _state;

    /// <summary>创建武士调试面板实例。</summary>
    public SamuraiDebugPanel(SamuraiDebugState state)
        : base(traceCapacity: 24)
    {
        _state = state;
    }

    /// <inheritdoc />
    public override string PanelKey => "sam.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.sam.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.sam.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.sam.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.sam.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.sam.debug.bar_kenki"),
            Math.Clamp(_state.Kenki / (float)SamuraiJobFacts.KenkiCap, 0f, 1f),
            $"{_state.Kenki}/{SamuraiJobFacts.KenkiCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.sam.debug.bar_meditation"),
            Math.Clamp(_state.Meditation / (float)SamuraiJobFacts.MeditationCap, 0f, 1f),
            $"{_state.Meditation}/{SamuraiJobFacts.MeditationCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sam.debug.sen"),
            FormatSen(_state.Sen),
            _state.SenCount() == 3));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sam.debug.kaeshi"),
            _state.Kaeshi == SamuraiKaeshi.None
                ? context.Resolve("ai.sam.debug.inactive")
                : _state.Kaeshi.ToString(),
            _state.Kaeshi != SamuraiKaeshi.None));

        var fugetsuText = _state.FugetsuRemainingMs > 0
            ? context.Resolve("ai.sam.debug.sec", _state.FugetsuRemainingMs / 1000.0)
            : context.Resolve("ai.sam.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.sam.debug.fugetsu"), fugetsuText, _state.FugetsuRemainingMs > 0));

        var fukaText = _state.FukaRemainingMs > 0
            ? context.Resolve("ai.sam.debug.sec", _state.FukaRemainingMs / 1000.0)
            : context.Resolve("ai.sam.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.sam.debug.fuka"), fukaText, _state.FukaRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sam.debug.meikyo"),
            context.Resolve("ai.sam.debug.charges_fmt", _state.MeikyoCharges)));

        var ikishotenText = _state.IkishotenCooldownMs <= 0
            ? context.Resolve("ai.sam.debug.ready")
            : context.Resolve("ai.sam.debug.cd_sec", _state.IkishotenCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.sam.debug.ikishoten"), ikishotenText, _state.IkishotenCooldownMs <= 0));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "sam-trace-capture",
            context.Resolve("ai.sam.debug.switch_trace"),
            !_state.TraceCapturePaused,
            enabled => _state.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_state.Trace);
    }

    private static string FormatSen(SamuraiSen sen) => sen switch
    {
        SamuraiSen.None => "-",
        _ => string.Concat(
            (sen & SamuraiSen.Setsu) != 0 ? "S" : ".",
            (sen & SamuraiSen.Getsu) != 0 ? "G" : ".",
            (sen & SamuraiSen.Ka) != 0 ? "K" : ".")
    };
}
