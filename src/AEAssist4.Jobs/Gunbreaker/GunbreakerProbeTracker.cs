using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerGaugeModel;

namespace AEAssist4.Jobs.Gunbreaker;

/// <summary>记录绝枪战士晶壤与续剑连击阶段发生变化的帧。</summary>
internal sealed class GunbreakerProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _builder = new(96);
    private GunbreakerGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Gunbreaker || context.Gauge.Gunbreaker is not { } gauge)
        {
            _last = null;
            return;
        }
        if (_last == gauge)
            return;

        _last = gauge;
        JobProbeLines.Begin(_builder, "gauge", context.NowMs);
        JobProbeLines.AppendGauge(_builder, context.Gauge);
        foreach (var field in Fields)
            JobProbeLines.Field(_builder, field.Name, Read(gauge, field.Slot));
        sink.Append("gauge", _builder.ToString());
    }
}
