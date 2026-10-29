namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **环境族**：一组让起点**在环境上不同**的维度，而不是同一帧的不同搜索分支。
///
/// <para>
/// 它存在的理由是一条具体的覆盖缺口（契约 §3.4）：sealed 此前只能覆盖两格，
/// 而那两格都出自同一次 <c>CreateStart</c>（同一战斗终点、同一敌人、零义务），
/// 所以它们之间的差异只是搜索树的分支，**不是环境族差异**。
/// 契约必过门"泛化"要求按环境族/控制模式/义务类型分层报告，
/// 于是"8 个起点"在这件事上等于"1 个环境"。
/// </para>
/// <para>
/// 本类型列出的五族都**刻意选在短视域仍可自证最优的范围内**——实测（h=600）：
/// </para>
/// <code>
/// baseline        enem=1 phase=0 end=60000 obl=0  proven=True nodes=88
/// two enemies     enem=2 phase=0 end=60000 obl=0  proven=True nodes=98
/// phase=2         enem=1 phase=2 end=60000 obl=0  proven=True nodes=88
/// combatEnd=4000  enem=1 phase=0 end=4000  obl=0  proven=True nodes=88
/// 1 obligation    enem=1 phase=0 end=60000 obl=1  proven=True nodes=88
/// </code>
/// <para>
/// 这一点很重要：分层**不是靠放宽门槛换来的**。每一族仍然有自己的已证最优，
/// 所以每族都能独立地算"差距"，而不是靠把不可证的格子塞进来充数。
/// </para>
/// <para>
/// <b>但"环境上不同"不等于"读数上不同"，这一点必须写清楚。</b>
/// 实测（h=1800，真实诗人内核）：五族的**状态键与候选数确实不同**
/// （`TwoEnemies` 有 38 个候选，其余 33 个；每族键都不同），而**最优方案与分数完全相同**
/// （`1040.0`，动作序列 `[107, 36976, 3562]`），对贪心的差距也同为 `160`。
/// </para>
/// <para>
/// 原因不是"分层没做到"，而是**奖励模型对这些维度不敏感**：
/// 阶段不改变收益、第二个敌人在单目标动作里不被用到、
/// 义务窗口 `[+100, +5000)` 在 h=1800 的视界内根本不会到期（所以它不约束任何选择）。
/// 结论是：**当前内核上，"按环境族分层"能做到结构性分层，但分层的读数会一致**
/// ——因为区分它们的那些机制还没有进奖励模型。
/// </para>
/// <para>
/// 这个事实比"造了四个族"更重要：它说明 §3.4 的缺口**不能靠加点分层起点填上**，
/// 得先让奖励模型对这些维度有反应。本类型如实报告它，而不是把四个族当成四份独立证据。
/// </para>
/// </summary>
public enum PlanEnvironmentFamily : byte
{
    /// <summary>单目标、零阶段、无义务——最朴素的基线族。</summary>
    SingleTargetBaseline = 0,

    /// <summary>双目标：考"多目标"这一层。</summary>
    TwoEnemies = 1,

    /// <summary>已进入非零阶段：考"阶段切换后"这一层。</summary>
    LatePhase = 2,

    /// <summary>战斗终点更早：考"短余量"这一层（视界被压缩）。</summary>
    EarlyCombatEnd = 3,

    /// <summary>带一条目标面义务：考"义务面"这一层。</summary>
    WithObligation = 4,

    /// <summary>
    /// 机制密集：时间轴上同时宣布伤害、击退、可攻击区间与阶段切换。
    ///
    /// <para>
    /// 这一族是为了填 §3.4 里那句"'覆盖机制密集场景'这句话不成立"。此前四族都只动
    /// <see cref="PlannerState"/> 里**本来就被奖励模型读到过**的字段（敌人数量、阶段号、
    /// 战斗终点、义务），而时间轴事件在推进路径上零消费者 ⇒ 无论起点造得多复杂，
    /// 搜索行为都不会变，读数也就必然一致（三族分配 7.30/7.32/7.30 MiB 正是这个形状）。
    /// </para>
    /// <para>
    /// 现在时间轴事件有两个真实消费者：<see cref="Jobs.Bard.BardEventSchedule"/> 把它们
    /// 报成事件（推进会在那一刻停下），<see cref="Jobs.Bard.BardPlanningKernel.IsLegal"/>
    /// 用已声明的可攻击区间否决窗口外的敌对动作。所以这一族**能**改变搜索行为，
    /// 它是不是真的改变了，由读数回答，不由这里的注释断言。
    /// </para>
    /// </summary>
    MechanismDense = 5
}

