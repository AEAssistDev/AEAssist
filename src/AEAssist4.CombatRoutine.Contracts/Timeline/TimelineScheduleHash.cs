using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 副本轴的内容指纹（职业无关）：同样的副本轴得到同样的哈希，改一个窗口、事件或阶段图就变。
///
/// <para>
/// 用途是把任意职业的应对轴载荷绑到它所对应的副本轴上：副本轴修改后哈希即变，
/// 加载方与消费方据此拒绝错配的应对轴/职业轴。规范化采用固定顺序文本，不依赖 JSON 序列化器实现。
/// </para>
/// </summary>
public static class TimelineScheduleHash
{
    /// <summary>计算一份副本轴的内容哈希（十六进制小写，16 字符）。</summary>
    /// <param name="schedule">副本轴本体。</param>
    public static string Of(TimelineSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        var builder = new StringBuilder(512);
        builder.Append("length=").Append(schedule.LengthMs.ToString(CultureInfo.InvariantCulture)).Append('\n');

        foreach (var segment in schedule.Segments)
        {
            builder.Append("segment=").Append(segment.StartMs.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(segment.EndMs.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(((byte)segment.Window).ToString(CultureInfo.InvariantCulture))
                .Append('\n');
        }

        foreach (var entry in schedule.DotBlacklist)
        {
            builder.Append("dotBlacklist=").Append(entry.DataId.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        foreach (var target in schedule.Targets)
        {
            builder.Append("target=").Append(target.Id).Append(',')
                .Append(target.DataId.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(((byte)target.Role).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(target.SpawnMs.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(target.DespawnMs?.ToString(CultureInfo.InvariantCulture) ?? "-").Append('\n');
        }

        foreach (var window in schedule.BurstWindows)
        {
            builder.Append("burst=").Append(window.StartMs.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(window.EndMs.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(((byte)window.Mode).ToString(CultureInfo.InvariantCulture))
                .Append('\n');
        }

        // 当 Events 为空且 PhaseGraph 为 null 时不追加额外文本，以保持既有纯段轴的哈希与已发布 responses/*.json 一致。
        foreach (var ev in schedule.Events)
            AppendEvent(builder, "event=", ev);

        if (schedule.PhaseGraph is { } graph)
        {
            builder.Append("phaseGraph=").Append(graph.InitialPhaseId).Append('\n');
            foreach (var phase in graph.Phases)
            {
                builder.Append("phase=").Append(phase.Id)
                    .Append(',').Append(phase.Name ?? "-")
                    .Append(',').Append(phase.Reentrant ? '1' : '0')
                    .Append(',');
                AppendTrigger(builder, phase.EntryTrigger);
                builder.Append('\n');

                foreach (var script in phase.Windows)
                {
                    builder.Append("phaseWin=").Append(script.OffsetMs.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(script.DurationMs.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(((byte)script.Window).ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(script.TargetId ?? "-").Append('\n');
                }

                foreach (var ev in phase.Events)
                    AppendEvent(builder, "phaseEvent=", ev);

                foreach (var transition in phase.Transitions)
                {
                    builder.Append("phaseTrans=").Append(transition.TargetPhaseId)
                        .Append(',').Append(transition.Priority.ToString(CultureInfo.InvariantCulture))
                        .Append(',');
                    AppendTrigger(builder, transition.Trigger);
                    builder.Append('\n');
                }

                foreach (var sync in phase.SyncPoints)
                {
                    builder.Append("phaseSync=").Append(sync.ExpectedOffsetMs.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(sync.WindowBeforeMs.ToString(CultureInfo.InvariantCulture))
                        .Append(',').Append(sync.WindowAfterMs.ToString(CultureInfo.InvariantCulture))
                        .Append(',');
                    AppendTrigger(builder, sync.Trigger);
                    builder.Append('\n');
                }
            }
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexStringLower(bytes.AsSpan(0, 8));
    }

    private static void AppendEvent(StringBuilder builder, string prefix, TimelineEncounterEvent ev)
    {
        builder.Append(prefix).Append(ev.Id)
            .Append(',').Append(ev.OffsetMs.ToString(CultureInfo.InvariantCulture))
            .Append(',').Append(ev.ActionId.ToString(CultureInfo.InvariantCulture))
            .Append(',').Append(ev.Name ?? "-")
            .Append(',').Append(ev.CastMs.ToString(CultureInfo.InvariantCulture))
            .Append(',').Append(ev.ImpactOffsetMs.ToString(CultureInfo.InvariantCulture))
            .Append(',').Append(((byte)ev.Kind).ToString(CultureInfo.InvariantCulture))
            .Append(',').Append(((byte)ev.DamageType).ToString(CultureInfo.InvariantCulture))
            .Append(',').Append(((byte)ev.Severity).ToString(CultureInfo.InvariantCulture))
            .Append(',').Append(ev.PhaseId ?? "-")
            .Append(',').Append(ev.Skippable ? '1' : '0')
            .Append(',').Append(string.Join("|", ev.Tags))
            .Append('\n');
    }

    private static void AppendTrigger(StringBuilder builder, TimelinePhaseTrigger? trigger)
    {
        if (trigger is null)
        {
            builder.Append('-');
            return;
        }

        builder.Append(((byte)trigger.Kind).ToString(CultureInfo.InvariantCulture)).Append(':');
        switch (trigger.Kind)
        {
            case TimelinePhaseTriggerKind.Time:
                builder.Append(trigger.AtMs.ToString(CultureInfo.InvariantCulture));
                break;
            case TimelinePhaseTriggerKind.HpBelow:
                builder.Append(trigger.HpPercent.ToString("R", CultureInfo.InvariantCulture))
                    .Append(':').Append(trigger.EntityDataId?.ToString(CultureInfo.InvariantCulture) ?? "-")
                    .Append(':').Append(trigger.BnpcNameId?.ToString(CultureInfo.InvariantCulture) ?? "-");
                break;
            case TimelinePhaseTriggerKind.AbilityCast:
            case TimelinePhaseTriggerKind.ActionEffect:
                builder.Append(trigger.ActionId.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(trigger.EntityDataId?.ToString(CultureInfo.InvariantCulture) ?? "-")
                    .Append(':').Append(trigger.BnpcNameId?.ToString(CultureInfo.InvariantCulture) ?? "-");
                break;
            case TimelinePhaseTriggerKind.ActorSpawn:
                builder.Append(trigger.NameId.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(trigger.EntityDataId?.ToString(CultureInfo.InvariantCulture) ?? "-");
                break;
            case TimelinePhaseTriggerKind.TargetableChanged:
                builder.Append(trigger.Targetable ? '1' : '0')
                    .Append(':').Append(trigger.EntityDataId?.ToString(CultureInfo.InvariantCulture) ?? "-")
                    .Append(':').Append(trigger.BnpcNameId?.ToString(CultureInfo.InvariantCulture) ?? "-");
                break;
            case TimelinePhaseTriggerKind.VoiceLine:
                builder.Append(trigger.Text ?? string.Empty);
                break;
            case TimelinePhaseTriggerKind.Variable:
                builder.Append(trigger.VariableName ?? string.Empty).Append('=').Append(trigger.VariableValue ?? string.Empty);
                break;
            case TimelinePhaseTriggerKind.Any:
            case TimelinePhaseTriggerKind.All:
                builder.Append('[');
                for (var index = 0; index < trigger.Children.Count; index++)
                {
                    if (index > 0)
                        builder.Append(';');
                    AppendTrigger(builder, trigger.Children[index]);
                }
                builder.Append(']');
                break;
        }
    }
}
