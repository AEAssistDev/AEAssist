using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Summoner;

namespace AEAssist.ACR.SummonerAI;

/// <summary>
/// 召唤师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示以太超流/属性以太进度、
/// 亚灵神显现与灼热之光冷却、三蛮神奥秘就绪状态以及近期决策轨迹。
/// </summary>
internal sealed class SummonerDebugPanel : PriorityDebugPanelBase
{
    private readonly SummonerPolicy _policy;

    /// <summary>创建召唤师调试面板实例。</summary>
    public SummonerDebugPanel(SummonerPolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "smn.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.smn.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.smn.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.smn.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.smn.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.smn.debug.bar_aetherflow"),
            Math.Clamp(_policy.AetherflowStacks / (float)SummonerJobFacts.AetherflowCap, 0f, 1f),
            $"{_policy.AetherflowStacks}/{SummonerJobFacts.AetherflowCap}"));

        var maxAttune = _policy.AttunementType == SummonerAttunement.Ifrit
            ? SummonerJobFacts.IfritAttunementCap
            : SummonerJobFacts.MaxAttunementCap;
        var attuneLabel = _policy.AttunementType switch
        {
            SummonerAttunement.Ifrit => context.Resolve("ai.smn.debug.attune_ifrit", _policy.AttunementStacks, maxAttune),
            SummonerAttunement.Titan => context.Resolve("ai.smn.debug.attune_titan", _policy.AttunementStacks, maxAttune),
            SummonerAttunement.Garuda => context.Resolve("ai.smn.debug.attune_garuda", _policy.AttunementStacks, maxAttune),
            _ => context.Resolve("ai.smn.debug.attune_none")
        };
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.smn.debug.bar_attunement"),
            maxAttune > 0 ? Math.Clamp(_policy.AttunementStacks / (float)maxAttune, 0f, 1f) : 0f,
            attuneLabel));

        string demiText;
        bool demiHighlight;
        if (_policy.SummonRemainingMs > 0)
        {
            var demiKey = _policy.IsSolarBahamutActive ? "ai.smn.debug.demi_solar"
                : _policy.IsPhoenixReady ? "ai.smn.debug.demi_bahamut"
                : "ai.smn.debug.demi_active";
            demiText = context.Resolve(demiKey, _policy.SummonRemainingMs / 1000.0);
            demiHighlight = true;
        }
        else if (_policy.DemiCooldownMs <= 0)
        {
            demiText = context.Resolve(_policy.IsPhoenixReady ? "ai.smn.debug.ready_phoenix" : "ai.smn.debug.ready");
            demiHighlight = false;
        }
        else
        {
            demiText = context.Resolve("ai.smn.debug.cd_sec", _policy.DemiCooldownMs / 1000.0);
            demiHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.smn.debug.demi"), demiText, demiHighlight));

        string searingText;
        bool searingHighlight;
        if (_policy.SearingLightRemainingMs > 0)
        {
            searingText = context.Resolve("ai.smn.debug.active_sec", _policy.SearingLightRemainingMs / 1000.0);
            searingHighlight = true;
        }
        else if (_policy.SearingLightCooldownMs <= 0)
        {
            searingText = context.Resolve("ai.smn.debug.ready");
            searingHighlight = false;
        }
        else
        {
            searingText = context.Resolve("ai.smn.debug.cd_sec", _policy.SearingLightCooldownMs / 1000.0);
            searingHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.smn.debug.searing_light"), searingText, searingHighlight));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.smn.debug.gems"),
            context.Resolve(
                "ai.smn.debug.gems_fmt",
                _policy.IsTitanReady ? 1 : 0,
                _policy.IsGarudaReady ? 1 : 0,
                _policy.IsIfritReady ? 1 : 0)));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.smn.debug.carbuncle"),
            context.Resolve(_policy.HasCarbuncle ? "ai.smn.debug.state_on" : "ai.smn.debug.state_off"),
            _policy.HasCarbuncle));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "smn-trace-capture",
            context.Resolve("ai.smn.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
