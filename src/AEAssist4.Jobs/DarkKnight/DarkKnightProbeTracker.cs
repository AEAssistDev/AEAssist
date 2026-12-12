using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.DarkKnight.DarkKnightGaugeModel;

namespace AEAssist4.Jobs.DarkKnight;

/// <summary>记录暗黑骑士量谱发生变化的帧，以便对照动作与量谱。</summary>
internal sealed class DarkKnightProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(128);
    private DarkKnightGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.DarkKnight || context.Gauge.DarkKnight is not { } gauge)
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
