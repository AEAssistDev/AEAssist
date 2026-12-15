using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Gunbreaker;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>绝枪战士轻量调试遥测快照：记录晶壤、上限、连击步、无情、血壤、烈牙、倍攻、心有灵狮与王室亲卫。</summary>
internal readonly record struct GunbreakerDebugMetrics(
    byte Ammo,
    int AmmoLimit,
    byte AmmoComboStep,
    long NoMercyRemainingMs,
    long NoMercyCooldownMs,
    long BloodfestCooldownMs,
    uint GnashingFangCharges,
    long DoubleDownCooldownMs,
    long ReadyToReignRemainingMs,
    bool HasRoyalGuard);

/// <summary>
/// 绝枪战士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示晶壤进度条、无情、
/// 血壤/烈牙/倍攻冷却、心有灵狮、王室亲卫及近期决策轨迹。
/// </summary>
internal sealed class GunbreakerDebugPanel : PriorityDebugPanelBase
{
    internal static readonly Func<ICombatFrame, GunbreakerDebugMetrics> Sampler = Sample;

    private readonly AcrDebugMonitor<GunbreakerDebugMetrics> _monitor;

    /// <summary>创建绝枪战士调试面板实例。</summary>
    public GunbreakerDebugPanel(AcrDebugMonitor<GunbreakerDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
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

    /// <summary>从当前战斗帧采样绝枪战士调试指标（零堆分配静态采样）。</summary>
    internal static GunbreakerDebugMetrics Sample(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Gunbreaker;
        var ammoLimit = GunbreakerPolicy.TryLevel(frame, out var level) ? GunbreakerJobFacts.MaxAmmo(level) : 0;
        if (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GunbreakerJobFacts.BloodfestCapStatus) > 0)
            ammoLimit *= 2;

        return new(
            Ammo: gauge?.Ammo ?? 0,
            AmmoLimit: ammoLimit,
            AmmoComboStep: gauge?.AmmoComboStep ?? 0,
            NoMercyRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GunbreakerJobFacts.NoMercyStatus) ?? 0),
            NoMercyCooldownMs: Math.Max(0, FrameQuery.Action(frame, GunbreakerActions.NoMercy.Key)?.CooldownRemainingMs ?? 0),
            BloodfestCooldownMs: Math.Max(0, FrameQuery.Action(frame, GunbreakerActions.Bloodfest.Key)?.CooldownRemainingMs ?? 0),
            GnashingFangCharges: FrameQuery.Action(frame, GunbreakerActions.GnashingFang.Key)?.CurrentCharges ?? 0,
            DoubleDownCooldownMs: Math.Max(0, FrameQuery.Action(frame, GunbreakerActions.DoubleDown.Key)?.CooldownRemainingMs ?? 0),
            ReadyToReignRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GunbreakerJobFacts.ReadyToReignStatus) ?? 0),
            HasRoyalGuard: FrameQuery.Status(frame, frame.Player.ObjectId, GunbreakerJobFacts.RoyalGuardStatus) is not null);
    }

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var m = _monitor.Metrics;

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.gnb.debug.bar_ammo"),
            Math.Clamp(m.Ammo / (float)Math.Max(1, m.AmmoLimit), 0f, 1f),
            $"{m.Ammo}/{m.AmmoLimit}"));

        AddActiveOrCooldownMetric(
            context,
            snapshot,
            "ai.gnb.debug.no_mercy",
            m.NoMercyRemainingMs,
            m.NoMercyCooldownMs,
            "ai.gnb.debug.sec",
            "ai.gnb.debug.ready",
            "ai.gnb.debug.cd_sec");

        var bloodfestText = m.BloodfestCooldownMs <= 0
            ? context.Resolve("ai.gnb.debug.ready")
            : context.Resolve("ai.gnb.debug.cd_sec", m.BloodfestCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.gnb.debug.bloodfest"), bloodfestText, m.BloodfestCooldownMs <= 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.gnb.debug.gnashing_fang"),
            context.Resolve("ai.gnb.debug.charges_fmt", m.GnashingFangCharges)));

        var doubleDownText = m.DoubleDownCooldownMs <= 0
            ? context.Resolve("ai.gnb.debug.ready")
            : context.Resolve("ai.gnb.debug.cd_sec", m.DoubleDownCooldownMs / 1000.0);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.gnb.debug.double_down"), doubleDownText, m.DoubleDownCooldownMs <= 0));

        var reignText = m.ReadyToReignRemainingMs > 0
            ? context.Resolve("ai.gnb.debug.sec", m.ReadyToReignRemainingMs / 1000.0)
            : context.Resolve("ai.gnb.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.gnb.debug.reign"), reignText, m.ReadyToReignRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.gnb.debug.royal_guard"),
            context.Resolve(m.HasRoyalGuard ? "ai.gnb.debug.state_on" : "ai.gnb.debug.state_off"),
            m.HasRoyalGuard));

        AddTraceSwitch(context, snapshot, _monitor, "gnb-trace-capture", "ai.gnb.debug.switch_trace");
    }
}
