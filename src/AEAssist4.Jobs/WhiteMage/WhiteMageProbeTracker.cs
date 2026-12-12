using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.WhiteMage.WhiteMageActionTable;

namespace AEAssist4.Jobs.WhiteMage;

/// <summary>在百合层数改变或充能开始时输出职业探针读数。</summary>
internal sealed class WhiteMageProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _builder = new(128);
    private WhiteMageGauge? _last;

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        if (context.Trigger != JobProbeTrigger.Frame)
            return;
        if (!context.HasGauge || context.Gauge.Kind != JobGaugeKind.WhiteMage || context.Gauge.WhiteMage is not { } gauge)
        {
            _last = null;
            return;
        }
        var previous = _last;
        _last = gauge;
        if (previous is { } last && last.Lily == gauge.Lily && last.BloodLily == gauge.BloodLily
            && last.LilyRemainingMs >= gauge.LilyRemainingMs)
            return;

        JobProbeLines.Begin(_builder, "gauge", context.NowMs);
        JobProbeLines.AppendGauge(_builder, context.Gauge);
        _builder.Append(':').Append(HealingLilyField.Name).Append('=').Append(gauge.Lily)
            .Append(',').Append(BloodLilyField.Name).Append('=').Append(gauge.BloodLily)
            .Append(',').Append(LilyRemainingField.Name).Append('=').Append(gauge.LilyRemainingMs);
        sink.Append("gauge", _builder.ToString());
    }
}
