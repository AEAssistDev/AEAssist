namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **最小精确 oracle**：在小问题上做**穷举**搜索，因此它给出的最优值是**可证的**，
/// 而不是"搜到这里看着不错"。
///
/// <para>
/// 它是 P0 的校准器：P1 起的任何近似求解器（模型/启发式）都要拿它当参照，否则"改进"无法判定。
/// 因此它只做一件事，且做到极端：**在完整合法域上穷举**（GCD / oGCD / 道具 / 药水 / 等待，
/// 全部来自 <see cref="IPlanningKernel.CandidateActions"/>，内核不自己裁剪），并记住最好的完整方案。
/// </para>
/// <para>
/// 它能做与不能做，写在这里以免被误用：
/// </para>
/// <list type="bullet">
/// <item><description><b>能做</b>：在 <see cref="PlanOracleLimits.Small"/> 规模内给出**可证最优**的收益与方案；
/// 在穷举完整走完（未触顶、无剪枝）却找不到任何完整方案时给出
/// <see cref="PlanResultStatus.Infeasible"/> 并带证据。</description></item>
/// <item><description><b>不能做</b>：超出上限后的任何断言。**任何一种自身上限**（节点预算、动作数、等待数、
/// 推进数、候选缓冲、计划长度）剪掉过分支，就只报 <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>，
/// 绝不把"没搜完"说成"不可行"，也不把"截断后的最好"说成"最优"。它也不做剪枝——
/// 剪枝会让最优性依赖启发式正确性，而它的全部价值就是无条件可信。</description></item>
/// </list>
/// <para>
/// <b>gap 的含义</b>：<see cref="PlanOracleReport.Gap"/> 是"oracle 最优总收益 − 参照搜索总收益"。
/// 正值表示参照搜索差了多少，零表示它在 oracle 够得到的范围内已经最优。
/// 任一方不可用（没找到可行解，或 oracle 的最优性未被证明）时 gap 是 <c>NaN</c>——
/// **没有值**不等于"零差距"。
/// </para>
/// </summary>
public static class PlanOracle
{
    /// <summary>
    /// 在小问题上穷举求最优。
    ///
    /// <para>
    /// <paramref name="kernel"/> 必须是纯的（见 <see cref="IPlanningKernel"/>）；
    /// <paramref name="start"/> 的 <c>NowMs</c> 是搜索起点，<paramref name="horizonMs"/> 是视界终点。
    /// </para>
    /// </summary>
    public static PlanResult Solve(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer)
        => Solve(kernel, start, horizonMs, limits, candidateBuffer, randomSource: null);

    /// <summary>
    /// 在小问题上穷举求最优，**并在给定的世界线上算**。
    ///
    /// <para>
    /// <paramref name="randomSource"/> 为 <c>null</c> 时与不传逐位一致（走 <c>floor(n·p)</c> 求积）。
    /// 给了来源时，每个机会节点由它按 `(seed, key)` 裁决，于是这次求解算的是**那一条世界线**的
    /// 最优值，不是期望。跑 N 条世界线取平均才是期望——这正是计划 §8 第 3 条要求的
    /// "独立场景采样，验证概率和为 1、手算期望、世界未来不可见"。
    /// </para>
    /// <para>
    /// <b>它不是把随机塞进规划器的后门。</b>来源只回答"这条世界线上这一次命中了吗"，
    /// 不回答"未来会怎样"：它的输入是语义键（接缝 + 绝对时刻 + 同刻序号），
    /// 与"候选走了哪条分支"无关，所以同一刻触发同一处判定在两条候选上拿到同一个结果。
    /// 一个能读到未来的来源会让这个性质消失，而它一消失，配对比较就成了噪声。
    /// </para>
    /// </summary>
    public static PlanResult Solve(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer,
        IPlanRandomSource? randomSource)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        limits.Validate();
        if (candidateBuffer.Length == 0)
            throw new ArgumentException("Oracle needs a candidate buffer.", nameof(candidateBuffer));
        if (!PlannerClock.IsKnown(horizonMs) || horizonMs < start.NowMs)
            throw new ArgumentOutOfRangeException(nameof(horizonMs), horizonMs, "The horizon must be a known instant at or after now.");

        // **约束集的版本必须真的进到被搜索的状态里**，不能只提供一个没人调用的 helper。
        // 契约要求"这个联结是代码而不是约定"：否则一次紧急覆盖（换掉了硬约束）之后，
        // 缓存仍会复用旧方案，而两边的版本分量看起来一模一样——那是最难查的一类错。
        var seeded = start;
        // **起点的战斗终点必须与**这次调用的**视界对齐**。
        //
        // 评审 P3 那批 "h=600..3500 全 `BudgetExhausted` / `gap=NaN`" 的根因：
        // `CreateStart` 把 `CombatEndMs` 设成**构造内核时**的 `_horizonMs`（例如 30 000），
        // 而 `Solve` 接受的是**每次调用**的视界（例如 600）。于是末端
        // `NowMs = 600 < CombatEndMs = 30 000`，`TerminalValue` 判"未来还没结束"
        // ⇒ 返回 `NaN` ⇒ **每一个末端都读不出分数**（实测 `unscored=55`）⇒ 搜索拿不到结论。
        //
        // 同一个内核视界也设 600 时 `unscored=0 / Feasible`，所以这不是"分数读不出"的
        // 固有性质，而是两处视界不一致。
        //
        // 判据用 `HorizonOf`：把"不晚于本次视界"的战斗终点**收紧**到本次视界。
        // 反向（把已知的更早终点放宽）不许做——那会把"战斗已经结束"读成"还能继续打"。
        var effectiveEnd = seeded.HorizonOf(horizonMs);
        if (PlannerClock.IsKnown(effectiveEnd))
            seeded.CombatEndMs = effectiveEnd;

        if (kernel.Constraints is { } constraints)
            seeded.Versions = seeded.Versions.WithConstraints(constraints);

