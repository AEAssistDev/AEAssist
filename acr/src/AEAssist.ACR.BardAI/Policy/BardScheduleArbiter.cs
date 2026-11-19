using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Policy;

/// <summary>
/// 把"排班到点了"变成"这一帧交出哪一件"的**唯一**翻译层：查事实表 → 查目录 → 判合法 → 给出织入时点。
///
/// <para>
/// 生产执行面（<see cref="Runtime.BardResolver"/>）与评估宿主（训练器的 `RoutineHost`）共用它。
/// 两条路径对"到点了交不交"必须得到同一个答案，所以判据只写在这里：
/// 事实表里没有这个动作、目录里没有这个规范 id、内核判不合法（复唱没转好、被约束禁掉）——
/// 三种情况都返回 false，并由调用方通知调度器跳过。
/// </para>
/// </summary>
public static class BardScheduleArbiter
{
    /// <summary>
    /// 排班到点的动作：可行就给出目录项与织入时点，否则 false（调度器会按 <see cref="BardScheduler.NoteSkipped"/> 处理）。
    /// </summary>
    public static bool TryForce(
        BardScheduler scheduler,
        BardPlanningKernel kernel,
        in PlannerState state,
        out BardAction catalog,
        out WeaveTiming weave,
        out ScheduledStep step)
    {
        catalog = default;
        weave = WeaveTiming.Asap;

        if (!scheduler.TryDue(in state, out step))
            return false;

        var spec = BardActionTable.Find((int)step.ActionId);
        if (spec is null || spec.Kind != PlanActionKind.Ogcd)
        {
            scheduler.NoteSkipped(in step, in state);
            return false;
        }

        // 事实表的 `CanonicalId = 0` 表示"与 ActionId 相同"（没有等级替换形态），
        // 目录侧只按规范 id 反查，所以这里必须先补齐。
        var canonicalId = spec.CanonicalId > 0 ? spec.CanonicalId : spec.ActionId;
        if (!BardActions.TryFindByCanonicalId((uint)canonicalId, out catalog))
        {
            scheduler.NoteSkipped(in step, in state);
            return false;
        }

        var action = PlanAction.Of(canonicalId, PlanActionKind.Ogcd, PlanTarget.Self);
        if (!kernel.IsLegal(in state, action, out _))
        {
            scheduler.NoteSkipped(in step, in state);
            return false;
        }

        // 织入时机一律取 `Asap`：排班项只在宿主已经把织入窗打开时才被问到，
        // 而"本 GCD 后半段"这种相对时机要宿主自己攒着等，宿主不收（会把提交判成窗口不可用）。
        // 两件排在同一拍时，第一件占掉本拍的第一个插槽，第二件在下一帧再被问到，自然落进第二个插槽。
        weave = WeaveTiming.Asap;
        return true;
    }
}
