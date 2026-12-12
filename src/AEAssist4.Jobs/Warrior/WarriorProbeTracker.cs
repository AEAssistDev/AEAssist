using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Warrior.WarriorGaugeModel;

namespace AEAssist4.Jobs.Warrior;

/// <summary>记录兽魂初值及后续变化，以便对照动作与量谱。</summary>
internal sealed class WarriorProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _builder = new(96);
    private byte? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Warrior || context.Gauge.Warrior is not { } gauge)
        {
            _last = null;
            return;
        }
        if (_last == gauge.Beast)
            return;

        _last = gauge.Beast;
        JobProbeLines.Begin(_builder, "gauge", context.NowMs);
        JobProbeLines.AppendGauge(_builder, context.Gauge);
        JobProbeLines.Field(_builder, BeastField.Name, gauge.Beast);
        sink.Append("gauge", _builder.ToString());
    }
}
