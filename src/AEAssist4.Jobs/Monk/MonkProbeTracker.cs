using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Monk.MonkGaugeModel;

namespace AEAssist4.Jobs.Monk;

/// <summary>记录武僧量谱和脉轮/命轮/功力发生变化的帧。</summary>
internal sealed class MonkProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(160);
    private MonkGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Monk || context.Gauge.Monk is not { } gauge)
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
