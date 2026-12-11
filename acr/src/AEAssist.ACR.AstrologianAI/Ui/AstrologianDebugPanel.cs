using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>
/// 占星术士独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示当前抽卡组、奥秘卡槽位、
/// 占卜与神谕状态、光速层数/MP 状态及近期优先级决策轨迹。
/// </summary>
internal sealed class AstrologianDebugPanel : PriorityDebugPanelBase
{
    private readonly AstrologianPolicy _policy;

    /// <summary>创建占星术士调试面板实例。</summary>
    public AstrologianDebugPanel(AstrologianPolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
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
        var drawKey = _policy.ActiveDraw == AstrologianDraw.Umbral
            ? "ai.ast.debug.draw_umbral"
            : "ai.ast.debug.draw_astral";
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.ast.debug.draw"), context.Resolve(drawKey)));

        var cardCount = (_policy.Card1 != AstrologianCard.None ? 1 : 0)
            + (_policy.Card2 != AstrologianCard.None ? 1 : 0)
            + (_policy.Card3 != AstrologianCard.None ? 1 : 0);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.ast.debug.bar_cards"),
            cardCount / 3f,
            $"{FormatCard(context, _policy.Card1)} / {FormatCard(context, _policy.Card2)} / {FormatCard(context, _policy.Card3)}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.ast.debug.crown"),
            FormatCard(context, _policy.CrownCard),
            _policy.CrownCard != AstrologianCard.None));

        string divText;
        bool divHighlight;
        if (_policy.DivinationRemainingMs > 0)
        {
            divText = context.Resolve("ai.ast.debug.active_sec", _policy.DivinationRemainingMs / 1000.0);
            divHighlight = true;
        }
        else if (_policy.DivinationCooldownMs <= 0)
        {
            divText = context.Resolve("ai.ast.debug.ready");
            divHighlight = false;
        }
        else
        {
            divText = context.Resolve("ai.ast.debug.cd_sec", _policy.DivinationCooldownMs / 1000.0);
            divHighlight = false;
        }

        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.ast.debug.divination"), divText, divHighlight));
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.ast.debug.oracle"),
            context.Resolve(_policy.OracleReady ? "ai.ast.debug.ready" : "ai.ast.debug.none"),
            _policy.OracleReady));

        var lightspeedText = _policy.LightspeedRemainingMs > 0
            ? context.Resolve("ai.ast.debug.active_sec", _policy.LightspeedRemainingMs / 1000.0)
            : context.Resolve("ai.ast.debug.charges_fmt", _policy.LightspeedCharges);
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.ast.debug.lightspeed"),
            lightspeedText,
            _policy.LightspeedRemainingMs > 0));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.ast.debug.mp"),
            $"{_policy.PlayerMp}/10000"));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "ast-trace-capture",
            context.Resolve("ai.ast.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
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
