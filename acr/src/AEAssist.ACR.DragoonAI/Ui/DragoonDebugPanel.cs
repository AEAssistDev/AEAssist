using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Dragoon;
using static AEAssist4.Jobs.Dragoon.DragoonActions;
using static AEAssist4.Jobs.Dragoon.DragoonJobFacts;

namespace AEAssist.ACR.DragoonAI;

/// <summary>龙骑士调试面板展示用的纯值遥测指标快照。</summary>
internal readonly record struct DragoonDebugMetrics(
    byte FirstmindsFocus,
    bool LifeActive,
    long LifeRemainingMs,
    long PowerSurgeRemainingMs,
    long LanceChargeRemainingMs,
    long LanceChargeCooldownMs,
    long BattleLitanyRemainingMs,
    long BattleLitanyCooldownMs,
    long GeirskogulCooldownMs,
    bool HasDiveReady,
    bool HasNastrondReady,
    bool HasDragonsFlight,
    bool HasStarcrossReady,
    bool HasDraconianFire);

/// <summary>
/// 龙骑士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示天龙眼/苍天龙血进度、
/// 龙枪/猛枪/战斗连祷/武神枪状态、预备状态与近期决策轨迹。
/// </summary>
internal sealed class DragoonDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<DragoonDebugMetrics> _monitor;

    /// <summary>复用静态委托采样单帧龙骑士调试指标（零堆分配）。</summary>
    public static readonly Func<ICombatFrame, DragoonDebugMetrics> Sample = SampleMetrics;

    /// <summary>创建龙骑士调试面板实例。</summary>
    public DragoonDebugPanel(AcrDebugMonitor<DragoonDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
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

    private static DragoonDebugMetrics SampleMetrics(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Dragoon;
        return new DragoonDebugMetrics(
            FirstmindsFocus: gauge?.FirstmindsFocus ?? 0,
            LifeActive: gauge?.IsLifeOfTheDragonActive ?? false,
            LifeRemainingMs: gauge is { IsLifeOfTheDragonActive: true } g ? Math.Max(0, g.LifeOfTheDragonRemainingMs) : 0,
            PowerSurgeRemainingMs: Math.Max(0, Remaining(frame, PowerSurgeStatus)),
            LanceChargeRemainingMs: Math.Max(0, Remaining(frame, LanceChargeStatus)),
            LanceChargeCooldownMs: Cooldown(frame, LanceCharge),
            BattleLitanyRemainingMs: Math.Max(0, Remaining(frame, BattleLitanyStatus)),
            BattleLitanyCooldownMs: Cooldown(frame, BattleLitany),
            GeirskogulCooldownMs: Cooldown(frame, Geirskogul),
            HasDiveReady: Remaining(frame, DiveReadyStatus) > 0,
            HasNastrondReady: Remaining(frame, NastrondReadyStatus) > 0,
            HasDragonsFlight: Remaining(frame, DragonsFlightStatus) > 0,
            HasStarcrossReady: Remaining(frame, StarcrossReadyStatus) > 0,
            HasDraconianFire: Remaining(frame, DraconianFireStatus) > 0);
    }

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var m = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.drg.debug.bar_focus"),
            Math.Clamp(m.FirstmindsFocus / (float)FirstmindsFocusCap, 0f, 1f),
            $"{m.FirstmindsFocus}/{FirstmindsFocusCap}"));

        var lifeRatio = m.LifeActive
            ? Math.Clamp(m.LifeRemainingMs / (float)LifeDurationMs, 0f, 1f)
            : 0f;
        var lifeText = m.LifeActive
            ? context.Resolve("ai.drg.debug.active_sec", m.LifeRemainingMs / 1000.0)
            : context.Resolve("ai.drg.debug.inactive");
        snapshot.Bars.Add(new ProgressEntry(context.Resolve("ai.drg.debug.bar_life"), lifeRatio, lifeText));

        var surgeText = m.PowerSurgeRemainingMs > 0
            ? context.Resolve("ai.drg.debug.sec", m.PowerSurgeRemainingMs / 1000.0)
            : context.Resolve("ai.drg.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.drg.debug.power_surge"), surgeText, m.PowerSurgeRemainingMs > 0));

        AddBurstMetric(context, snapshot, "ai.drg.debug.lance_charge", m.LanceChargeRemainingMs, m.LanceChargeCooldownMs);
        AddBurstMetric(context, snapshot, "ai.drg.debug.battle_litany", m.BattleLitanyRemainingMs, m.BattleLitanyCooldownMs);

        var geirText = m.GeirskogulCooldownMs <= 0
            ? context.Resolve("ai.drg.debug.ready")
            : m.GeirskogulCooldownMs < long.MaxValue
                ? context.Resolve("ai.drg.debug.cd_sec", m.GeirskogulCooldownMs / 1000.0)
                : context.Resolve("ai.drg.debug.inactive");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.drg.debug.geirskogul"), geirText));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.drg.debug.procs"),
            context.Resolve(
                "ai.drg.debug.procs_fmt",
                m.HasDiveReady ? 1 : 0,
                m.HasNastrondReady ? 1 : 0,
                m.HasDragonsFlight ? 1 : 0,
                m.HasStarcrossReady ? 1 : 0,
                m.HasDraconianFire ? 1 : 0)));

        AddTraceSwitch(context, snapshot, _monitor, "drg-trace-capture", "ai.drg.debug.switch_trace");
    }

    private static void AddBurstMetric(
        IAcrPanelContext context,
        PriorityDebugSnapshot snapshot,
        string labelKey,
        long activeMs,
        long cooldownMs)
    {
        if (activeMs <= 0 && cooldownMs == long.MaxValue)
        {
            snapshot.Metrics.Add(new MetricEntry(context.Resolve(labelKey), context.Resolve("ai.drg.debug.inactive")));
            return;
        }

        AddActiveOrCooldownMetric(context, snapshot, labelKey, activeMs, cooldownMs,
            "ai.drg.debug.active_sec", "ai.drg.debug.ready", "ai.drg.debug.cd_sec");
    }

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    private static long Cooldown(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? Math.Max(0, ms)
            : long.MaxValue;
}
