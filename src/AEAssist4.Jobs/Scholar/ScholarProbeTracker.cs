using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Scholar.ScholarGaugeModel;

namespace AEAssist4.Jobs.Scholar;

/// <summary>在学者以太超流、异想以太或炽天使计时变化时输出职业探针读数。</summary>
internal sealed class ScholarProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _builder = new(128);
    private ScholarGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Scholar || context.Gauge.Scholar is not { } gauge)
        {
            _last = null;
            return;
        }

        if (_last == gauge)
            return;

        _last = gauge;
        JobProbeLines.Begin(_builder, "gauge", context.NowMs);
        JobProbeLines.AppendGauge(_builder, context.Gauge);
        foreach (var field in SnapshotFields)
            JobProbeLines.Field(_builder, field.Name, Read(gauge, field.Slot));
        sink.Append("gauge", _builder.ToString());
    }
}
