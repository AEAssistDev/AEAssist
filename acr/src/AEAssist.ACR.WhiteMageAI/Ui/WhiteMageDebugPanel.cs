using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.WhiteMage;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>
/// 白魔法师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示百合进度条、红花与神速咏唱/MP 状态、
/// 神圣视线层数及近期优先级决策轨迹。
/// </summary>
internal sealed class WhiteMageDebugPanel : PriorityDebugPanelBase
{
    private readonly WhiteMagePolicy _policy;

    /// <summary>创建白魔法师调试面板实例。</summary>
    public WhiteMageDebugPanel(WhiteMagePolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "whm.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.whm.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.whm.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.whm.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.whm.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var lilyFraction = Math.Clamp(_policy.Lily / (float)WhiteMageJobFacts.LilyCap, 0f, 1f);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.whm.debug.bar_lily"),
            lilyFraction,
            $"{_policy.Lily}/{WhiteMageJobFacts.LilyCap} ({_policy.LilyTimerMs / 1000.0:F1}s)"));

        var bloodFraction = Math.Clamp(_policy.BloodLily / (float)WhiteMageJobFacts.LilyCap, 0f, 1f);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.whm.debug.bar_blood_lily"),
            bloodFraction,
            $"{_policy.BloodLily}/{WhiteMageJobFacts.LilyCap}"));

        string presenceText;
        bool presenceHighlight;
        if (_policy.PresenceRemainingMs > 0)
        {
            presenceText = context.Resolve("ai.whm.debug.active_sec", _policy.PresenceRemainingMs / 1000.0);
            presenceHighlight = true;
        }
        else if (_policy.PresenceCooldownMs <= 0)
        {
            presenceText = context.Resolve("ai.whm.debug.ready");
            presenceHighlight = false;
        }
        else
        {
            presenceText = context.Resolve("ai.whm.debug.cd_sec", _policy.PresenceCooldownMs / 1000.0);
            presenceHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.whm.debug.presence"), presenceText, presenceHighlight));
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.whm.debug.sacred_sight"),
            context.Resolve("ai.whm.debug.stacks_fmt", _policy.SacredSightStacks)));
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.whm.debug.mp"),
            $"{_policy.PlayerMp}/10000"));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "whm-trace-capture",
            context.Resolve("ai.whm.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
