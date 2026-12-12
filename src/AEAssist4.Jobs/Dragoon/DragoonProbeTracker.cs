using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Dragoon.DragoonGaugeModel;

namespace AEAssist4.Jobs.Dragoon;

/// <summary>在龙骑士龙眼、天龙眼或苍天龙血发生变化时输出职业探针读数。</summary>
internal sealed class DragoonProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(128);
    private DragoonGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Dragoon || context.Gauge.Dragoon is not { } gauge)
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
