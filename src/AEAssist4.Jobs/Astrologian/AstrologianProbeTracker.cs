using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Astrologian.AstrologianGaugeModel;

namespace AEAssist4.Jobs.Astrologian;

/// <summary>在占星卡牌槽位或抽卡组发生变化时输出职业探针读数。</summary>
internal sealed class AstrologianProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _buffer = new(128);
    private AstrologianGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.Astrologian || context.Gauge.Astrologian is not { } gauge)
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