        // 模型分量同一个道理，只是第四个分量：内核自报哈希，这里织进去。
        // `0` 是"这个内核没有模型"（见 `IPlanningKernel.ModelHash`），跳过它而不是记成 1。
        var modelHash = kernel.ModelHash;
        if (modelHash != 0UL)
            seeded.Versions = seeded.Versions.WithModelHash(modelHash);

        // **环境分量同样由内核自报，但要带上状态。**
        //
        // 之前这一位没有任何生产写入点，于是四元组里它恒为 0，
        // `PlanReplanReason.EnvironmentChanged` 那一档不可达——
        // "缓存键含四个分量"在算术上成立、在运行中只有两个是活的。
        // 这里与上面两个分量走完全相同的路径，调用方没有机会忘记。
        //
        // **必须调 `EnvironmentHashAt(seeded)` 而不是无状态那个 `EnvironmentHash`**：
        // 后者拿不到状态，只能折内核构造期的常量，于是时间轴被改写、敌人出现或消失时
        // 这个哈希一动不动，"环境变了"就永远只在"换了一个内核"时才成立。
        // 而换内核不是环境变化。传 `seeded` 而不是 `start`：起点的战斗终点已经在上面
        // 按本次视界收紧过（见 `HorizonOf`），折进去的必须是**实际会被搜索的那一个**。
        var environmentHash = kernel.EnvironmentHashAt(seeded);
        if (environmentHash != 0UL)
            seeded.Versions = seeded.Versions.WithEnvironmentHash(environmentHash);


        // **联合支持方案检查**：在搜索之前回答"存在一个动作集合同时满足全部未完成义务吗"。
        //
        // 它跑在这里而不是搜索之后，理由与未知解禁那条一致：这个问题的答案与"搜索有没有找到解"
        // 无关。而它的**截断**必须进 oracle 读数——没算完一项覆盖检查，"没有联合方案"这句话
        // 就不成立，`OptimalityProven` 必须跟着转假。
        //
        // 上限为 0 表示不做这项检查（与其余具名 init 上限同一个口径）。
        // `Indeterminate` 才计入截断：它表示"我没能力判或没算完"。
        // `GreedyFailed` 必须**可见**：评审 N7 指出它既不进截断、又不进证据、
        // 还被 `out _` 丢弃 ⇒ "算完了没找到"在结果物上完全不存在。
        // 它与 `Indeterminate` 的处置不同（换算法 vs 加预算），
        // 压成一个"没方案"就分不清该做哪件事。
        var supportVerdict = PlanSupportVerdict.NotChecked;
        if (limits.SupportCheckExpansions > 0 && limits.SupportCheckActions > 0)
        {
            supportVerdict = PlanSupportReachability.Find(
                kernel,
                seeded,
                limits.SupportCheckActions,
                limits.SupportCheckExpansions,
                out _);
        }

        // `Indeterminate` 才计入截断：它表示"我没能力判或没算完"。
        // `GreedyFailed` **不计**——那是"算完了没找到"，不参与最优性证明。
        var supportIndeterminate = supportVerdict == PlanSupportVerdict.Indeterminate;

