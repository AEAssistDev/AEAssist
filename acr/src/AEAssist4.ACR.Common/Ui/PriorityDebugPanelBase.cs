using System.Globalization;
using System.Numerics;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.ACR.Common;

/// <summary>
/// ACR 独立优先级调试面板基类：开箱即用渲染本地化标题、状态指标网格、资源进度条、
/// 近期优先级决策轨迹（<see cref="DecisionTraceRing"/>）与调试开关，并允许子类通过 <see cref="DrawExtra"/> 扩展。
/// </summary>
public abstract class PriorityDebugPanelBase : IAcrStandalonePanel
{
    private readonly PriorityDebugSnapshot _snapshot;
    private readonly (long SampledAtMs, long OriginMs, string? Text)[] _timestampCache;
    private UiToastState _copyTraceToast;
    private long _traceOriginMs = long.MinValue;
    private int _timestampCacheNext;
    private string? _cachedCopyLabelSource;
    private string _cachedCopyButtonLabel = string.Empty;

    /// <summary>初始化调试面板基类。</summary>
    protected PriorityDebugPanelBase(int traceCapacity = 24)
    {
        _snapshot = new PriorityDebugSnapshot(traceCapacity);
        _timestampCache = new (long, long, string?)[Math.Max(1, traceCapacity)];
    }

    /// <inheritdoc />
    public abstract string PanelKey { get; }

    /// <inheritdoc />
    public abstract string TitleKey { get; }

    /// <inheritdoc />
    public virtual bool DefaultOpen => true;

    /// <inheritdoc />
    public virtual bool DefaultPoppedOut => false;

    /// <summary>可选指标区块标题键；空串时不画分组标题。</summary>
    protected virtual string MetricsHeaderKey => string.Empty;

    /// <summary>可选轨迹区块标题键；空串时不画分组标题。</summary>
    protected virtual string TraceHeaderKey => string.Empty;

    /// <summary>可选开关区块标题键；空串时不画分组标题。</summary>
    protected virtual string SwitchesHeaderKey => string.Empty;

    /// <summary>开关与进度条高亮主色。</summary>
    protected virtual Vector4 AccentColor => UiColors.Info;

    /// <summary>由子类填充当前帧的指标、进度条、开关及决策轨迹。</summary>
    protected abstract void PopulateSnapshot(IAcrPanelContext context, PriorityDebugSnapshot snapshot);

    /// <summary>可选扩展绘制区域；在标准调试区之后调用。</summary>
    protected virtual void DrawExtra(IAcrPanelContext context) { }

    /// <summary>向调试快照添加标准决策轨迹采集开关，并采集当前轨迹条目。</summary>
    protected static void AddTraceSwitch<TMetrics>(
        IAcrPanelContext context,
        PriorityDebugSnapshot snapshot,
        AcrDebugMonitor<TMetrics> monitor,
        string switchKey,
        string labelKey)
        where TMetrics : struct
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(monitor);

