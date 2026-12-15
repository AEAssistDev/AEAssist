using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Ninja;

namespace AEAssist.ACR.NinjaAI;

/// <summary>忍者调试面板展示用的纯值遥测指标快照。</summary>
internal readonly record struct NinjaDebugMetrics(
    byte Ninki,
    byte Kazematoi,
    long ShadowWalkerRemainingMs,
    long KunaiCooldownMs,
    long DokumoriCooldownMs,
    uint MudraCharges);

/// <summary>
/// 忍者独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示忍气与风缠进度条、
/// 忍隐状态、百雷铳/介毒之术冷却、结印充能及近期决策轨迹。
/// </summary>
internal sealed class NinjaDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<NinjaDebugMetrics> _monitor;

    /// <summary>复用静态委托采样单帧忍者调试指标（零堆分配）。</summary>
    public static readonly Func<ICombatFrame, NinjaDebugMetrics> Sample = SampleMetrics;

    /// <summary>创建忍者调试面板实例。</summary>
    public NinjaDebugPanel(AcrDebugMonitor<NinjaDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
    }

    /// <inheritdoc />
    public override string PanelKey => "nin.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.nin.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.nin.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.nin.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.nin.debug.switches";

    private static NinjaDebugMetrics SampleMetrics(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Ninja;
        return new NinjaDebugMetrics(
            Ninki: gauge?.Ninki ?? 0,
            Kazematoi: gauge?.Kazematoi ?? 0,
            ShadowWalkerRemainingMs: Math.Max(
                0,
                FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, NinjaJobFacts.ShadowWalkerStatus) ?? 0),
            KunaiCooldownMs: Math.Max(0, FrameQuery.Action(frame, NinjaActions.TrickAttack.Key)?.CooldownRemainingMs ?? 0),
            DokumoriCooldownMs: Math.Max(0, FrameQuery.Action(frame, NinjaActions.Mug.Key)?.CooldownRemainingMs ?? 0),
            MudraCharges: FrameQuery.Action(frame, NinjaActions.Ten.Key)?.CurrentCharges ?? 0);
    }

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var m = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.nin.debug.bar_ninki"),
            Math.Clamp(m.Ninki / (float)NinjaJobFacts.NinkiCap, 0f, 1f),
            $"{m.Ninki}/{NinjaJobFacts.NinkiCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.nin.debug.bar_kazematoi"),
            Math.Clamp(m.Kazematoi / (float)NinjaJobFacts.KazematoiCap, 0f, 1f),
            $"{m.Kazematoi}/{NinjaJobFacts.KazematoiCap}"));

        var shadowText = m.ShadowWalkerRemainingMs > 0
            ? context.Resolve("ai.nin.debug.sec", m.ShadowWalkerRemainingMs / 1000.0)
            : context.Resolve("ai.nin.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.nin.debug.shadow_walker"), shadowText, m.ShadowWalkerRemainingMs > 0));

        var kunaiText = m.KunaiCooldownMs <= 0
            ? context.Resolve("ai.nin.debug.ready")
            : context.Resolve("ai.nin.debug.cd_sec", m.KunaiCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.nin.debug.kunai"), kunaiText, m.KunaiCooldownMs <= 0));

        var dokumoriText = m.DokumoriCooldownMs <= 0
            ? context.Resolve("ai.nin.debug.ready")
            : context.Resolve("ai.nin.debug.cd_sec", m.DokumoriCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.nin.debug.dokumori"), dokumoriText, m.DokumoriCooldownMs <= 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.nin.debug.mudra"),
            context.Resolve("ai.nin.debug.charges_fmt", m.MudraCharges)));

        AddTraceSwitch(context, snapshot, _monitor, "nin-trace-capture", "ai.nin.debug.switch_trace");
    }
}
