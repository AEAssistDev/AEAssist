using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Samurai;
using static AEAssist4.Jobs.Samurai.SamuraiActions;
using static AEAssist4.Jobs.Samurai.SamuraiJobFacts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>武士调试面板展示用的纯值遥测指标快照。</summary>
internal readonly record struct SamuraiDebugMetrics(
    byte Kenki,
    byte Meditation,
    SamuraiSen Sen,
    SamuraiKaeshi Kaeshi,
    long FugetsuRemainingMs,
    long FukaRemainingMs,
    uint MeikyoCharges,
    long IkishotenCooldownMs)
{
    public int SenCount() => BitOperations.PopCount((uint)Sen);
}

/// <summary>
/// 武士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示剑气与剑压进度条、
/// 雪月花闪、燕回返、风月/风花、明镜止水/意气冲天冷却及近期决策轨迹。
/// </summary>
internal sealed class SamuraiDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<SamuraiDebugMetrics> _monitor;

    /// <summary>复用静态委托采样单帧武士调试指标（零堆分配）。</summary>
    public static readonly Func<ICombatFrame, SamuraiDebugMetrics> Sample = SampleMetrics;

    /// <summary>创建武士调试面板实例。</summary>
    public SamuraiDebugPanel(AcrDebugMonitor<SamuraiDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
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

    private static SamuraiDebugMetrics SampleMetrics(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Samurai;
        return new SamuraiDebugMetrics(
            Kenki: gauge?.Kenki ?? 0,
            Meditation: gauge?.MeditationStacks ?? 0,
            Sen: gauge?.Sen ?? SamuraiSen.None,
            Kaeshi: gauge?.Kaeshi ?? SamuraiKaeshi.None,
            FugetsuRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, FugetsuStatus) ?? 0),
            FukaRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, FukaStatus) ?? 0),
            MeikyoCharges: FrameQuery.Action(frame, MeikyoShisui.Key)?.CurrentCharges ?? 0,
            IkishotenCooldownMs: Math.Max(0, FrameQuery.Action(frame, Ikishoten.Key)?.CooldownRemainingMs ?? 0));
    }

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var m = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.sam.debug.bar_kenki"),
            Math.Clamp(m.Kenki / (float)KenkiCap, 0f, 1f),
            $"{m.Kenki}/{KenkiCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.sam.debug.bar_meditation"),
            Math.Clamp(m.Meditation / (float)MeditationCap, 0f, 1f),
            $"{m.Meditation}/{MeditationCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sam.debug.sen"),
            FormatSen(m.Sen),
            m.SenCount() == 3));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sam.debug.kaeshi"),
            m.Kaeshi == SamuraiKaeshi.None
                ? context.Resolve("ai.sam.debug.inactive")
                : m.Kaeshi.ToString(),
            m.Kaeshi != SamuraiKaeshi.None));

        var fugetsuText = m.FugetsuRemainingMs > 0
            ? context.Resolve("ai.sam.debug.sec", m.FugetsuRemainingMs / 1000.0)
            : context.Resolve("ai.sam.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.sam.debug.fugetsu"), fugetsuText, m.FugetsuRemainingMs > 0));

        var fukaText = m.FukaRemainingMs > 0
            ? context.Resolve("ai.sam.debug.sec", m.FukaRemainingMs / 1000.0)
            : context.Resolve("ai.sam.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.sam.debug.fuka"), fukaText, m.FukaRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.sam.debug.meikyo"),
            context.Resolve("ai.sam.debug.charges_fmt", m.MeikyoCharges)));

        var ikishotenText = m.IkishotenCooldownMs <= 0
            ? context.Resolve("ai.sam.debug.ready")
            : context.Resolve("ai.sam.debug.cd_sec", m.IkishotenCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.sam.debug.ikishoten"), ikishotenText, m.IkishotenCooldownMs <= 0));

        AddTraceSwitch(context, snapshot, _monitor, "sam-trace-capture", "ai.sam.debug.switch_trace");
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
