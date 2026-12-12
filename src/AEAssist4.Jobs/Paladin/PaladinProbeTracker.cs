using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Paladin.PaladinGaugeModel;

namespace AEAssist4.Jobs.Paladin;

/// <summary>记录忠义初值及后续变化，以便对照动作与量谱。</summary>
internal sealed class PaladinProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _builder = new(96);
    private byte? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Paladin || context.Gauge.Paladin is not { } gauge)
        {
            _last = null;
            return;
        }
        if (_last == gauge.Oath)
            return;

        _last = gauge.Oath;
        JobProbeLines.Begin(_builder, "gauge", context.NowMs);
        JobProbeLines.AppendGauge(_builder, context.Gauge);
        JobProbeLines.Field(_builder, OathFieldName, gauge.Oath);
        sink.Append("gauge", _builder.ToString());
    }
}
