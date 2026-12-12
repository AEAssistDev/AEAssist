using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Sage.SageGaugeModel;

namespace AEAssist4.Jobs.Sage;

/// <summary>在蛇胆、蛇刺、均衡状态或充能重置发生变化时输出贤者量谱探针。</summary>
internal sealed class SageProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(128);
    private SageGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Sage || context.Gauge.Sage is not { } gauge)
        {
            _last = null;
            return;
        }

        var previous = _last;
        _last = gauge;
        if (previous is { } last
            && last.Addersgall == gauge.Addersgall
            && last.Addersting == gauge.Addersting
            && last.Eukrasia == gauge.Eukrasia
            && last.AddersgallRemainingMs >= gauge.AddersgallRemainingMs)
        {
            return;
        }

        JobProbeLines.Begin(_buffer, "gauge", context.NowMs);
        JobProbeLines.AppendGauge(_buffer, context.Gauge);
        foreach (var field in Fields)
            JobProbeLines.Field(_buffer, field.Name, Read(gauge, field.Slot));
        sink.Append("gauge", _buffer.ToString());
    }
}
