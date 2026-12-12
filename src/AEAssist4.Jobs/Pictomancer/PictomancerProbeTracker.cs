using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Pictomancer.PictomancerGaugeModel;

namespace AEAssist4.Jobs.Pictomancer;

/// <summary>记录量谱和画布发生变化的帧。</summary>
internal sealed class PictomancerProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(128);
    private PictomancerGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Pictomancer is not { } gauge)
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
