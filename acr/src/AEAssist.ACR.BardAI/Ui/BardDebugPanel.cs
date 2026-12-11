using AEAssist.ACR.BardAI.Core;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Ui;

/// <summary>
/// 诗人独立调试面板：继承 <see cref="PriorityDebugPanelBase"/>，可在 ACR 总览内嵌展示或弹出为独立浮窗，
/// 实时显示战歌进度条、爆发窗状态/冷却、灵魂之声/诗心/尾音、主副目标 DoT 计时、最近优先级命中轨迹与采集开关。
/// </summary>
public sealed class BardDebugPanel : PriorityDebugPanelBase
{
    private readonly BardRuntimeState _runtime;
    private readonly BardControl _control;

    /// <summary>创建诗人调试面板实例。</summary>
    public BardDebugPanel(BardRuntimeState runtime, BardControl control)
        : base(traceCapacity: 24)
    {
        _runtime = runtime;
        _control = control;
    }

    /// <inheritdoc />
    public override string PanelKey => "bard.debug";

    /// <inheritdoc />
    public override string TitleKey => "ai.bard.debug.title";

    /// <inheritdoc />
    protected override string MetricsHeaderKey => "ai.bard.debug.metrics";

    /// <inheritdoc />
    protected override string TraceHeaderKey => "ai.bard.debug.trace";

    /// <inheritdoc />
    protected override string SwitchesHeaderKey => "ai.bard.debug.switches";

    /// <summary>填充当前帧调试快照（仅在面板实际绘制或测试校验时调用）。</summary>
    internal void BuildSnapshotForTest(IAcrPanelContext context, PriorityDebugSnapshot snapshot) =>
        PopulateSnapshot(context, snapshot);

    /// <inheritdoc />
    protected override void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot)
    {
        var song = _runtime.ActiveSong;
        var songNameKey = song switch
        {
            BardSong.WanderersMinuet => "ai.bard.action.wanderers-minuet",
            BardSong.MagesBallad => "ai.bard.action.mages-ballad",
            BardSong.ArmysPaeon => "ai.bard.action.armys-paeon",
            _ => "ai.bard.debug.song_none",
        };
        var songName = context.Resolve(songNameKey);
        var songFraction = song == BardSong.None
            ? 0f
            : Math.Clamp(_runtime.SongRemainingMs / (float)BardJobFacts.SongDurationMs, 0f, 1f);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.bard.debug.bar_song"),
            songFraction,
            song == BardSong.None
                ? songName
                : $"{songName} ({_runtime.SongRemainingMs / 1000.0:F1}s)"));

        var svFraction = Math.Clamp(_runtime.SoulVoice / 100f, 0f, 1f);
        snapshot.Bars.Add(new ProgressEntry(
            context.Resolve("ai.bard.debug.bar_soul_voice"),
            svFraction,
            $"{_runtime.SoulVoice}/100"));

        var (burstText, burstHighlight) = FormatBurstStatus(context);
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.bard.debug.burst_status"), burstText, burstHighlight));
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.bard.debug.gauge"),
            context.Resolve("ai.bard.debug.gauge_fmt", _runtime.Repertoire, _runtime.CodaCount)));

        var primaryDotText = _runtime.HasPrimaryTarget
            ? context.Resolve(
                "ai.bard.debug.dot_timers",
                _runtime.PrimaryCausticRemainingMs / 1000.0,
                _runtime.PrimaryStormRemainingMs / 1000.0)
            : context.Resolve("ai.bard.debug.none");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.bard.debug.primary_dot"), primaryDotText));

        var secondaryDotText = _runtime.HasSecondaryDotTarget
            ? context.Resolve(
                "ai.bard.debug.dot_timers",
                _runtime.SecondaryCausticRemainingMs / 1000.0,
                _runtime.SecondaryStormRemainingMs / 1000.0)
            : context.Resolve("ai.bard.debug.none");
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.bard.debug.secondary_dot"), secondaryDotText));

        var dotModeKey = _control.EffectiveDotMode switch
        {
            BardDotMode.Single => "ai.bard.debug.dot_mode_single",
            BardDotMode.Off => "ai.bard.debug.dot_mode_off",
            _ => "ai.bard.debug.dot_mode_normal",
        };
        snapshot.Metrics.Add(new MetricEntry(context.Resolve("ai.bard.debug.dot_mode"), context.Resolve(dotModeKey)));
        snapshot.Metrics.Add(new MetricEntry(
            context.Resolve("ai.bard.debug.hold_apex"),
            context.Resolve(_control.HoldApex ? "ai.bard.debug.state_on" : "ai.bard.debug.state_off"),
            _control.HoldApex));

        snapshot.Switches.Add(new DebugSwitchEntry(
            "bard-trace-capture",
            context.Resolve("ai.bard.debug.switch_trace"),
            !_runtime.TraceCapturePaused,
            enabled => _runtime.TraceCapturePaused = !enabled));

        snapshot.CaptureTrace(_runtime.Trace);
    }

    private (string Text, bool Highlight) FormatBurstStatus(IAcrPanelContext context)
    {
        if (_runtime.InBurst)
        {
            var remMs = Math.Max(
                _runtime.RagingRemainingMs,
                Math.Max(_runtime.BattleVoiceRemainingMs, _runtime.RadiantFinaleRemainingMs));
            return (context.Resolve("ai.bard.debug.burst_active", remMs / 1000.0), true);
        }

        if (_control.BurstBlocked)
            return (context.Resolve("ai.bard.debug.burst_suppressed"), false);

        var nowMs = _runtime.LastSampledAtMs;
        if (nowMs != long.MinValue && _runtime.IsBurstLockedForRecovery(nowMs))
            return (context.Resolve("ai.bard.debug.burst_locked"), false);

        if (_runtime.RagingCooldownMs <= 0)
            return (context.Resolve("ai.bard.debug.burst_ready"), false);

        return (context.Resolve("ai.bard.debug.burst_cd", _runtime.RagingCooldownMs / 1000.0), false);
    }
}
