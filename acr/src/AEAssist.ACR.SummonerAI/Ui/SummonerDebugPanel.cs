using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Summoner;

namespace AEAssist.ACR.SummonerAI;

/// <summary>召唤师调试面板冷路径指标快照。</summary>
internal readonly record struct SummonerDebugMetrics(
    byte AetherflowStacks,
    byte AttunementStacks,
    SummonerAttunement AttunementType,
    long SummonRemainingMs,
    long SearingLightRemainingMs,
    long SearingLightCooldownMs,
    long DemiCooldownMs,
    bool HasCarbuncle,
    bool IsIfritReady,
    bool IsTitanReady,
    bool IsGarudaReady,
    bool IsPhoenixReady,
    bool IsSolarBahamutActive);

/// <summary>
/// 召唤师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示以太超流/属性以太进度、
/// 亚灵神显现与灼热之光冷却、三蛮神奥秘就绪状态以及近期决策轨迹。
/// </summary>
internal sealed class SummonerDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<SummonerDebugMetrics> _monitor;

    /// <summary>静态无分配调试采样委托。</summary>
    internal static readonly Func<ICombatFrame, SummonerDebugMetrics> SampleMetrics = static frame =>
    {
        var gauge = frame.JobGauge?.Summoner;
        var summonRemaining = Math.Max(0, gauge?.SummonRemainingMs ?? 0);
        var isSolar = summonRemaining > 0
            && (FrameQuery.Action(frame, SummonerActions.UmbralImpulse.Key)?.IsUsable == true
                || FrameQuery.Action(frame, SummonerActions.UmbralFlare.Key)?.IsUsable == true);
        return new(
            (byte)Math.Clamp(gauge?.AetherflowStacks ?? 0, 0, SummonerJobFacts.AetherflowCap),
            gauge?.Attunement ?? 0,
            gauge?.AttunementType ?? SummonerAttunement.None,
            summonRemaining,
            Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, SummonerJobFacts.SearingLightStatus) ?? 0),
            Math.Max(0, FrameQuery.Action(frame, SummonerActions.SearingLight.Key)?.CooldownRemainingMs ?? 0),
            SummonerPolicy.DemiCooldown(frame),
            gauge?.HasCarbuncle == true,
            gauge?.IsIfritReady == true,
            gauge?.IsTitanReady == true,
            gauge?.IsGarudaReady == true,
            gauge?.IsPhoenixReady == true,
            isSolar);
    };

    /// <summary>创建召唤师调试面板实例。</summary>
    public SummonerDebugPanel(AcrDebugMonitor<SummonerDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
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
        var metrics = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.smn.debug.bar_aetherflow"),
            Math.Clamp(metrics.AetherflowStacks / (float)SummonerJobFacts.AetherflowCap, 0f, 1f),
            $"{metrics.AetherflowStacks}/{SummonerJobFacts.AetherflowCap}"));

        var maxAttune = metrics.AttunementType == SummonerAttunement.Ifrit
            ? SummonerJobFacts.IfritAttunementCap
            : SummonerJobFacts.MaxAttunementCap;
        var attuneLabel = metrics.AttunementType switch
        {
            SummonerAttunement.Ifrit => context.Resolve("ai.smn.debug.attune_ifrit", metrics.AttunementStacks, maxAttune),
            SummonerAttunement.Titan => context.Resolve("ai.smn.debug.attune_titan", metrics.AttunementStacks, maxAttune),
            SummonerAttunement.Garuda => context.Resolve("ai.smn.debug.attune_garuda", metrics.AttunementStacks, maxAttune),
            _ => context.Resolve("ai.smn.debug.attune_none")
        };
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.smn.debug.bar_attunement"),
            maxAttune > 0 ? Math.Clamp(metrics.AttunementStacks / (float)maxAttune, 0f, 1f) : 0f,
            attuneLabel));

        string demiText;
        bool demiHighlight;
        if (metrics.SummonRemainingMs > 0)
        {
            var demiKey = metrics.IsSolarBahamutActive ? "ai.smn.debug.demi_solar"
                : metrics.IsPhoenixReady ? "ai.smn.debug.demi_bahamut"
                : "ai.smn.debug.demi_active";
            demiText = context.Resolve(demiKey, metrics.SummonRemainingMs / 1000.0);
            demiHighlight = true;
        }
        else if (metrics.DemiCooldownMs <= 0)
        {
            demiText = context.Resolve(metrics.IsPhoenixReady ? "ai.smn.debug.ready_phoenix" : "ai.smn.debug.ready");
            demiHighlight = false;
        }
        else
        {
            demiText = context.Resolve("ai.smn.debug.cd_sec", metrics.DemiCooldownMs / 1000.0);
            demiHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.smn.debug.demi"), demiText, demiHighlight));

        AddActiveOrCooldownMetric(
            context,
            snapshot,
            "ai.smn.debug.searing_light",
            metrics.SearingLightRemainingMs,
            metrics.SearingLightCooldownMs,
            "ai.smn.debug.active_sec",
            "ai.smn.debug.ready",
            "ai.smn.debug.cd_sec");

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.smn.debug.gems"),
            context.Resolve(
                "ai.smn.debug.gems_fmt",
                metrics.IsTitanReady ? 1 : 0,
                metrics.IsGarudaReady ? 1 : 0,
                metrics.IsIfritReady ? 1 : 0)));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.smn.debug.carbuncle"),
            context.Resolve(metrics.HasCarbuncle ? "ai.smn.debug.state_on" : "ai.smn.debug.state_off"),
            metrics.HasCarbuncle));

        AddTraceSwitch(context, snapshot, _monitor, "smn-trace-capture", "ai.smn.debug.switch_trace");
    }
}
