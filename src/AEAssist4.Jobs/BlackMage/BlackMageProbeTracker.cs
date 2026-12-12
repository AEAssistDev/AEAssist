using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlackMage.BlackMageGaugeModel;

namespace AEAssist4.Jobs.BlackMage;

/// <summary>记录黑魔法师量谱槽位发生变化的帧。</summary>
internal sealed class BlackMageProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(160);
    private BlackMageGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.BlackMage is not { } gauge)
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
        JobProbeLines.Field(_buffer, "enochianRemainingMs", gauge.EnochianRemainingMs);
        sink.Append("gauge", _buffer.ToString());
    }
}
