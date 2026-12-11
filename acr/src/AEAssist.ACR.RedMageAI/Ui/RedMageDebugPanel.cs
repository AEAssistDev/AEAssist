using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.RedMage;

namespace AEAssist.ACR.RedMageAI;

/// <summary>
/// 赤魔法师独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示白/黑魔元进度、
/// 魔元化层数、鼓励与连续咏唱状态，以及近期决策轨迹。
/// </summary>
internal sealed class RedMageDebugPanel : PriorityDebugPanelBase
{
    private readonly RedMagePolicy _policy;

    /// <summary>创建赤魔法师调试面板实例。</summary>
    public RedMageDebugPanel(RedMagePolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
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
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.rdm.debug.bar_white"),
            Math.Clamp(_policy.WhiteMana / (float)RedMageJobFacts.ManaCap, 0f, 1f),
            $"{_policy.WhiteMana}/{RedMageJobFacts.ManaCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.rdm.debug.bar_black"),
            Math.Clamp(_policy.BlackMana / (float)RedMageJobFacts.ManaCap, 0f, 1f),
            $"{_policy.BlackMana}/{RedMageJobFacts.ManaCap}"));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.rdm.debug.mana_stacks"),
            $"{_policy.ManaStacks}/{RedMageJobFacts.ManaStacksCap}",
            _policy.ManaStacks >= RedMageJobFacts.ManaStacksCap));

        string emboldenText;
        bool emboldenHighlight;
        if (_policy.EmboldenRemainingMs > 0)
        {
            emboldenText = context.Resolve("ai.rdm.debug.active_sec", _policy.EmboldenRemainingMs / 1000.0);
            emboldenHighlight = true;
        }
        else if (_policy.EmboldenCooldownMs <= 0)
        {
            emboldenText = context.Resolve("ai.rdm.debug.ready");
            emboldenHighlight = false;
        }
        else
        {
            emboldenText = context.Resolve("ai.rdm.debug.cd_sec", _policy.EmboldenCooldownMs / 1000.0);
            emboldenHighlight = false;
        }
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.rdm.debug.embolden"), emboldenText, emboldenHighlight));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.rdm.debug.dualcast"),
            context.Resolve(_policy.DualcastActive ? "ai.rdm.debug.state_on" : "ai.rdm.debug.state_off"),
            _policy.DualcastActive));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.rdm.debug.swordplay"),
            $"{_policy.MagickedSwordplayStacks}/3",
            _policy.MagickedSwordplayStacks > 0));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "rdm-trace-capture",
            context.Resolve("ai.rdm.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }
}
