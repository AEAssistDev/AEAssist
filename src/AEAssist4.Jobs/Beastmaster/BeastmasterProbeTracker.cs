using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Beastmaster.BeastmasterGaugeModel;

namespace AEAssist4.Jobs.Beastmaster;

/// <summary>记录驯兽师量谱状态变化帧的探针追踪器。</summary>
internal sealed class BeastmasterProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(160);
    private BeastmasterGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Beastmaster is not { } gauge)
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
