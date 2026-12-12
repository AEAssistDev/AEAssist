using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Reaper.ReaperGaugeModel;

namespace AEAssist4.Jobs.Reaper;

/// <summary>在钐镰客灵魂、魂衣、虚空魂或夜游魂发生变化时输出职业探针读数。</summary>
internal sealed class ReaperProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(128);
    private ReaperGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Reaper || context.Gauge.Reaper is not { } gauge)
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
