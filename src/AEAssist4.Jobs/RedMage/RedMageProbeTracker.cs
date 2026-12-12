using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageGaugeModel;

namespace AEAssist4.Jobs.RedMage;

/// <summary>记录黑白魔元与魔元化层数发生变化的帧。</summary>
internal sealed class RedMageProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(128);
    private RedMageGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.RedMage is not { } gauge)
        {
            _last = null;
            return;
        }
        if (_last == gauge)
            return;

        _last = gauge;
        JobProbeLines.Begin(_buffer, "gauge", context.NowMs);
        JobProbeLines.AppendGauge(_buffer, context.Gauge);
        for (var i = 0; i < Fields.Count; i++)
        {
            var field = Fields[i];
            JobProbeLines.Field(_buffer, field.Name, Read(gauge, field.Slot));
        }

        sink.Append("gauge", _buffer.ToString());
    }
}
