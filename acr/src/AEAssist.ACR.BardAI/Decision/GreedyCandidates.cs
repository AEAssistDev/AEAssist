using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 候选生成：**动作空间 × 合法目标**的一个薄适配器。
///
/// <para>
/// 它只做三件事，不持有"这一帧考虑哪些动作"的清单：
/// 把 <see cref="BardCatalog"/> 展开成动作、把目标枚举出来、把每条候选依次交给
/// <see cref="BardCandidateGate"/> 和估值。**它不认识任何一件具体动作**——不点名换歌、不点名爆发、
/// 不点名 DoT，也不带任何"这个阶段先不要考虑它"的判断。谁该被排除，答案在约束集与裁剪 ledger里
/// （<see cref="BardConstraintScope"/>），谁该被选中，答案在 <see cref="IPolicyProvider"/> 里。
/// </para>
/// <para>
/// 留下来的判断都是**事实与协议**，不是策略：
/// </para>
/// <list type="bullet">
/// <item><description>车道由目录标签决定（静态事实）；</description></item>
/// <item><description>没有机制侧 id / 事实表里没有 / 已被高级形态替换的动作不进域（否则同一发会被算两次）；</description></item>
/// <item><description>目标按"每个可打敌人一发"展开，不带敌对目标形状的走自身目标；</description></item>
/// <item><description>AoE 技能按覆盖数放大收益（<c>PlanEnemySlot.AoeCoverage</c> 是投影层数出来的覆盖数，不是策略参数）。</description></item>
/// </list>
/// <para>
/// <b>一道默认的职业机制</b>：攒层那一发 PP 由 <see cref="PitchPerfectHoldRule"/> 在本帧
/// 展开之前判一次，扣住时不进域。它是机制（诗心档位是凸的，集中兑现严格更值），不是可调策略，
/// 也没有开关；判据要投影后的 <see cref="PlannerState"/>，所以只能落在这里而不是裁剪 ledger。
/// 「谁该被排除」的主答案仍在约束集与裁剪 ledger，这一条是它之外唯一的点名规则。
/// </para>
/// <para>
/// 每一条被拒的候选都记进 <see cref="BardDecisionAudit"/>（给了才记），所以"某个动作一次都没进过域"
/// 会有确切的计数与原因，而不是只能靠猜。
/// </para>
/// </summary>
public static class GreedyCandidates
{
    /// <summary>候选缓冲区的编译期容量：每个目录动作 × 每个敌人。</summary>
    public const int Capacity = BardActions.SlotCapacity * PlanCapacity.Enemies;

    /// <summary>
    /// 收集当前帧某一车道的候选，返回写入条数；<paramref name="truncated"/> 表示域比缓冲区大。
    /// </summary>
    /// <param name="kernel">规划内核（用来问机制合法性与收益）。</param>
    /// <param name="state">当帧规划状态。</param>
    /// <param name="lane">车道；不属于这条车道的动作不进域（也不按拒绝计数，见 <see cref="CollectOffLane"/>）。</param>
    /// <param name="scope">当帧的约束上下文（集合、ledger、档位、审计）。</param>
    /// <param name="destination">候选缓冲区。</param>
    /// <param name="truncated">域比缓冲区大。</param>
    public static int Collect(
        BardPlanningKernel kernel,
        in PlannerState state,
        PlanActionKind lane,
        in BardConstraintScope scope,
        Span<GreedyCandidate> destination,
        out bool truncated)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var written = 0;
        var total = 0;
        var enemyCount = Math.Min(state.EnemyCount, PlanCapacity.Enemies);