        return new OracleSearch(kernel, horizonMs, limits, candidateBuffer, randomSource).Run(seeded, supportIndeterminate, supportVerdict);
    }

    /// <summary>
    /// 把 oracle 的结果与一个**参照搜索**的结果对比，得出 gap。
    ///
    /// <para>
    /// 参照搜索通常是 P1 的近似求解器。这个对比是"我们的搜索到底差多少"的唯一诚实答案，
    /// 因此以下任一情形都**不给 gap**（<c>NaN</c>），而不是记成 0：
    /// </para>
    /// <list type="bullet">
    /// <item><description>任一方没找到可行解。</description></item>
    /// <item><description><b>oracle 自己没被证明最优</b>（触顶或被任何自身上限剪枝过）。
    /// 这条最容易漏：一个被截断的 oracle 返回的方案只是"目前最好"，拿它当最优值会凭空造出一个差距，
    /// 而"我们的求解器还差 N"这个结论会成为假结论。</description></item>
    /// <item><description>参照搜索自己触顶（它的收益是下界，不是最优值，差距会偏大）。</description></item>
    /// </list>
    /// </summary>
    public static PlanOracleReport Compare(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer,
        IPlanReferenceSolver referenceSearch)
    {
        ArgumentNullException.ThrowIfNull(referenceSearch);
        var oracleResult = Solve(kernel, start, horizonMs, limits, candidateBuffer);
        var referenceResult = referenceSearch.Solve(kernel, start, horizonMs, limits);

        var gap = float.NaN;
        // oracle 侧必须**自证最优**；参照侧只要求"可行且没触顶"（它从不自称最优）。
        if (oracleResult.Status == PlanResultStatus.Feasible
            && oracleResult.OptimalityProven
            && oracleResult.Reward.HasScore
            && referenceResult.Status == PlanResultStatus.Feasible
            && referenceResult.Reward.HasScore
            && !referenceResult.Statistics.BudgetReached
            && !referenceResult.OracleStatistics.CapReached)
        {
            gap = oracleResult.Reward.Score - referenceResult.Reward.Score;
        }

        return new PlanOracleReport(oracleResult, referenceResult, gap);
    }

    // 一次搜索的全部可变状态收在这里，避免污染公开 API（每次 Solve 都是全新实例）。
    private sealed class OracleSearch
    {
        private readonly IPlanningKernel _kernel;
        private readonly long _horizonMs;
        private readonly PlanOracleLimits _limits;
        // **这一场搜索面对的是哪一条世界线**；`null` 表示"没有声明场景"，于是走求积。
        //
        // 它存在的理由（计划 §8 第 3 条）：`floor(n·p)` 的单轨迹给的是"14 次 80% 恰好 11 次"，
        // 而真期望是 11.2。线性收益下两者恰好一致，非线性处（资源上限、阈值档位、连击长度）
        // 不一致。声明了场景之后，每个机会节点由 `(seed, key)` 裁决，跑 N 条世界线取平均才是期望。
        //
        // **它绝不能由运行时随机填充**：`null` 与"世界没裁决"是两件事，前者是"我按求积算"，
        // 后者是"我停下等世界"（`PlanRandomPolicy.Explicit`）。这份搜索永远不等世界。
        private readonly IPlanRandomSource? _randomSource;
        // 候选池：**按递归层分区**的同一块数组（一次分配、逐层一格不重叠区域）。
        //
        // 这里曾经是整个搜索共用的一份 `PlanAction[]`（`_candidateBuffer`）：`Expand` 把它交给
        // `CandidateActions` 覆写、然后逐条读；递归进入子节点时子节点又覆写同一份，于是父层还没走完的
        // 候选被顶掉，**部分分支被静默跳过**。跳过不记在任何计数器上，所以 `CapReached` 仍是 false、
        // 最优性照样"被证明"——那是一个假的最优（实测 1800 ms 报 820 / 真值 880，3000 ms 报 1000 / 真值 1060）。
        //
        // 修法不是"每层各自 new 一份"：节点展开是热路径，每节点一次分配会直接撞分配门。
        // 改成同一块数组按层切片：第 level 层占 `[level * _regionLength, + _regionLength)`，
        // 子层从父层区域**之后**开始写，于是"子层写坏父层待迭代项"在结构上不可能发生。
        // 区域长度仍等于调用方给的缓冲长度：**域容量语义不变**（写满仍记 BufferPrunes）。
        //
        // 分配量：按 DFS **实际达到**的深度几何增长（1 → 2 → 4 → …），每次增长 `Array.Resize` 拷一份已有区域。
        // 所以一个 Solve 最多 1 + log2(最大深度 + 1) 次分配，越过最深一层之后**逐节点零分配**。
        // 上界是 `(MaxActions + MaxWaits + 1) × 区域长度 × sizeof(PlanAction)`：
        // 总步数（= 层号）本身就被"推进边不得越过 MaxActions + MaxWaits"和计划长度上限两条判据卡住，
        // 所以 (6, 6) 的 oracle 最多 13 层区域（按 2 倍增长实分 16 层）。
        private PlanAction[] _candidatePool;
        // 每层区域的格数 = 调用方缓冲长度。
        private readonly int _regionLength;
        // 池子当前能放下多少层区域（几何增长，按需扩）。
        private int _regionCount;
        // 路径按 PlanStep 记：动作步骤与推进步骤是两种东西，混成一个 PlanAction 会让方案里
        // 出现内核自己判非法的"等待"（见 PlanStep 的说明）。两个缓冲都预分配，逐节点零分配。
        private readonly PlanStep[] _bestPlan = new PlanStep[64];
        private readonly PlanStep[] _currentPlan = new PlanStep[64];
        private PlannerState _bestTerminalState;
        private int _currentLength;
        private int _bestLength;
        // 目前找到的最优 **Score**（不是累计收益）。
        private float _bestReward = float.NegativeInfinity;
        // 与那个最优 Score 对应的累计收益（报告时分开填，两量不许混）。
        private float _bestCumulativeReward;
        // 含义是"有一个末端**被评了分**"，不是"搜索走到了一个末端"：走到末端但读不出分数
        // （NaN）不算答案，见 RecordCompletion。
        private bool _foundFeasible;
        // 走到过、但分数读不出来（NaN）的末端数。它进 PlanOracleStatistics，于是
        // "一条不可读分支从未被评估过"这件事在结果上可观测，最优性也因此不成立。
        private int _unscoredTerminals;

        // 联合支持方案检查是否截断（由 `Solve` 在搜索之前算出并传进来）。
        // 它只影响读数：截断 ⇒ `CapReached` ⇒ `OptimalityProven` 为假。
        private bool _supportCheckTruncated;

        // 支持检查的结论（四档）。**`GreedyFailed` 与 `Indeterminate` 处置不同**：
        // 前者"算完了没找到"（换算法），后者"没算完/判不了"（加预算）。
        // 压成一个"没方案"会让调用方分不清该做哪件事。
        private PlanSupportVerdict _supportVerdict;
        private int _expandedNodes;
        private int _maxDepthReached;
        // 整个搜索里枚举过的候选动作总数（不含重复）。穷举类证据用它说明"域有多大"。
        private long _candidateTotal;
        private bool _budgetReached;
        private int _actionCapPrunes;
        private int _waitCapPrunes;
        private int _advanceCapPrunes;
        private int _bufferPrunes;
        private int _planLengthPrunes;

        internal OracleSearch(
            IPlanningKernel kernel,
            long horizonMs,
            PlanOracleLimits limits,
            Span<PlanAction> candidateBuffer,
            IPlanRandomSource? randomSource = null)
        {
            _kernel = kernel;
            _horizonMs = horizonMs;
            _limits = limits;
            _randomSource = randomSource;
            // 区域长度就是调用方给的缓冲长度：**域容量语义与修复前逐位相同**。
            _regionLength = candidateBuffer.Length;
            // 第一层现在就分配，且按 1 层起步：搜索深度为 1 的题（起点即末端 / 只展开一层）
            // 与修复前的分配次数完全一致，不付任何额外代价。
            _regionCount = 1;
            _candidatePool = new PlanAction[_regionLength];
            _bestTerminalState = default;
        }

        // 第 level 层的候选区域起点（格）：第 0 层从 0 起，第 n 层从 n × 区域长度 起。
        //
        // **子层从父层区域之后开始写**，于是"子层覆写父层待迭代项"在结构上不可能发生——
        // 这正是修复前后唯一的差别，也是 `ParentCandidatesSurviveChildExpansion` 钉住的那件事。
        //
        // 池子不够长时按 2 倍几何增长。增长只发生在"第一次走到这么深"的时候：
        // `Array.Resize` 会拷一份已有内容，所以**父层区域的内容在新数组里逐位不变**，
        // 调用方据此可以只记住自己的起点、不必持有 Span（持 Span 跨递归会在扩容时指向旧数组）。
        private int RegionStart(int level)
        {
            if (level >= _regionCount)
            {
                var target = _regionCount;
                while (target <= level)
                    target *= 2;
                Array.Resize(ref _candidatePool, target * _regionLength);
                _regionCount = target;
            }

            return level * _regionLength;
        }

        internal PlanResult Run(in PlannerState start, bool supportCheckTruncated, PlanSupportVerdict supportVerdict)
        {
            // **方案生成时的版本必须能带出搜索**：`Solve` 折进起点的约束/模型/环境三个分量
            // 只有随结果交出去才有意义。搜索内部不读 `Versions`（转移与终值都用不到它），
            // 所以这里取一次、**每一条出口**都带上同一个值——不能只在 `Feasible` 上带，
            // 否则"这次没搜到方案"与"这次搜到的方案在哪个版本下有效"就成了两个无法对齐的世界。
            var planVersions = start.Versions;
            _supportCheckTruncated = supportCheckTruncated;
            _supportVerdict = supportVerdict;
            // **未知解禁的检查先于搜索，且与"搜索有没有找到解"无关。**
            //
            // 契约（planner-v1.md "约束、许可与义务"）把这件事写成两句话：判定按**区间相交**、先于搜索；
            // 不许因为"起点此刻不在锁内"而跳过检查，也不许因为"搜索恰好找到了一条解"就把风险省掉。
            // 所以它只能待在 Expand 之前。放进"没找到解"那条分支里就只剩一半：只有失败时才查，
            // 于是"锁从未来开始 + 搜索碰巧绕出一条解"会把风险整段吞掉——那正是把"未来会锁"
            // 读成"没有锁"，也就是契约明令禁止的"猜一个时刻"。
            // 紧急策略来源**从约束集取**，不写死 null，并且**三条出口都要带**：
            // 上层要据此知道"这次结论是在一条已声明的应急政策下作出的"。写死 null 会让
            // `UsedEmergencyPolicy` 对 oracle 永远为假，于是"放宽过哪条要求"在结果物上整段消失；
            // 而只给 Feasible 留通道会漏掉更该被追问的情形——政策生效之后仍然证明不可行、
            // 或者仍然撞上预算（契约把冲突→Infeasible 这个场景写在同一句里，正是那一格）。
            var policySource = _kernel.Constraints?.EmergencyPolicyApplied == true
                ? _kernel.Constraints.EmergencyPolicySource
                : null;

            if (TryBuildUnknownReleaseEvidence(start, out var unknownEvidence))
            {
                // 搜索一个节点都没展开：结论来自那条约束本身，不来自穷举，所以读数必须如实是 0。
                var blockedStatistics = BuildStatistics();
                return PlanResult.UnknownForbidsDecision(
                    new[] { unknownEvidence },
                    blockedStatistics,
                    BuildOracleStatistics(blockedStatistics),
                    emergencyPolicySource: policySource,
                    versions: planVersions);
            }

            // **硬约束互相矛盾 ⇒ 先于搜索报 Infeasible。**
            //
            // 判据与未知解禁同一条：这个问题的答案与"搜索有没有找到解"无关。
            // 一组互相矛盾的硬约束不会因为搜索碰巧绕出一条路就变成不矛盾——
            // 把冲突放进"没找到解"那条分支里就只剩一半（只有失败时才查），
            // 而"有冲突 + 搜索碰巧找到解"会把矛盾整段吞掉。
            //
            // 冲突检测需要"动作 id → 种类"的表来比较类别禁令与动作义务的重叠；
            // 由内核自报（`IPlanningKernel.ActionKinds`），因为包与外层拿不到那张表。
            // **已错过的义务 ⇒ 不可行，先于搜索。**
            //
            // 这一步是 P2 阶段评审的 N1：一条永不可能满足的硬义务，以前会被搜索完全忽略
            // （实测 `status=Feasible, steps=12, evidence=0`），因为
            // `CollectMissedEvidence` 在生产路径上**零调用点**。
            //
            // 契约（`planner-acceptance-v1.md:20`）要求"义务无解不得静默成功"。
            // 错过是**已经发生的事实**——窗口过去而义务没完成，方案就已经不合法；
            // 它不是"搜索还没找到办法"，所以判据与搜索结果无关，必须放在 `Expand` 之前。
            //
            // 只读**已经标成 `Missed`** 的那些：`MarkMissedObligations` 会在推进时打标，
            // 这里不再自己判窗口——两处判据会分叉，而分叉的那一侧没有可见症状。
            var missedEvidence = new PlanInfeasibilityEvidence[PlanCapacity.Obligations];
            var missedCount = PlanObligationEvaluator.CollectMissedEvidence(
                start, missedEvidence.AsSpan(), out var missedTruncated);
            if (missedCount > 0)
            {
                var obligationStatistics = BuildStatistics();
                return PlanResult.Infeasible(
                    missedEvidence.AsSpan(0, missedCount).ToArray(),
                    obligationStatistics,
                    BuildOracleStatistics(obligationStatistics) with
                    {
                        // 证据装不下时"我只报了其中几条"必须可观测。
                        ConstraintConflictTruncated = missedTruncated
                    },
                    emergencyPolicySource: policySource,
                    versions: planVersions);
            }

            // **单方类证据**：先于搜索、与有没有找到解无关。
            // 三条能确定的事实（已死 / 风险预算最坏也死 / 没有可攻击目标 / 终点已过），
            // 每一条都能单独证明"这条路走不通"，不需要穷举。
            if (PlanInfeasibilityReasoning.TryFindSinglePartyReason(
                    start,
                    // **由内核给，不硬写 `Unknown`。** 硬写会让"风险预算 ⇒ 生存不可能"
                    // 那条分支在规划入口上永远不可达——即"类型存在、生产路径没有输入"，
                    // 与这个项目前几轮反复出现的形状一样。内核给不出时它返回 `Unknown`，
                    // 那条分支自然不参与判定（未知构不成证据）。
                    _kernel.RiskBudget(start),
                    out var singlePartyEvidence))
            {
                var singleStatistics = BuildStatistics();
                return PlanResult.Infeasible(
                    new[] { singlePartyEvidence },
                    singleStatistics,
                    BuildOracleStatistics(singleStatistics),
                    emergencyPolicySource: policySource,
                    versions: planVersions);
            }

            if (TryBuildConflictEvidence(out var conflictEvidence))
            {
                var conflictStatistics = BuildStatistics();
                return PlanResult.Infeasible(
                    new[] { conflictEvidence },
                    conflictStatistics,
                    BuildOracleStatistics(conflictStatistics),
                    emergencyPolicySource: policySource,
                    versions: planVersions);
            }

            Expand(start, 0f, actionCount: 0, waitCount: 0, advanceCount: 0, level: 0);

            var statistics = BuildStatistics();
            var oracleStatistics = BuildOracleStatistics(statistics);

            if (_foundFeasible)
            {
                var steps = new PlanStep[_bestLength];
                Array.Copy(_bestPlan, steps, _bestLength);
                var reward = new PlanRewardBreakdown(
                    _bestCumulativeReward,
                    _kernel.HorizonScore(_bestTerminalState, _horizonMs),
                    _kernel.EstimateTerminalValue(_bestTerminalState, _horizonMs),
                    _kernel.EstimateReturnToGo(_bestTerminalState, _horizonMs));
                // 最优性只在"穷举走完且没有任何上限剪枝"时成立。
                return PlanResult.Feasible(
                    steps,
                    reward,
                    statistics,
                    emergencyPolicySource: policySource,
                    optimalityProven: oracleStatistics.OptimalityProven,
                    oracleStatistics: oracleStatistics,
                    versions: planVersions);
            }

            // 没找到解：只有"穷举完整走完、未触顶、未剪枝"才能说不可行。
            // 任何一种上限剪掉过分支，"不存在"这句话就没有被证明 —— 那是预算耗尽，不是不可行。
            // 两条出口都带策略来源（变量在搜索之前就算好了）：应急政策下作出的结论，
            // 哪怕是"不可行"或"预算耗尽"，也必须让上层看得见是哪条政策在起作用。
            // 契约描述的冲突场景恰好落在 Infeasible 上，只给 Feasible 留通道等于把那一格整段丢掉。
            if (!oracleStatistics.AnyTruncation)
            {
                // 穷举完成却没有可行解：这是一个**证明**，而不是"搜累了"。
                // 证据必须说清"从起点起，全部合法动作序列都不满足硬约束/义务"，
                // 并且点名是谁的要求到不了 —— 不能用一个占位主体糊过去。
                return PlanResult.Infeasible(
                    new[] { BuildExhaustiveEvidence(start) },
                    statistics,
                    oracleStatistics,
                    emergencyPolicySource: policySource,
                    versions: planVersions);
            }

            return PlanResult.BudgetExhausted(statistics, oracleStatistics, policySource, planVersions);
        }

        /// <summary>
        /// 是否有"结束时刻未知"的硬约束与 <c>[起点, 视界]</c> **区间相交**；有则造一条**点名它**的未知类证据。
        ///
        /// <para>
        /// <b>判据是区间相交，不是"起点此刻是否在锁内"。</b> 结束未知的约束从 <c>StartMs</c> 起一直生效
        /// （见 <see cref="PlanConstraint.AppliesAt"/>），它的有效区间是 <c>[StartMs, +inf)</c>，
        /// 于是与 <c>[NowMs, HorizonMs]</c> 相交的条件恰好是 <c>StartMs &lt;= HorizonMs</c>。
        /// 只查 <see cref="PlanConstraint.AppliesAt"/>（等价于 <c>StartMs &lt;= NowMs</c>）会把
        /// "锁从未来开始"读成"没有锁"——一条 2500 ms 才上锁、解禁未知的硬 <c>ActionLock</c>
        /// 会让整个搜索视界内的未来被禁掉，而那个读数在起点上完全看不见。
        /// </para>
        /// <para>
        /// 已知结束的约束**不产这类证据**：它的解禁时刻已知，属于"要进入未来规划"的普通硬约束，
        /// 由搜索自己承担，不需要上层去弄清楚任何事。
        /// </para>
        /// <para>
        /// 调用位置在 <c>Expand</c> **之前**，所以它是一条"先看事实再搜"的前置检查，
        /// 而不是"没搜到时的补救"。因此命中的结论无条件优先于搜索结果——
        /// 一条解禁未知的锁让"这条方案是不是最优"这个问题本身失去意义。
        /// </para>
        /// </summary>
        /// <summary>
        /// 硬约束互相矛盾时产出证据。**先于搜索、与有没有找到解无关。**
        ///
        /// <para>
        /// 检测用 <see cref="PlanConstraintSet.DetectConflicts"/>，它已经会：
        /// ① 跳过软约束与已被紧急策略覆盖的；② 只比"一方禁令、一方义务"的对；
        /// ③ 窗口不相交的不算冲突。
        /// </para>
        /// <para>
        /// 这里的职责只是**把它接进规划入口**，并把结果转成证据。三件事必须做对：
        /// </para>
        /// <list type="bullet">
        /// <item><description><b>需要内核自报的动作种类表</b>（<see cref="IPlanningKernel.ActionKinds"/>）：
        /// 没有它，"爆发类别禁令 vs 战斗之声义务"这类矛盾查不出来（主体数值永不相等）。
        /// 内核不提供时**不报假冲突**，只是检测能力退化成"只比主体数值相等"。</description></item>
        /// <item><description><b>截断必须报</b>：冲突多到装不下时 <c>truncated</c> 为真，
        /// 而"我只看到这么多冲突"不等于"只有这么多"。</description></item>
        /// <item><description><b>证据必须点名双方</b>：<see cref="PlanInfeasibilityEvidence.FromConflict"/>
        /// 把两条约束都记进去，匿名证据会被 <see cref="PlanResult.Validate"/> 拒收。</description></item>
        /// </list>
        /// </summary>
        private bool TryBuildConflictEvidence(out PlanInfeasibilityEvidence evidence)
        {
            evidence = default;
            if (_kernel.Constraints is not { } constraints || constraints.Count < 2)
                return false;

            // 容量进 `PlanCapacity`，与其余固定表同一个口径；写不下时 `truncated` 为真。
            var buffer = new PlanConstraintConflict[PlanCapacity.ConstraintConflicts];
            var count = constraints.DetectConflicts(buffer.AsSpan(), out var truncated, _kernel.ActionKinds);
            if (count == 0)
                return false;

            // 取第一条冲突作为证据，但**把双方都带上**。
            evidence = PlanInfeasibilityEvidence.FromConflict(buffer[0]);

            // 截断与"恰好只有一条"必须不同形：记进 oracle 统计而不是静默。
            if (truncated)
                _constraintConflictTruncated = true;

            return true;
        }

        // 冲突检测是否截断过。进 `PlanOracleStatistics.CapReached`——"我没看完所有冲突"
        // 与"没有更多冲突"必须不同形。
        private bool _constraintConflictTruncated;
        private bool TryBuildUnknownReleaseEvidence(in PlannerState start, out PlanInfeasibilityEvidence evidence)
        {
            evidence = default;
            if (_kernel.Constraints is not { } constraints)
                return false;

            for (var index = 0; index < constraints.Count; index++)
            {
                if (!constraints.TryGetAt(index, out var constraint))
                    continue;
                if (!constraint.IsHard || constraint.HasKnownEnd)
                    continue;
                // **被应急策略放开的约束不再生效，不许拿它的名字当拦路理由。**
                // 约束集自己在 IsProhibited / TryGetActionLockEnd 等处都查这个标志，这里漏查就会
                // 出现"同一问题两个答案"：集合说"这条已放宽、不禁止、无锁"，oracle 却仍以它为由
                // 拒绝判定。调用方明明声明了政策，结果被那条政策已经作废的约束挡住，是比漏检更糟的一种错。
                if (constraints.IsOverriddenByEmergencyPolicy(index))
                    continue;
                // 区间相交：未知结束 → 有效区间是 [StartMs, +inf)，与 [NowMs, HorizonMs] 相交
                // 当且仅当约束起点不晚于视界。起点早于/等于视界就一定会被这个搜索视界碰到。
                if (constraint.StartMs > _horizonMs)
                    continue;

                evidence = PlanInfeasibilityEvidence.OpenEnded(
                    start.NowMs,
                    PlanEvidenceParty.FromConstraint(constraint),
                    "a hard constraint with an unknown release instant overlaps the search window; refusing to decide while its release instant is unknown");
                return true;
            }

            return false;
        }

        // 搜索读数两个入口：正常路径与"前置检查拦下"路径共用，避免两处各拼一次而慢慢走形。
        private PlanSearchStatistics BuildStatistics() =>
            new(
                _expandedNodes,
                _limits.NodeBudget,
                _budgetReached,
                _limits.MaxActions + _limits.MaxWaits,
                _maxDepthReached);

        private PlanOracleStatistics BuildOracleStatistics(in PlanSearchStatistics statistics) =>
            new(
                statistics,
                CapReachedByLimits: _actionCapPrunes > 0 || _waitCapPrunes > 0 || _bufferPrunes > 0 || _planLengthPrunes > 0,
                ActionCapPrunes: _actionCapPrunes,
                WaitCapPrunes: _waitCapPrunes,
                BufferPrunes: _bufferPrunes,
                PlanLengthPrunes: _planLengthPrunes)
            {
                AdvanceCapPrunes = _advanceCapPrunes,
                // 不可读的末端同样是一次**真实的截断**：它让"最优性"与"穷举完成"两句话都失去依据。
                // 不接进统计的话，"所有末端都读不出分数"会退化成一次干净的触顶——
                // 读数上看不出任何异常，而结论已经在骗人。
                UnscoredTerminals = _unscoredTerminals,
                // 搜索内部真正用来比大小的那个分数。它应当在 Feasible 路径上与
                // `PlanRewardBreakdown.Score` 逐位相等——两处各算一次是历史形状，
                // 而"只在其中一处多加一项"不会让报告变形、也不会让别的断言失败，
                // 只会静默地把搜索引到错的分支上。抬出来才可能被钉住。
                RankedScore = _foundFeasible ? _bestReward : float.NaN,
                SupportCheckTruncated = _supportCheckTruncated,
                SupportVerdict = _supportVerdict,
                // 冲突检测截断同样是"我没看完"：把它排除在外会让一次被剪断的冲突检测
                // 仍然自称"穷举完成、最优已证明"。
                ConstraintConflictTruncated = _constraintConflictTruncated
            };

        // 穷举完成但无解时的证据。
        //
        // 这时**没有单一元凶**：穷举证明的是"全部合法序列都不满足"，硬点名一条约束就只能编。
        // 所以用 DomainExhaustive 这一类，并携带可复核的域规模——别人用同一个域重跑就能确认。
        // 绝不拿哨兵主体（FromSubject(0, ...)）冒充"某一方"，那正是注释里禁止的糊法。
        private PlanInfeasibilityEvidence BuildExhaustiveEvidence(in PlannerState start) =>
            PlanInfeasibilityEvidence.DomainExhaustive(
                start.NowMs,
                candidateTotal: _candidateTotal,
                expandedNodes: _expandedNodes,
                detail: "exhaustive search over the whole legal domain found no plan meeting the hard constraints or obligations");

        // 穷举：枚举全部合法动作，逐个递归。
        //
        // **层号是显式参数，不从 `_currentLength` 反推。** `_currentLength` 是"路径上已经有几步"，
        // 它与递归层号在动作边与推进边上各自 `++/--`；两者今天恰好同步，但那是一条**没有证明过的相等**，
        // 而候选区域的互不重叠完全依赖它。差一层的后果不是崩溃，而是"最深那一级的父子共用一格区域"——
        // 于是父层候选又被子层覆写，缺陷原样回来一层，读数上仍然自称最优。层号只由递归自己推进。
        private void Expand(in PlannerState state, float accumulatedReward, int actionCount, int waitCount, int advanceCount, int level)
        {
            _expandedNodes++;
            if (_expandedNodes > _limits.NodeBudget)
            {
                _budgetReached = true;
                return;
            }

            // 深度按**总步数**算：推进步骤也占一格，所以它必须进这个读数，
            // 否则"计划有 30 步、最大深度 6"这种自相矛盾的读数会被当成正常。
            var depth = actionCount + waitCount + advanceCount;
            if (depth > _maxDepthReached)
                _maxDepthReached = depth;

            if (_kernel.IsTerminal(state, _horizonMs))
            {
                // **带着已错过的义务到达末端，不是"完成"，是"死路"。**
                //
                // P3 第四次评审 N1：`RecordCompletion` 在 `IsTerminal` 为真时**无条件**记录，
                // 于是"走到视界、但义务没做"被判成可行解。实测修前：
                // `ActionObligation#100@[2000,8000)` + 视界 10 000 ⇒ 
                // `Feasible score=1516`，方案里一次都没打 100；
                // subject 换成不存在的 `999_999` ⇒ 结果逐字节相同。
                //
                // 违反 `planner-acceptance-v1.md` 必过门"义务无解不得静默成功"。
                //
                // `ToyKernel` 靠"义务已错过 ⇒ 候选为空"把它变成死路，而真实内核的
                // `IsTerminal` 只看时间/死亡/战斗结束——所以两个内核在这一点上语义不同。
                // 这里以内核无关的方式补上同一条判据：**末端带 Missed 义务就不算答案**。
                if (state.MissedObligationCount > 0)
                {
                    return;
                }

                RecordCompletion(state, accumulatedReward);
                return;
            }

            // **本层的候选区域是这一层自己的**：第 `level` 层占 `[level × 区域长度, + 区域长度)`，
            // 子层从本层区域**之后**开始写，于是下面这个 for 循环跨递归读到的本层候选永远是
            // 本层枚举出来的那一条——修复前共用一份缓冲时，正是这一步被破坏。
            //
            // 这里只留区域**起点**（整数），不留 `Span`：子递归可能触发池子扩容，
            // 扩容后旧 Span 指向的数组已被换掉，于是"父层的候选"会变成一份过期快照。
            var regionStart = RegionStart(level);
            var count = _kernel.CandidateActions(state, _candidatePool.AsSpan(regionStart, _regionLength), out var domainTruncated);
            _candidateTotal += count;
            // 两种截断都要记：内核自报的域截断，以及"缓冲被写满"这个保守判据（写满与刚好这么大不可区分）。
            // 少记任何一种，一次缩水的搜索就会自称穷举，于是"最优已证明"变成假话。
            if (domainTruncated || count >= _regionLength)
                _bufferPrunes++;

            for (var index = 0; index < count; index++)
            {
                if (_budgetReached)
                    return;

                // 每轮都按起点重取：子递归扩容过也不影响这里（同一个 level 的偏移不变）。
                var action = _candidatePool[regionStart + index];
                var isWait = action.IsWait;
                if (isWait ? waitCount >= _limits.MaxWaits : actionCount >= _limits.MaxActions)
                {
                    // 上限剪掉了一次展开机会：记下来，于是"最优性"与"不可行"都不再可证。
                    if (isWait)
                        _waitCapPrunes++;
                    else
                        _actionCapPrunes++;
                    continue;
                }

                if (_currentLength >= _currentPlan.Length)
                {
                    // 计划长度上限：与候选缓冲是**两个**上限，分开计数（契约 §2.1 要求五项逐项可观测）。
                    _planLengthPrunes++;
                    continue;
                }

                if (!_kernel.IsLegal(state, action, out _))
                    continue;
                // 有场景就按场景裁决（同一条世界线），没有就退回求积——两条路的结算规则
                // 都是内核里同一个 `ApplyCore`，差别只在"这个机会节点算成命中还是不命中"。
                if (!_kernel.Apply(state, action, _randomSource, out var nextState, out var effectiveAtMs))
                    continue;

                // **越过视界的候选不是候选。** 内核判合法用的是**机制自己的**视界，
                // oracle 的视界可以更短（调用方按当前决策需要给的窗口），于是"内核说合法"的
                // 一条等待/动作可以把时间推到 oracle 视界之外——那条分支在视界外的收益
                // 既不属于本问题，也不该参与比较。它与 ExpandToNextEvent 里同一条判据必须对称：
                // 只在一边有，等于"推进边不许出去、动作边可以出去"，于是结果里会出现
                // 一条落在视界之外的最后步骤，而它看起来完全正常。
                if (nextState.NowMs > _horizonMs)
                    continue;

                var reward = _kernel.RewardOfTransition(state, action, nextState, state.NowMs, effectiveAtMs);
                _currentPlan[_currentLength++] = PlanStep.FromAction(action);
                Expand(nextState, accumulatedReward + reward, actionCount + (isWait ? 0 : 1), waitCount + (isWait ? 1 : 0), advanceCount, level + 1);
                _currentLength--;
            }

            // 一个动作都展开不了、且没触顶：这是**死路**（义务过期/无合法动作）。
            // 死路只说明"这条分支走不通"，不说明"整体不可行"——
            // 证明要等整棵树走完都没找到可行解，由 Run 统一生成（见 BuildExhaustiveEvidence）。

            // **但还有一条边：推进到下个事件。**
            // 没有它，任何"整段窗口内所有动作都被禁"的局面（`ActionLock` 就是）都会变成
            // "没有候选 → 死路 → 整棵树没有可行解"，于是 oracle 会**证明**一个假不可行。
            // 这条边不是"等一个动作"（那样会被 `ActionLock` 禁掉），而是时间跨过窗口末尾，
            // 所以它必须在候选域之外单独走一次。
            ExpandToNextEvent(state, accumulatedReward, actionCount, waitCount, advanceCount, level);
        }

        /// <summary>
        /// 走"推进到下个事件"这条边：不选动作，只把时间推到下一个机制边界。
        ///
        /// <para>
        /// 只在**确实推进了时间**时才展开——<c>nextEventMs &lt;= nowMs</c> 会造出零推进的自环，
        /// 让穷举无限下沉。这条边界同时保证"死路"仍然可以被判成死路。
        /// </para>
        /// <para>
        /// 它记下来的是 <see cref="PlanStep.Advance"/> 而**不是**一条等待动作：等待在
        /// <see cref="PlanConstraintKind.ActionLock"/> 窗口内本身就被禁，写成等待会让返回的方案
        /// 里含着内核自己判非法的步骤。它也因此**不占等待额度**——等待额度是调用方
        /// 通过 <see cref="PlanOracleLimits.MaxWaits"/> 授权的"他可以等几次"，而时间自然流过不是授权。
        /// 但它仍要有上限，见下面的总步数判据。
        /// </para>
        /// <para>
        /// <paramref name="level"/> 是**递归层号**，由调用方显式推进（推进边也是一层）：
        /// 推进边同样会递归进 <see cref="Expand"/>，所以它必须把层号 +1 传下去，
        /// 否则推进边之后的子节点会拿到祖父那一格的候选区域。层号不从 `_currentLength` 反推，
        /// 理由见 <see cref="Expand"/> 的开头。
        /// </para>
        /// </summary>
        private void ExpandToNextEvent(in PlannerState state, float accumulatedReward, int actionCount, int waitCount, int advanceCount, int level)
        {
            if (!_kernel.AdvanceToNextEvent(state, _horizonMs, _randomSource, out var nextState, out var atMs))
                return;
            if (atMs.DueAtMs <= state.NowMs || nextState.NowMs <= state.NowMs)
                return;

            // 事件边也占一个"步"，所以同样受计划长度上限约束（否则它可以无限展开而不可观测）。
            if (_currentLength >= _currentPlan.Length)
            {
                _planLengthPrunes++;
                return;
            }

            if (nextState.NowMs > _horizonMs)
                return;

            // 推进边自己的上限：总步数不得超过"动作数 + 等待数"。没有这一条，"一直往下一个事件跨"
            // 可以无限展开，而它既不占动作额度也不占等待额度。撞到它就是一次真实的截断，
            // 所以必须单独计数并进 CapReached（否则被剪过的搜索会自称穷举完成）。
            if (actionCount + waitCount + advanceCount >= _limits.MaxActions + _limits.MaxWaits)
            {
                _advanceCapPrunes++;
                return;
            }

            // **推进边必须记录跨过区间的被动收益。**
            //
            // P3 第五次评审 B1（blocker）：原来这里写"推进边不带收益（它是时间过去），
            // 代价由期界与累计收益自然体现"——**那句话是假的**。在这个内核上，
            // 时间过去本身会产生收益：DoT 跳伤、团队支援窗、复唱恢复后的可用性，
            // 都落在被跨过的那段区间里。丢弃它们会让 oracle **系统性低估**。
            //
            // 实测（挂上 DoT 之后纯推进 3 秒）：`RewardOfTransition = 15`；9 秒 = `49.5`。
            // 也就是说推进边不是"无收益"，而是"收益全在区间里"。
            //
            // 更严重的后果：`ReplayResidual` 用同一个漏记算式重放，
            // 于是 `meanResidual=0` 是**两个错数互相印证**——它看起来像"标签自洽"，
            // 实际是"两边都少算了同一笔"。
            var advanceReward = _kernel.RewardOfTransition(
                state, default, nextState, state.NowMs, nextState.NowMs);

            // 读数不可用（`NaN`）就不展开这条分支：未知不许当成 0。
            if (float.IsNaN(advanceReward))
                return;

            _currentPlan[_currentLength++] = PlanStep.Advance(nextState.NowMs);
            Expand(nextState, accumulatedReward + advanceReward, actionCount, waitCount, advanceCount + 1, level + 1);
            _currentLength--;
        }

        private void RecordCompletion(in PlannerState state, float accumulatedReward)
        {
            // **按 Score 挑最优，不是按累计收益。**
            // 契约（planner-v1.md "收益与标签"）要求搜索最大化
            // `CumulativeReward + HorizonScore + TerminalValue`；
            // 只比累计收益会在 TerminalValue 随状态变化时挑错分支（视界末端状态不同，截断补偿不同），
            // 而报告的却是 Score —— 那会让"最优"与"报告值"对不上，却看不出任何异常。
            var horizonScore = _kernel.HorizonScore(state, _horizonMs);
            var terminalValue = _kernel.EstimateTerminalValue(state, _horizonMs);
            var score = accumulatedReward + horizonScore + terminalValue;
            if (float.IsNaN(score))
            {
                // 估值读不到就不能参与排序：未知不许当成 0，也不许当成"最差"以外的东西——
                // 这里选择"不参与"。但"不参与排序"**不等于**"没来过这里"：计数是必须的，
                // 否则一次全是不可读末端的搜索会看起来像一次干净的穷举。
                _unscoredTerminals++;
                return;
            }

            if (score <= _bestReward)
            {
                // 已经有一条更高的分数记下了：这一条不影响最优，但它**读得出分数**，
                // 所以"有没有被评过分"这件事已经成立，不影响下面的标志。
                return;
            }

            // **只有真的记下了一条带分数的完整方案，才算"找到可行解"。**
            // 这一行不能提前到方法开头：提前的话，"走到末端但估值是 NaN"会把自己钉成可行解，
            // 于是结果报 Feasible + OptimalityProven=true，而它自己的 Validate() 会报
            // "feasible without a readable score"；同时"从没评估过那条 NaN 分支"这个事实
            // 也被抹掉，最优性还是被宣称了。
            _foundFeasible = true;
            _bestReward = score;
            _bestCumulativeReward = accumulatedReward;
            _bestTerminalState = state;
            _bestLength = Math.Min(_currentLength, _bestPlan.Length);
            Array.Copy(_currentPlan, _bestPlan, _bestLength);
        }
    }
}
