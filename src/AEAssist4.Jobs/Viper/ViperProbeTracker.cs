using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Viper.ViperGaugeModel;

namespace AEAssist4.Jobs.Viper;

/// <summary>记录蝰蛇剑士量谱初值及后续变化帧，供离线探针与真机诊断对照。</summary>
internal sealed class ViperProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _builder = new(160);
    private ViperGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Viper || context.Gauge.Viper is not { } gauge)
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
