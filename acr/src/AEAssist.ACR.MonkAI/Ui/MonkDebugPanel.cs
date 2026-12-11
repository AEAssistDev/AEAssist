using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Monk;

namespace AEAssist.ACR.MonkAI;

/// <summary>
/// 武僧独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，展示斗气与兽形查克拉进度条、
/// 命轮、三系功力、当前身形、红莲/金兰/疾风/震脚冷却及近期决策轨迹。
/// </summary>
internal sealed class MonkDebugPanel : PriorityDebugPanelBase
{
    private readonly MonkPolicy _policy;

    /// <summary>创建武僧调试面板实例。</summary>
    public MonkDebugPanel(MonkPolicy policy)
        : base(traceCapacity: 24)
    {
        _policy = policy;
    }

    /// <inheritdoc />
    public override string PanelKey => "mnk.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.mnk.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.mnk.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.mnk.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.mnk.debug.switches";

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.mnk.debug.bar_chakra"),
            Math.Clamp(_policy.Chakra / (float)MonkJobFacts.ChakraCap, 0f, 1f),
            $"{_policy.Chakra}/{MonkJobFacts.ChakraCap}"));

        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.mnk.debug.bar_beast"),
            Math.Clamp(_policy.BeastChakraCountNow / (float)MonkJobFacts.BeastChakraCount, 0f, 1f),
            $"{_policy.BeastChakraCountNow}/{MonkJobFacts.BeastChakraCount}"));

        var nadiKey = (_policy.LunarNadiOpen, _policy.SolarNadiOpen) switch
        {
            (true, true) => "ai.mnk.debug.nadi_both",
            (true, false) => "ai.mnk.debug.nadi_lunar",
            (false, true) => "ai.mnk.debug.nadi_solar",
            _ => "ai.mnk.debug.nadi_none"
        };
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.mnk.debug.nadi"),
            context.Resolve(nadiKey),
            _policy.LunarNadiOpen || _policy.SolarNadiOpen));

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.mnk.debug.fury"),
            context.Resolve("ai.mnk.debug.fury_fmt", _policy.OpoOpoFury, _policy.RaptorFury, _policy.CoeurlFury)));

        var formText = _policy.ActiveFormKind switch
        {
            5 => context.Resolve("ai.mnk.debug.form_pb", _policy.PerfectBalanceStacksNow),
            4 => context.Resolve("ai.mnk.debug.form_formless"),
            3 => context.Resolve("ai.mnk.debug.form_coeurl"),
            2 => context.Resolve("ai.mnk.debug.form_raptor"),
            1 => context.Resolve("ai.mnk.debug.form_opo"),
            _ => context.Resolve("ai.mnk.debug.form_none")
        };
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.mnk.debug.form"), formText, _policy.ActiveFormKind > 0));

        AddCooldownMetric(context, snapshot, "ai.mnk.debug.rof", _policy.RiddleOfFireRemainingMs, _policy.RiddleOfFireCooldownMs);
        AddCooldownMetric(context, snapshot, "ai.mnk.debug.brotherhood", _policy.BrotherhoodRemainingMs, _policy.BrotherhoodCooldownMs);
        AddCooldownMetric(context, snapshot, "ai.mnk.debug.row", _policy.RiddleOfWindRemainingMs, _policy.RiddleOfWindCooldownMs);

        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.mnk.debug.pb"),
            context.Resolve("ai.mnk.debug.charges_fmt", _policy.PerfectBalanceCharges),
            _policy.PerfectBalanceCharges > 0));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "mnk-trace-capture",
            context.Resolve("ai.mnk.debug.switch_trace"),
            !_policy.TraceCapturePaused,
            enabled => _policy.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_policy.Trace);
    }

    private static void AddCooldownMetric(
        IAcrPanelContext context,
        PriorityDebugSnapshot snapshot,
        string labelKey,
        long remainingMs,
        long cooldownMs)
    {
        string text;
        bool highlight;
        if (remainingMs > 0)
        {
            text = context.Resolve("ai.mnk.debug.active_sec", remainingMs / 1000.0);
            highlight = true;
        }
        else if (cooldownMs <= 0)
        {
            text = context.Resolve("ai.mnk.debug.ready");
            highlight = false;
        }
        else
        {
            text = context.Resolve("ai.mnk.debug.cd_sec", cooldownMs / 1000.0);
            highlight = false;
        }

        snapshot.Metrics.Add(new MetricEntry(context.Resolve(labelKey), text, highlight));
    }
}