/// <summary>
/// **分层起点生成器**：按 <see cref="PlanEnvironmentFamily"/> 造出**环境上不同**的起点。
///
/// <para>
/// 与 <c>PlanStateSampler</c> 的分工是刻意的：采样器回答"沿这条路走几步会到哪"，
/// 它改变的是**同一次战斗里的位置**；本类型回答"换一套环境条件后是什么样"，
/// 它改变的是**环境本身**（敌人数量、阶段、战斗终点、义务）。
/// 两者都能产出"不同的状态"，但只有后者能支撑"按环境族分层报告"。
/// </para>
/// <para>
/// <b>它不改变职业优先级，也不点名任何动作。</b> 义务用
/// <see cref="PlannerState.TryAddTargetObligation"/>（主体是次数，不是 id），
/// 所以这一族考的是"有没有在敌人身上落地"，而不是"有没有打某一发"。
/// </para>
/// </summary>
public static class PlanEnvironmentStarts
{
    /// <summary>全部环境族（顺序即层号）。</summary>
    public static readonly PlanEnvironmentFamily[] Families =
    [
        PlanEnvironmentFamily.SingleTargetBaseline,
        PlanEnvironmentFamily.TwoEnemies,
        PlanEnvironmentFamily.LatePhase,
        PlanEnvironmentFamily.EarlyCombatEnd,
        PlanEnvironmentFamily.WithObligation,
        PlanEnvironmentFamily.MechanismDense
    ];

    /// <summary>
    /// 按族造一个起点。**每一族的环境差异是显式的**，不是"随机扰动一下"。
    /// </summary>
    /// <param name="family">要造哪一族。</param>
    /// <param name="baseline">基线起点（应当已带一个可攻击敌人）。</param>
    /// <param name="secondEnemy">第二目标的生命周期身份（只有双目标族用）。</param>
    /// <param name="earlyCombatEndMs">早结束族用的战斗终点（绝对时刻）。</param>
    /// <exception cref="ArgumentOutOfRangeException">未定义的族。</exception>
    public static PlannerState Make(
        PlanEnvironmentFamily family,
        in PlannerState baseline,
        PlanTargetId secondEnemy,
        long earlyCombatEndMs)
    {
        var state = baseline;
        switch (family)
        {
            case PlanEnvironmentFamily.SingleTargetBaseline:
                return state;

            case PlanEnvironmentFamily.TwoEnemies:
                if (secondEnemy.IsNone)
                {
                    throw new ArgumentException(
                        "The two-enemy family needs a second enemy identity.", nameof(secondEnemy));
                }

                state.Enemies[state.EnemyCount++] = new PlanEnemySlot
                {
                    Identity = secondEnemy,
                    Hp = 1_000_000,
                    MaxHp = 1_000_000,
                    HasKnownHp = true,
                    IsTargetable = true,
                    IsInvulnerable = false,
                    Stamp = PlanFactStamp.Observed
                };
                return state;

            case PlanEnvironmentFamily.LatePhase:
                state.Phase = 2;
                return state;

            case PlanEnvironmentFamily.EarlyCombatEnd:
                // **终点必须落在评测视界之内，否则这一族按构造就是 no-op。**
                //
                // 上一版由调用方传 `NowMs+4000`，而评测视界是 1800 ⇒ `HorizonOf` 把它夹回 1800，
                // 读数与基线逐位相同。实测 `combatEnd=4000/1800 ⇒ 1040`，
                // 而 **`combatEnd=1000/800 ⇒ 660`**——这一族能真的咬，只是参数选错了。
                state.CombatEndMs = Math.Min(state.CombatEndMs, earlyCombatEndMs);
                return state;

            case PlanEnvironmentFamily.WithObligation:
                // **窗口必须真的咬住，否则这一族只是个 no-op。**
                //
                // 上一版用 `[+100, +5000)`：起点在视界内（这点我原先写错了，说成"在视界外"），
                // 但最优方案的第一发敌对动作恰好落在窗内、顺带满足它 ⇒ 读数与基线完全相同。
                // 实测 `[100,5000)` 与 `[100,2600)` 都 1040，而 **`[100,300)` ⇒ Infeasible**
                // ——这一族**能**硬绑住，上一版只是把参数选在了不咬的位置。
                //
                // 现在取 `[+100, +300)`：它真的约束选择（那一格要么必须换顺序要么不可行），
                // 于是"义务维度有没有影响"才是一个可回答的问题。
                state.TryAddTargetObligation(
                    requiredCount: 1,
                    startMs: state.NowMs + 100,
                    endMs: state.NowMs + 300,
                    PlanFactStamp.Observed);
                return state;

            case PlanEnvironmentFamily.MechanismDense:
                // 四条事件各占一格，全部落在评测视界之内——落在视界外的事件按构造是 no-op，
                // 那正是上一版 `EarlyCombatEnd` 与 `WithObligation` 都踩过的坑。
                //
                // 窗口取 `[+1200, +1800)`：它必须**真的**把某个敌对动作挡在外面，否则这一族
                // 只是"时间轴里有东西"而不是"时间轴改变了搜索"。取到视界边缘是为了让
                // 窗口之后仍然有动作可做——若窗口一直开到视界末，这一族会退化成不可行，
                // 那时"机制密集"考的就成了可行性而不是时序。
                var at = state.NowMs;
                var count = 0;
                state.TimelineEvents[count++] = new PlanTimelineEvent
                {
                    Kind = PlanTimelineEventKind.Damage,
                    AtMs = at + 600,
                    Stamp = PlanFactStamp.Observed
                };
                state.TimelineEvents[count++] = new PlanTimelineEvent
                {
                    Kind = PlanTimelineEventKind.Knockback,
                    AtMs = at + 900,
                    Stamp = PlanFactStamp.Observed
                };
                state.TimelineEvents[count++] = new PlanTimelineEvent
                {
                    Kind = PlanTimelineEventKind.TargetableWindow,
                    AtMs = at + 1_200,
                    EndMs = at + 1_800,
                    Stamp = PlanFactStamp.Observed
                };
                state.TimelineEvents[count++] = new PlanTimelineEvent
                {
                    Kind = PlanTimelineEventKind.PhaseChange,
                    AtMs = at + 2_100,
                    Stamp = PlanFactStamp.Observed
                };
                state.TimelineEventCount = count;

                // 阶段号**不**跟着改：`PhaseChange` 事件登记的是"这里必须停一下"，
                // 而目标阶段号在 `PlanTimelineEvent` 里不可表示（见 `PlanEventKind.PhaseChanged`
                // 的注释）。凭空写 `Phase = 3` 会把"我知道有个切换点"夸大成"我知道切到哪"。
                return state;

            default:
                throw new ArgumentOutOfRangeException(nameof(family), family, "Unknown environment family.");
        }
    }

