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
            var isAoe = (definition.Tags & BardActionTag.Aoe) != 0;

            if (BardActionTable.RequiresHostileTarget(spec))
            {
                for (var enemy = 0; enemy < enemyCount; enemy++)
                {
                    if (!state.Enemies[enemy].IsUsed)
                        continue;
                    total += Emit(
                        kernel, in state, catalog, actionId, lane, isFire,
                        PlanTarget.EnemyOf(state.Enemies[enemy].Identity), isAoe ? CoverageFactor(in state, enemy) : 1,
                        destination, ref written);
                }
            }
            else
            {
                // 不带敌对目标形状的动作走自身目标，但**群体技能仍然要按覆盖数放大**：
                // 目录里 `Ladonsbite` / `Shadowbite` 声明的是 Self（事实表里它们也没有 target 侧
                // 状态，内核因此只接受 `PlanTarget.Self`），而它们的伤害实际落在"当前目标周围"。
                // 覆盖数取槽 0（= 当前目标）那一格——那正是这发会落在的位置。
                total += Emit(
                    kernel, in state, catalog, actionId, lane, isFire, PlanTarget.Self,
                    isAoe ? CurrentTargetCoverage(in state) : 1,
                    destination, ref written);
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
        int coverage,
        Span<GreedyCandidate> destination,
        ref int written)
    {
        var action = PlanAction.Of(actionId, lane, target);
        if (!kernel.IsLegal(state, action, out _))
            return 0;

        var gain = isFire ? 0f : BardExpectedGain.Of(kernel, state, action);
        if (!float.IsFinite(gain))
            return 0;

        // **群体技能按覆盖数放大**：`PlanEnemySlot.AoeCoverage` 是投影层用一次圆判定数出来的
        // "以这个敌人为圆心能打到几个"（0 = 没算过，按单体处理）。旧链在 `BardDamageModel`
        // 里也用 `Math.Max(1, HostileCount)` 放大同一批动作，这里沿用同一口径——
        // 训练器是单目标场景（覆盖恒 1），所以读数口径不变。
        if (coverage > 1)
            gain *= coverage;

        if (written < destination.Length)
            destination[written++] = new GreedyCandidate(catalog, in action, gain, isFire, coverage);
        return 1;
    }

    // 群体技能以这个敌人为中心能打到几个。0（没算过）按 1 处理，见 `PlanEnemySlot.AoeCoverage`。
    private static int CoverageFactor(in PlannerState state, int enemy)
    {
        var coverage = state.Enemies[enemy].AoeCoverage;
        return coverage <= 1 ? 1 : coverage;
    }

    // 自身目标的群体技能落在"当前目标周围"，所以覆盖数取槽 0。槽 0 不是当前目标（投影层
    // 保证当前目标先占槽 0，这里的兜底只是防投影退化）时按单体处理。
    private static int CurrentTargetCoverage(in PlannerState state) =>
        state.EnemyCount > 0 ? CoverageFactor(in state, 0) : 1;

    // 车道只按目录标签分：标签是静态事实，和词表/权重同源。
    private static bool LaneMatches(in BardActionDef definition, PlanActionKind lane) => lane switch
    {
        PlanActionKind.Gcd => (definition.Tags & BardActionTag.Gcd) != 0,
        PlanActionKind.Ogcd => (definition.Tags & BardActionTag.Ogcd) != 0,
        _ => false,
    };
}
