using System.Globalization;
using System.Numerics;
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

    /// <summary>初始化调试面板基类。</summary>
    protected PriorityDebugPanelBase(int traceCapacity = 24)
    {
        _snapshot = new PriorityDebugSnapshot(traceCapacity);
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

        if (_snapshot.TraceCount > 0)
        {
            UiLayout.Spacer();
            if (!string.IsNullOrEmpty(TraceHeaderKey))
                UiText.Disabled(context.Resolve(TraceHeaderKey));

            var traces = _snapshot.Traces;
            for (var i = traces.Length - 1; i >= 0; i--)
            {
                ref readonly var entry = ref traces[i];
                var ts = entry.SampledAtMs.ToString(CultureInfo.InvariantCulture);
                var laneColor = entry.Lane switch
                {
                    ResolverLane.Gcd => UiColors.StateRunning,
                    ResolverLane.Ogcd => UiColors.Highlight,
                    _ => UiColors.Warning,
                };
                MetricGrid.TraceRow(ts, entry.Lane.ToString(), entry.RuleId, entry.ActionKey.Value, laneColor);
            }
        }

        DrawExtra(context);
    }
}
