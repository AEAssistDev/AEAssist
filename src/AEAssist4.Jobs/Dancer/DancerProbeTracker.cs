using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Dancer.DancerGaugeModel;

namespace AEAssist4.Jobs.Dancer;

/// <summary>在舞者灵光、幻扇或舞步状态发生变化时输出职业探针读数。</summary>
internal sealed class DancerProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(128);
    private DancerGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Dancer || context.Gauge.Dancer is not { } gauge)
        {
            _last = null;
            return;
        }

        if (_last == gauge)
            return;

        _last = gauge;
        JobProbeLines.Begin(_buffer, "gauge", context.NowMs);
        JobProbeLines.AppendGauge(_buffer, context.Gauge);
        foreach (var field in Fields)
            JobProbeLines.Field(_buffer, field.Name, Read(gauge, field.Slot));
        sink.Append("gauge", _buffer.ToString());
    }
}