    /// <summary>
    /// **这一族是否真的与基线在环境上不同。** 返回 <c>null</c> 表示不同，否则给出"同在哪"的说明。
    ///
    /// <para>
    /// 它是分层报告的**自检**：一族如果与基线在所有环境字段上都相同，那它只是基线的副本，
    /// 把它算成一"层"就是伪造覆盖。判据只看**环境字段**（敌人表、阶段、战斗终点、义务表），
    /// 不看时钟或搜索位置——那些是"同一次战斗里的不同点"，不是环境差异。
    /// </para>
    /// </summary>
    public static string? DescribeSameness(in PlannerState family, in PlannerState baseline)
    {
        var enemySame = family.EnemyCount == baseline.EnemyCount;
        var phaseSame = family.Phase == baseline.Phase;
        var endSame = family.CombatEndMs == baseline.CombatEndMs;
        var obligationSame = family.ObligationCount == baseline.ObligationCount;
        var timelineSame = family.TimelineEventCount == baseline.TimelineEventCount;

        if (enemySame && phaseSame && endSame && obligationSame && timelineSame)
            return "this family is identical to the baseline on every environment field";

        // **不同 ⇒ 返回 null（这是本方法的契约）。**
        // 上一版在这里建了一个 `differences` 列表又用 `_ = differences;` 丢掉，
        // 而 XML 文档承诺"否则给出同在哪的说明"——那句话没有实现。
        // 现在删掉死代码，并把契约说清：**只说"同"或"不同"，差异细节交给 `Describe`。**
        return null;
    }

    /// <summary>
    /// 一行可读的环境差异描述（进读数，便于核对"这一层到底不同在哪"）。
    /// </summary>
    public static string Describe(in PlannerState family, in PlannerState baseline) => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"enemies={baseline.EnemyCount}->{family.EnemyCount} "
        + $"phase={baseline.Phase}->{family.Phase} "
        + $"combatEnd={baseline.CombatEndMs}->{family.CombatEndMs} "
        + $"obligations={baseline.ObligationCount}->{family.ObligationCount} "
        + $"timeline={baseline.TimelineEventCount}->{family.TimelineEventCount}");
}
