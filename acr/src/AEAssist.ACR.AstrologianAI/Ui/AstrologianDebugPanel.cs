using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Astrologian.AstrologianActions;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>占星术士调试面板的每帧只读指标快照。</summary>
internal readonly record struct AstrologianDebugMetrics(
    AstrologianCard Card1,
    AstrologianCard Card2,
    AstrologianCard Card3,
    AstrologianCard CrownCard,
    AstrologianDraw ActiveDraw,
    uint PlayerMp,
    long DivinationRemainingMs,
    long DivinationCooldownMs,
    bool OracleReady,
    byte LightspeedCharges,
    long LightspeedRemainingMs);

/// <summary>
/// 占星术士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示当前抽卡组、奥秘卡槽位、
/// 占卜与神谕状态、光速层数/MP 状态及近期优先级决策轨迹。
/// </summary>
internal sealed class AstrologianDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<AstrologianDebugMetrics> _monitor;

    /// <summary>创建占星术士调试面板实例。</summary>
    public AstrologianDebugPanel(AcrDebugMonitor<AstrologianDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
    }

    /// <summary>无状态采样当前帧的占星术士调试指标。</summary>
    public static AstrologianDebugMetrics Sample(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Astrologian;
        var self = frame.Player.ObjectId;
        return new AstrologianDebugMetrics(
            Card1: gauge?.Card1 ?? AstrologianCard.None,
            Card2: gauge?.Card2 ?? AstrologianCard.None,
            Card3: gauge?.Card3 ?? AstrologianCard.None,
            CrownCard: gauge?.CrownCard ?? AstrologianCard.None,
            ActiveDraw: gauge?.ActiveDraw ?? AstrologianDraw.Astral,
            PlayerMp: frame.Player.CurrentMp ?? 0,
            DivinationRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, self, DivinationStatus) ?? 0),
            DivinationCooldownMs: Math.Max(0, FrameQuery.Action(frame, Divination.Key)?.CooldownRemainingMs ?? 0),
            OracleReady: AstrologianPolicy.HasStatus(frame, self, DiviningStatus),
            LightspeedCharges: FrameQuery.Action(frame, Lightspeed.Key)?.CurrentCharges ?? 0,
            LightspeedRemainingMs: Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, self, LightspeedStatus) ?? 0));
    }

    /// <inheritdoc />
    public override string PanelKey => "ast.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.ast.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.ast.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.ast.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.ast.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var metrics = _monitor.Metrics;

        var drawKey = metrics.ActiveDraw == AstrologianDraw.Umbral
            ? "ai.ast.debug.draw_umbral"
            : "ai.ast.debug.draw_astral";
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.ast.debug.draw"), context.Resolve(drawKey)));

        var cardCount = (metrics.Card1 != AstrologianCard.None ? 1 : 0)
            + (metrics.Card2 != AstrologianCard.None ? 1 : 0)
            + (metrics.Card3 != AstrologianCard.None ? 1 : 0);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.ast.debug.bar_cards"),
            cardCount / 3f,
            $"{FormatCard(context, metrics.Card1)} / {FormatCard(context, metrics.Card2)} / {FormatCard(context, metrics.Card3)}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.ast.debug.crown"),
            FormatCard(context, metrics.CrownCard),
            metrics.CrownCard != AstrologianCard.None));

        AddActiveOrCooldownMetric(
            context,
            snapshot,
            "ai.ast.debug.divination",
            metrics.DivinationRemainingMs,
            metrics.DivinationCooldownMs,
            "ai.ast.debug.active_sec",
            "ai.ast.debug.ready",
            "ai.ast.debug.cd_sec");
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.ast.debug.oracle"),
            context.Resolve(metrics.OracleReady ? "ai.ast.debug.ready" : "ai.ast.debug.none"),
            metrics.OracleReady));

        var lightspeedText = metrics.LightspeedRemainingMs > 0
            ? context.Resolve("ai.ast.debug.active_sec", metrics.LightspeedRemainingMs / 1000.0)
            : context.Resolve("ai.ast.debug.charges_fmt", metrics.LightspeedCharges);
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.ast.debug.lightspeed"),
            lightspeedText,
            metrics.LightspeedRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.ast.debug.mp"),
            $"{metrics.PlayerMp}/10000"));

        AddTraceSwitch(context, snapshot, _monitor, "ast-trace-capture", "ai.ast.debug.switch_trace");
    }

    private static string FormatCard(IAcrPanelContext context, AstrologianCard card) => context.Resolve(card switch
    {
        AstrologianCard.Balance => "ai.ast.card.balance",
        AstrologianCard.Bole => "ai.ast.card.bole",
        AstrologianCard.Arrow => "ai.ast.card.arrow",
        AstrologianCard.Spear => "ai.ast.card.spear",
        AstrologianCard.Ewer => "ai.ast.card.ewer",
        AstrologianCard.Spire => "ai.ast.card.spire",
        AstrologianCard.Lord => "ai.ast.card.lord",
        AstrologianCard.Lady => "ai.ast.card.lady",
        _ => "ai.ast.debug.none"
    });
}
