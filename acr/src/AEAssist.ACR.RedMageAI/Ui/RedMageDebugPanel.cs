using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.RedMage;

namespace AEAssist.ACR.RedMageAI;

/// <summary>赤魔法师调试面板冷路径指标快照。</summary>
internal readonly record struct RedMageDebugMetrics(
    byte WhiteMana,
    byte BlackMana,
    byte ManaStacks,
    bool DualcastActive,
    long EmboldenRemainingMs,
    long EmboldenCooldownMs,
    byte MagickedSwordplayStacks);

/// <summary>
/// 赤魔法师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示白/黑魔元进度、
/// 魔元化层数、鼓励与连续咏唱状态，以及近期决策轨迹。
/// </summary>
internal sealed class RedMageDebugPanel : PriorityDebugPanelBase
{
    private readonly AcrDebugMonitor<RedMageDebugMetrics> _monitor;

    /// <summary>静态无分配调试采样委托。</summary>
    internal static readonly Func<ICombatFrame, RedMageDebugMetrics> SampleMetrics = static frame =>
    {
        var gauge = frame.JobGauge?.RedMage;
        var playerId = frame.Player.ObjectId;
        var dualcast = (FrameQuery.OwnedStatusRemaining(frame, playerId, RedMageJobFacts.DualcastStatus) ?? 0) > 0;
        var emboldenRemaining = Math.Max(0, FrameQuery.OwnedStatusRemaining(frame, playerId, RedMageJobFacts.EmboldenSelfStatus) ?? 0);
        var emboldenCooldown = Math.Max(0, FrameQuery.Action(frame, RedMageActions.Embolden.Key)?.CooldownRemainingMs ?? 0);
        var swordplay = (byte)(FrameQuery.Status(frame, playerId, RedMageJobFacts.MagickedSwordplayStatus) is { SourceObjectId: var src, Stacks: { } s }
            && src == playerId ? s : 0);
        return new(
            gauge?.WhiteMana ?? 0,
            gauge?.BlackMana ?? 0,
            gauge?.ManaStacks ?? 0,
            dualcast,
            emboldenRemaining,
            emboldenCooldown,
            swordplay);
    };

    /// <summary>创建赤魔法师调试面板实例。</summary>
    public RedMageDebugPanel(AcrDebugMonitor<RedMageDebugMetrics> monitor)
        : base(traceCapacity: 24)
    {
        _monitor = monitor;
    }

    /// <inheritdoc />
    public override string PanelKey => "rdm.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.rdm.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.rdm.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.rdm.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.rdm.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var metrics = _monitor.Metrics;
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.rdm.debug.bar_white"),
            Math.Clamp(metrics.WhiteMana / (float)RedMageJobFacts.ManaCap, 0f, 1f),
            $"{metrics.WhiteMana}/{RedMageJobFacts.ManaCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.rdm.debug.bar_black"),
            Math.Clamp(metrics.BlackMana / (float)RedMageJobFacts.ManaCap, 0f, 1f),
            $"{metrics.BlackMana}/{RedMageJobFacts.ManaCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.rdm.debug.mana_stacks"),
            $"{metrics.ManaStacks}/{RedMageJobFacts.ManaStacksCap}",
            metrics.ManaStacks >= RedMageJobFacts.ManaStacksCap));

        AddActiveOrCooldownMetric(
            context,
            snapshot,
            "ai.rdm.debug.embolden",
            metrics.EmboldenRemainingMs,
            metrics.EmboldenCooldownMs,
            "ai.rdm.debug.active_sec",
            "ai.rdm.debug.ready",
            "ai.rdm.debug.cd_sec");

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.rdm.debug.dualcast"),
            context.Resolve(metrics.DualcastActive ? "ai.rdm.debug.state_on" : "ai.rdm.debug.state_off"),
            metrics.DualcastActive));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.rdm.debug.swordplay"),
            $"{metrics.MagickedSwordplayStacks}/3",
            metrics.MagickedSwordplayStacks > 0));

        AddTraceSwitch(context, snapshot, _monitor, "rdm-trace-capture", "ai.rdm.debug.switch_trace");
    }
}
