using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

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

            // **到点即唱**：歌轴是固定周期（放浪神/贤者 43 秒、军神 34 秒），没有状态相关性，
            // 交给近零边距的 Song 位会拖到 46 秒（真机 2026-11-08 实测：军神唱了 46 秒，
            // 周期整体后移）。切歌门已经保证"必须切的是周期里的下一首且已到点"，
            // 所以到点这一发直接升成 Fire，与爆发开关同一条硬优先级。
            var scheduledSong = BardSongCycle.TryTargetSong(in spec, out _)
                && BardSongCutGate.ShouldOffer(in state, spec);

            if (verdict is BardDirectiveVerdict.Skip && !scheduledSong)
                continue;
            var isFire = verdict is BardDirectiveVerdict.Fire || scheduledSong;

            // **外部时间轴的窗禁**（协议硬掩码，不是决策）：轴里声明了爆发时段、而此刻不在允许段内时，
            // 四个开关一律不进候选域。
            //
            // 内核的候选域里也有一条同源的门（`BardPlanningKernel` 的窗外门），但 L1 不复用那个域，
            // 所以必须在这里再判一次——否则"轴里禁止爆发"会被 L2 的位直接压过去，写轴的人以为
            // 自己关掉了爆发、实际一发不落。判据只读 `PlannerState` 的两个字段，与内核同源：
            // `BurstWindowKnown == false`（没报）时不参与，与那一道门逐位一致。
            if (state.BurstWindowKnown && !state.InBurstWindow && BardBurstSwitches.IsSwitch(spec))
                continue;

            // **换歌门的结构部分**（同样不是决策）：歌还在唱时，"还没到该切的时刻"或"切的不是周期里的
            // 下一首"这两种换歌不进候选域。
            //
            // 这一条必须保留，理由是算术上的：歌 45 秒、复唱 120 秒，提前切掉等于把剩下那 20 多秒
            // 白烧——三首歌在 35 秒内被烧完后会有 40 秒完全无歌（实测：L2 的 Song 位一亮，L1 就抓
            // 当前唯一合法的那个歌名按下去，21.3 秒切一次）。L1 估不出这个代价（歌是零威力动作，
            // 收益在后续覆盖上），所以只能由门挡，判据与内核那一份同源。
            //
            // "要不要在到点之后唱"仍归 L2 的 Song 位：门只回答"还没到点"。
            if (!BardSongCutGate.ShouldOffer(in state, spec))
                continue;

            // 资源门只挡"现在交出去会浪费存量"的三类：诗心（九天连箭）、碎心箭充能、爆发开关的锚。
            // P0-1（2026-11-05）实测 Apex/DoT 两道门净负，当时没接；DoT 那一道已随续期估值一起接回
            // （见下方 `BardDotRefreshGate`），绝峰箭这一道按用户 2026-11-08 第 3 条重新量。
            if (!BardBurstAnchor.MayOffer(in state, spec))
                continue;
            if (!BardPitchPerfectGate.ShouldOffer(in state, spec))
                continue;
            if (!BardHeartbreakGate.ShouldOffer(in state, spec))
                continue;
            // 绝峰箭资源门：灵魂之声 < 80 时这一发不进候选域（低于门槛的绝峰箭比填充箭还低）。
            // 窗外"憋到满层"那一条在 2026-11-08 的五场复测里是净负（见 oracle.md），暂不启用。
            if (!BardApexGate.ShouldOffer(in state, spec))
                continue;

            var isAoe = (definition.Tags & BardActionTag.Aoe) != 0;

            if (BardActionTable.RequiresHostileTarget(spec))
            {
                for (var enemy = 0; enemy < enemyCount; enemy++)
                {
                    if (!state.Enemies[enemy].IsUsed)
                        continue;

                    // **DoT 续期门的结构部分**（同内核 `CandidateActions` 的那道门）：两条 DoT 都还久、
                    // 或快照也不更高时，重铺/续期的那一发不进候选域。生产 L1 原先没接这门，于是
                    // "等掉光再各补一次"成了稳态（真机 `stormbite` / `caustic-bite` 各 4 次）。
                    if (!BardDotRefreshGate.ShouldOffer(in state, spec, state.Enemies[enemy].Identity))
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
        // "以这个敌人为圆心能打到几个"（0 = 没算过，按单体处理）。内核的 `BardDamageModel`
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