        // 攒层判据每帧只算一次：它读的是投影后的整份状态，不随目标或车道里第几条候选变化。
        // PP 是 oGCD，GCD 车道里本来就没有它，这里顺手把另一条车道的展开也排除掉。
        var holdPitchPerfect = lane is PlanActionKind.Ogcd && PitchPerfectHoldRule.ShouldHold(in state);
        for (var index = 0; index < BardCatalog.Count; index++)
        {
            var catalog = BardCatalog.At(index);
            if (!BardCatalog.TryDescribe(catalog, out var entry, out var describeRejection))
            {
                scope.Audit?.NoteRejected(catalog, describeRejection);
                continue;
            }

            if (entry.Lane != lane)
            {
                // 另一条车道的动作：本车道的候选域里不该出现它，也不进审计——车道是目录静态事实，
                // 不是"被拒"。审计表里它的两行会分别落在 gcd/ogcd 上，看的正是各车道自己的展开。
                continue;
            }

            if (entry.RequiresHostileTarget)
            {
                for (var enemy = 0; enemy < enemyCount; enemy++)
                {
                    if (!state.Enemies[enemy].IsUsed)
                        continue;

                    total += Emit(
                        kernel, in state, in scope, in entry, catalog, holdPitchPerfect,
                        PlanTarget.EnemyOf(state.Enemies[enemy].Identity),
                        entry.IsAoe ? CoverageFactor(in state, enemy) : 1,
                        destination, ref written);
                }
            }
            else
            {
                // 不带敌对目标形状的动作走自身目标，但**AoE 技能仍然要按覆盖数放大**：
                // 目录里 `Ladonsbite` / `Shadowbite` 声明的是 Self（事实表里它们也没有 target 侧
                // 状态，内核因此只接受 `PlanTarget.Self`），而它们的伤害实际落在"当前目标周围"。
                // 覆盖数取槽 0（= 当前目标）那一格——那正是这发会落在的位置。
                total += Emit(
                    kernel, in state, in scope, in entry, catalog, holdPitchPerfect, PlanTarget.Self,
                    entry.IsAoe ? CurrentTargetCoverage(in state) : 1,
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
        in BardConstraintScope scope,
        in BardCatalogEntry entry,
        BardAction catalog,
        bool holdPitchPerfect,
        PlanTarget target,
        int coverage,
        Span<GreedyCandidate> destination,
        ref int written)
    {
        var action = PlanAction.Of(entry.ActionId, entry.Lane, target);

        // 机制合法性**不含硬禁令**：禁令是约束集的事，由下面的门判，两者分开才能各自关掉。
        // 关掉硬过滤之后这里仍然只放行"机制上打得出去"的动作——那正是"关掉硬过滤会交出不合法动作"
        // 这条验收的边界所在（不合法只来自禁令，不来自复唱/射程/前提）。
        if (!kernel.IsLegalIgnoringConstraints(state, action, out _))
        {
            scope.Audit?.NoteRejected(catalog, BardCandidateRejection.Mechanics);
            return 0;
        }

        scope.Audit?.NoteOffered(catalog);

        // 攒层：这一发机制上合法，只是把固定的诗心层数拆成多发低档位交是亏的。
        // 放在门之后、估值之前，审计里就是一条干净的 HeuristicPrune 拒绝，
        // 不会出现"先 admitted 再摘掉"那种对不上的计数。
        if (holdPitchPerfect && catalog == BardAction.PitchPerfect)
        {
            scope.Audit?.NoteRejected(catalog, BardCandidateRejection.HeuristicPrune);
            return 0;
        }

        if (!BardCandidateGate.Allows(in state, in action, in scope, out var rejection, out var tag))
        {
            scope.Audit?.NoteRejected(catalog, rejection, tag);
            return 0;
        }

        var gain = BardExpectedGain.Of(kernel, state, action);
        if (!float.IsFinite(gain))
        {
            // **安全层点名的那一发不许被 NaN 吃掉。** 与 `BardPruneRules` 里 `safetyForced == action`
            // 的豁免是同一条原则：安全层的判决不依赖收益，收益读不出来不是"这一发不值得打"，
            // 只是"这笔账算不出来"。剔除它等于让改判在剔完的域里找不到人——静默少一发，
            // 和"窗头扣留在门上剔掉伶牙俐齿"是同一类失效，只是触发条件更隐蔽。
            //
            // 收进来的方式是 `Gain = 0` + `UnknownGain` 计数：策略排序会把它沉底（0 收益永远赢不了
            // 任何正收益候选），**只有** `BardSafetyPolicy.IndexOf` 会认领它，改判行为不变。
            //
            // 两个限定：
            // ① 只认落在**当前目标**（槽 0）上的那一发。安全层刷的是当前目标身上的 DoT，
            //    别的敌人身上的同目录候选认领了也刷不到，反而会让 `IndexOf` 的首匹配指错目标。
            // ② 只在 `Apply` 真的成功时收——`BardExpectedGain.Of` 也读不出分的那一种 NaN 是
            //    "这一发打不出去"（机制/前提不成立），那种情况下收进来会交出非法动作。
            if (scope.SafetyForced != catalog
                || state.EnemyCount == 0
                || !target.IsEnemy
                || !target.Enemy.Equals(state.Enemies[0].Identity)
                || !kernel.Apply(state, action, out _, out _))
            {
                scope.Audit?.NoteRejected(catalog, BardCandidateRejection.NonFiniteGain);
                return 0;
            }

            gain = 0f;
            scope.Audit?.NoteUnknownGain(catalog);
        }

        // **AoE 技能按覆盖数放大**：`PlanEnemySlot.AoeCoverage` 是投影层用一次圆判定数出来的
        // "以这个敌人为圆心能打到几个"（0 = 没算过，按单体处理）。内核的 `BardDamageModel`
        // 里也用 `Math.Max(1, HostileCount)` 放大同一批动作，这里沿用同一口径——
        // 训练器是单目标场景（覆盖恒 1），所以读数口径不变。
        if (coverage > 1)
            gain *= coverage;

        if (written < destination.Length)
        {
            destination[written++] = new GreedyCandidate(catalog, in action, gain, coverage);
            scope.Audit?.NoteAdmitted(catalog, coverage);
        }
        else
        {
            scope.Audit?.NoteRejected(catalog, BardCandidateRejection.BufferFull);
        }

        return 1;
    }

    // AoE 技能以这个敌人为中心能打到几个。0（没算过）按 1 处理，见 `PlanEnemySlot.AoeCoverage`。
    private static int CoverageFactor(in PlannerState state, int enemy)
    {
        var coverage = state.Enemies[enemy].AoeCoverage;
        return coverage <= 1 ? 1 : coverage;
    }

    // 自身目标的AoE 技能落在"当前目标周围"，所以覆盖数取槽 0。槽 0 不是当前目标（投影层
    // 保证当前目标先占槽 0，这里的兜底只是防投影退化）时按单体处理。
    private static int CurrentTargetCoverage(in PlannerState state) =>
        state.EnemyCount > 0 ? CoverageFactor(in state, 0) : 1;
}