        snapshot.Switches.Add(new DebugSwitchEntry(
            switchKey,
            context.Resolve(labelKey),
            !monitor.TraceCapturePaused,
            enabled => monitor.TraceCapturePaused = !enabled));
        snapshot.CaptureTrace(monitor.Trace);
    }

    /// <summary>向调试快照添加「生效中 / 就绪 / 冷却中」三态状态指标行。</summary>
    protected static void AddActiveOrCooldownMetric(
        IAcrPanelContext context,
        PriorityDebugSnapshot snapshot,
        string labelKey,
        long activeRemainingMs,
        long cooldownRemainingMs,
        string activeFmtKey,
        string readyKey,
        string cooldownFmtKey,
        bool highlightWhenActive = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(snapshot);

        string text;
        bool highlight;
        if (activeRemainingMs > 0)
        {
            text = context.Resolve(activeFmtKey, activeRemainingMs / 1000.0);
            highlight = highlightWhenActive;
        }
        else if (cooldownRemainingMs <= 0)
        {
            text = context.Resolve(readyKey);
            highlight = false;
        }
        else
        {
            text = context.Resolve(cooldownFmtKey, cooldownRemainingMs / 1000.0);
            highlight = false;
        }

        snapshot.Metrics.Add(new MetricEntry(context.Resolve(labelKey), text, highlight));
    }

    /// <summary>将采样毫秒格式化为相对于起点的 <c>mm:ss.f</c> 时间文本。</summary>
    public static string FormatTraceTimestamp(long sampledAtMs, long originMs)
    {
        var deltaMs = Math.Max(0L, sampledAtMs - originMs);
        var totalTenths = deltaMs / 100L;
        var tenths = totalTenths % 10L;
        var totalSeconds = totalTenths / 10L;
        var seconds = totalSeconds % 60L;
        var minutes = totalSeconds / 60L;
        return string.Create(CultureInfo.InvariantCulture, $"{minutes:D2}:{seconds:D2}.{tenths:D1}");
    }

    /// <summary>将决策轨迹切片格式化为可复制到剪贴板的多行文本（最新在前）。</summary>
    public static string BuildTraceCopyText(ReadOnlySpan<DecisionTraceEntry> traces, long originMs)
    {
        if (traces.Length == 0)
            return string.Empty;

        var sb = new StringBuilder(traces.Length * 48);
        for (var i = traces.Length - 1; i >= 0; i--)
        {
            ref readonly var entry = ref traces[i];
            sb.Append('[')
              .Append(FormatTraceTimestamp(entry.SampledAtMs, originMs))
              .Append("] ")
              .Append(entry.Lane)
              .Append(' ')
              .Append(entry.RuleId);
            if (!string.IsNullOrEmpty(entry.ActionKey.Value))
                sb.Append(' ').Append(entry.ActionKey.Value);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <inheritdoc />
    public void Draw(IAcrPanelContext context)
    {
        _snapshot.Clear();
        PopulateSnapshot(context, _snapshot);

        UiText.Label(context.Resolve(TitleKey));
        UiLayout.Divider();

        if (_snapshot.Metrics.Count > 0)
        {
            if (!string.IsNullOrEmpty(MetricsHeaderKey))
                UiText.Disabled(context.Resolve(MetricsHeaderKey));

            for (var i = 0; i < _snapshot.Metrics.Count; i++)
            {
                var metric = _snapshot.Metrics[i];
                MetricGrid.MetricRow(metric.Label, metric.Value, metric.Highlight);
            }
        }

        if (_snapshot.Bars.Count > 0)
        {
            UiLayout.Spacer();
            for (var i = 0; i < _snapshot.Bars.Count; i++)
            {
                var bar = _snapshot.Bars[i];
                MetricGrid.ProgressRow(bar.Label, bar.Fraction, bar.OverlayText, fillColor: AccentColor);
            }
        }

        if (_snapshot.Switches.Count > 0)
        {
            UiLayout.Spacer();
            if (!string.IsNullOrEmpty(SwitchesHeaderKey))
                UiText.Disabled(context.Resolve(SwitchesHeaderKey));

            for (var i = 0; i < _snapshot.Switches.Count; i++)
            {
                var sw = _snapshot.Switches[i];
                if (i > 0)
                    ImGui.SameLine();
                var pillSize = PillToggle.MeasureScreen(sw.Label, 24f, 10f);
                if (PillToggle.Draw(sw.Key, sw.Label, sw.IsOn, AccentColor, pillSize))
                    sw.OnToggle(!sw.IsOn);
            }
        }

        if (_snapshot.TraceCount == 0)
        {
            _traceOriginMs = long.MinValue;
        }
        else
        {
            UiLayout.Spacer();
            var traces = _snapshot.Traces;
            if (_traceOriginMs == long.MinValue || traces[0].SampledAtMs < _traceOriginMs)
                _traceOriginMs = traces[0].SampledAtMs;

            var nowMs = (long)(ImGui.GetTime() * 1_000.0);
            if (!string.IsNullOrEmpty(TraceHeaderKey))
            {
                UiText.Disabled(context.Resolve(TraceHeaderKey));
                ImGui.SameLine();
            }
            DrawCopyTraceControls(context, traces, nowMs);

            for (var i = traces.Length - 1; i >= 0; i--)
            {
                ref readonly var entry = ref traces[i];
                var ts = GetCachedTraceTimestamp(entry.SampledAtMs, _traceOriginMs);
                var (laneLabel, laneColor) = entry.Lane switch
                {
                    ResolverLane.Always => ("Always", UiColors.Warning),
                    ResolverLane.Gcd => ("Gcd", UiColors.StateRunning),
                    ResolverLane.Ogcd => ("Ogcd", UiColors.Highlight),
                    ResolverLane.Pull => ("Pull", UiColors.Warning),
                    _ => ("Unknown", UiColors.Warning),
                };
                MetricGrid.TraceRow(ts, laneLabel, entry.RuleId, entry.ActionKey.Value, laneColor);
            }
        }

        DrawExtra(context);
    }

    private string GetCachedTraceTimestamp(long sampledAtMs, long originMs)
    {
        for (var i = 0; i < _timestampCache.Length; i++)
        {
            ref readonly var slot = ref _timestampCache[i];
            if (slot.Text is not null && slot.SampledAtMs == sampledAtMs && slot.OriginMs == originMs)
                return slot.Text;
        }

        var formatted = FormatTraceTimestamp(sampledAtMs, originMs);
        _timestampCache[_timestampCacheNext] = (sampledAtMs, originMs, formatted);
        _timestampCacheNext = (_timestampCacheNext + 1) % _timestampCache.Length;
        return formatted;
    }

    private void DrawCopyTraceControls(IAcrPanelContext context, ReadOnlySpan<DecisionTraceEntry> traces, long nowMs)
    {
        var copyLabel = context.Resolve("combat.debug_copy_trace"); // 复制轨迹
        if (!ReferenceEquals(copyLabel, _cachedCopyLabelSource) && !string.Equals(copyLabel, _cachedCopyLabelSource, StringComparison.Ordinal))
        {
            _cachedCopyLabelSource = copyLabel;
            _cachedCopyButtonLabel = string.Concat(copyLabel, "##copy-trace");
        }

        if (ScaledButton.Small(_cachedCopyButtonLabel))
        {
            ImGui.SetClipboardText(BuildTraceCopyText(traces, _traceOriginMs));
            _copyTraceToast.Show(context.Resolve("combat.copied_toast"), nowMs); // 已复制
        }

        UiToast.DrawSameLine(ref _copyTraceToast, nowMs);
    }
}
