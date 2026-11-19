using System.Numerics;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.JobPack.Machinist;

// 机工 WORLD 探针：把宿主以前硬编码在 `WorldProbe` 里的群攻复盘行（`mchAoe`）搬进包。
//
// 为什么是"行"而不是"帧"：这一行只在提交/事件触发时出现，不需要跨帧比较；tracker 实例只是宿主
// 每探针创建一次并长期持有的句柄，包类型本身仍无状态。
//
// 行的格式走 `JobProbeLines`，与宿主 `WorldProbeLines` 共用同一份实现——这些 token 是分析脚本的输入。
public sealed class MachinistProbeTracker : IJobProbeTracker
{
    private readonly StringBuilder _builder = new(2048);

    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        switch (context.Trigger)
        {
            case JobProbeTrigger.Use:
                if (TracesAoe(context))
                    Emit(context, sink, "use", context.Intent.ActionKey.Value, context.ActualId, null);
                return;
            case JobProbeTrigger.Blocked:
                if (TracesAoe(context))
                    Emit(context, sink, "blocked", context.Intent.ActionKey.Value, context.ActualId, null);
                return;
            case JobProbeTrigger.Event:
                var combatEvent = context.Event;
                // 手动施放没有 ACR 决策帧；用动作序号事件所在的帧单独标记，便于和服务器命中对照。
                if (combatEvent.ActorObjectId == context.Frame.Player.ObjectId && combatEvent.ErrorCode == ErrorCode.None
                    && combatEvent.Kind is CombatEventKind.RequestAccepted or CombatEventKind.ActionEffect
                    && combatEvent.ActionId is MachinistJobFacts.SpreadShot or MachinistJobFacts.Scattergun
                        or MachinistJobFacts.AutoCrossbow or MachinistJobFacts.Bioblaster
                    && context.Frame.Player.JobId == JobId.Machinist
                    && context.Verbose)
                    Emit(context, sink, "observed", null, combatEvent.ActionId, combatEvent.SourceSequence);
                return;
            default:
                return;
        }
    }

    private static bool TracesAoe(in JobProbeContext context) =>
        context.Intent.Kind == ActionKind.Gcd
        && context.Frame.Encounter.InCombat == true
        && context.Frame.Player.JobId == JobId.Machinist
        && context.Verbose;

    private void Emit(in JobProbeContext context, IJobProbeSink sink, string source, string? key, uint actualId, ulong? sequence)
    {
        JobProbeLines.Begin(_builder, "mchAoe", context.NowMs);
        JobProbeLines.Field(_builder, "source", source);
        JobProbeLines.Field(_builder, "key", key);
        JobProbeLines.Field(_builder, "id", actualId);
        JobProbeLines.Field(_builder, "seq", sequence);
        var settings = context.Settings;
        var enabled = settings is not null && settings.TryGetValue("aoe", out var setting) && setting.Kind == SettingValueKind.Bool
            ? setting.Bool : (bool?)null;
        JobProbeLines.Field(_builder, "aoe", enabled);
        AppendFrame(_builder, context.Frame);
        sink.Append("mchAoe", _builder.ToString());
    }

    /// <summary>群攻复盘用同一帧的全实体表。连被过滤或判不了几何的实体也记下来，才能区分没有目标和计数漏掉。</summary>
    private static void AppendFrame(StringBuilder builder, in CombatFrame frame)
    {
        JobProbeLines.Field(builder, "session", frame.Header.RuntimeSessionId);
        JobProbeLines.Field(builder, "zone", frame.Header.TerritoryId);
        JobProbeLines.Field(builder, "level", frame.Encounter.IsLevelSynced == true ? frame.Encounter.SyncedLevel : frame.Player.Level);
        JobProbeLines.Field(builder, "hardTarget", frame.CurrentTarget.ObjectId);
        AppendPosition(builder.Append(" | ppos="), frame.Player.PositionYalms);
        JobProbeLines.Field(builder, "pface", RoundTrip(frame.Player.FacingRadians));
        JobProbeLines.Field(builder, "heat", frame.JobGauge?.Machinist?.Heat);
        JobProbeLines.Field(builder, "overheat", frame.JobGauge?.Machinist?.IsOverheated);
        JobProbeLines.Field(builder, "reassembled", FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.Reassembled));
        JobProbeLines.Field(builder, "excavatorReady", FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.ExcavatorReady));
        JobProbeLines.Field(builder, "fullMetalReady", FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.FullMetalMachinist));
        JobProbeLines.AppendWindow(builder, frame.ExecutionWindow);

        builder.Append(" | actions=");
        var first = true;
        foreach (ref readonly var action in frame.ActionStates.Span)
        {
            if (action.CanonicalId is not (MachinistJobFacts.SpreadShot or MachinistJobFacts.Scattergun
                or MachinistJobFacts.AutoCrossbow or MachinistJobFacts.Bioblaster or MachinistJobFacts.Drill
                or MachinistJobFacts.HeatBlast or MachinistJobFacts.BlazingShot
                or MachinistJobFacts.HotShot or MachinistJobFacts.AirAnchor or MachinistJobFacts.ChainSaw
                or MachinistJobFacts.Excavator or MachinistJobFacts.FullMetalField
                or MachinistJobFacts.GaussRound or MachinistJobFacts.Ricochet
                or MachinistJobFacts.DoubleCheck or MachinistJobFacts.Checkmate))
                continue;
            if (!first)
                builder.Append(';');
            first = false;
            JobProbeLines.AppendActionState(builder, action);
            builder.Append(':').Append(action.CanonicalId).Append(':').Append(action.Availability);
        }
        if (first)
            builder.Append('-');

        var entities = frame.Entities.Span;
        JobProbeLines.Field(builder, "entityCount", entities.Length);
        builder.Append(" | entities=");
        if (entities.IsEmpty)
            builder.Append('-');
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            if (i != 0)
                builder.Append(';');
            builder.Append(entity.ObjectId).Append(':').Append(entity.DataId).Append(':').Append(entity.Category)
                .Append(':').Append(JobProbeLines.Tri(entity.IsHostile)).Append(':').Append(JobProbeLines.Tri(entity.IsTargetable)).Append(':').Append(JobProbeLines.Tri(entity.IsDead)).Append(':');
            AppendPosition(builder, entity.PositionYalms);
            builder.Append(':').Append(RoundTrip(entity.HitboxRadiusYalms))
                .Append(':').Append(FrameQuery.OwnedStatusRemaining(frame, entity.ObjectId, MachinistJobFacts.BioblasterStatus)?.ToString(JobProbeLines.Invariant) ?? "-");
        }
    }

    private static void AppendPosition(StringBuilder builder, Vector3? position)
    {
        if (position is { } point)
            builder.Append(RoundTrip(point.X)).Append(',').Append(RoundTrip(point.Y)).Append(',').Append(RoundTrip(point.Z));
        else
            builder.Append('-');
    }

    private static string RoundTrip(float? value) => value?.ToString("R", JobProbeLines.Invariant) ?? "-";
}
