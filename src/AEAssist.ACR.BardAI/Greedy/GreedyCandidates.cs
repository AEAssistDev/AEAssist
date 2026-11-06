using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// L1 的候选生成：目录动作 × 合法目标，过滤只用三件事——包目录、L2 的位、内核的合法性。
///
/// <para>
/// **不复制内核的候选域**（<c>BardPlanningKernel.CandidateActions</c> 里那七道结构门）。
/// 那些门是搜索的剪枝：窗外不交爆发、歌不到点不切、绝峰不满不交。L1 的输入是 L2 的位——
/// "该不该开爆发"已经由学习层回答了，再加一层手写门就是把同一个决定做两遍，而且两份会分叉。
/// 所以这里只问 <c>IsLegal</c>（协议与安全），再按位取舍。
/// </para>
/// <para>
/// 目标枚举用"每个可打敌人一发"，与内核同形：<c>IsLegal</c> 里的目标形状、距离、可选中、
/// DoT 最少跳数全部照常生效。自身动作只有 <c>PlanTarget.Self</c> 一个目标。
/// </para>
/// </summary>
public static class GreedyCandidates
{
    /// <summary>候选缓冲区的编译期容量：每个目录动作 × 每个敌人。</summary>
    public const int Capacity = BardActions.SlotCapacity * PlanCapacity.Enemies;

    /// <summary>
    /// 收集当前帧某一车道的候选，返回写入条数；<paramref name="truncated"/> 表示域比缓冲区大。
    /// </summary>
    public static int Collect(
        BardPlanningKernel kernel,
        in PlannerState state,
        in BardDirective directive,
        PlanActionKind lane,
        Span<GreedyCandidate> destination,
        out bool truncated)
    {
        var written = 0;
        var total = 0;
        var enemyCount = Math.Min(state.EnemyCount, PlanCapacity.Enemies);
        for (var index = 0; index < BardActions.Count; index++)
        {
            var catalog = (BardAction)index;
            ref readonly var definition = ref BardActions.Of(catalog);
            if (!LaneMatches(in definition, lane))
                continue;
            if (definition.CanonicalId == 0 || definition.CanonicalId > int.MaxValue)
                continue;

            var actionId = (int)definition.CanonicalId;
            var spec = BardActionTable.Find(actionId);
            if (spec is null || BardActionTable.IsSuperseded(actionId))
                continue;

            var verdict = DirectiveApplier.Judge(in directive, actionId);
            if (verdict is BardDirectiveVerdict.Skip)
                continue;
            var isFire = verdict is BardDirectiveVerdict.Fire;

            if (BardActionTable.RequiresHostileTarget(spec))
            {
                for (var enemy = 0; enemy < enemyCount; enemy++)
                {
                    if (!state.Enemies[enemy].IsUsed)
                        continue;
                    total += Emit(
                        kernel, in state, catalog, actionId, lane, isFire,
                        PlanTarget.EnemyOf(state.Enemies[enemy].Identity), destination, ref written);
                }
            }
            else
            {
                total += Emit(kernel, in state, catalog, actionId, lane, isFire, PlanTarget.Self, destination, ref written);
            }
        }

        truncated = total > destination.Length;
        return written;
    }

    // 写一条候选；返回这条是否算进域（合法且读数有限）。缓冲区满时只计数不写，由 truncated 报告。
    private static int Emit(
        BardPlanningKernel kernel,
        in PlannerState state,
        BardAction catalog,
        int actionId,
        PlanActionKind lane,
        bool isFire,
        PlanTarget target,
        Span<GreedyCandidate> destination,
        ref int written)
    {
        var action = PlanAction.Of(actionId, lane, target);
        if (!kernel.IsLegal(state, action, out _))
            return 0;

        var gain = isFire ? 0f : BardExpectedGain.Of(kernel, state, action);
        if (!float.IsFinite(gain))
            return 0;

        if (written < destination.Length)
            destination[written++] = new GreedyCandidate(catalog, in action, gain, isFire);
        return 1;
    }

    // 车道只按目录标签分：标签是静态事实，和词表/权重同源。
    private static bool LaneMatches(in BardActionDef definition, PlanActionKind lane) => lane switch
    {
        PlanActionKind.Gcd => (definition.Tags & BardActionTag.Gcd) != 0,
        PlanActionKind.Ogcd => (definition.Tags & BardActionTag.Ogcd) != 0,
        _ => false,
    };
}
