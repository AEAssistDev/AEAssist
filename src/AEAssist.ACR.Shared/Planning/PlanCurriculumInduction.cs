using AEAssist.ACR.Shared.Planning;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **课程范围的诱导搜索评测**：逐格、逐起点地量"诱导搜索离已证最优多远"。
///
/// <para>
/// 它存在的理由是一条文档/代码缺口：`planner-acceptance-v1.md` §3.1 冻结的
/// "完整战斗教师差距 ≤ 200"点名案例集是"**六格课程；每格 8 个采样起点**"，
/// 而在此之前唯一可执行的检查只跑**一个起点帧**（h=1800）。
/// 一个冻结门槛如果它的案例集没有可执行对应物，那它只是文字。
/// </para>
/// <para>
/// <b>每一格分别报告，绝不只报总平均。</b> 契约要求"按环境族 / 控制模式 / 义务类型分层报告，
/// 不得用 aggregate 掩盖失效层"。一格崩了而其余五格很好，总平均会看起来完全正常——
/// 这正是分层报告要防的事。
/// </para>
/// </summary>
public static class PlanCurriculumInduction
{
    /// <summary>一个起点的读数。</summary>
    public readonly record struct StartReading(
        // 起点的状态键（可复现定位）。
        long StateKey,
        // 起点的时钟（战斗毫秒）。与状态键一起判"这是不是同一个起点"。
        long AtMs,
        // 该起点上 oracle 的分数；`NaN` = 没证出最优。
        float OracleScore,
        // 诱导搜索的分数；`NaN` = 没产出方案。
        float InducedScore,
        // 无引导（盲搜）的分数；`NaN` = 没产出方案。
        float BlindScore,
        // 诱导搜索的展开节点数。
        int InducedNodes,
        // oracle 的展开节点数。
        int OracleNodes,
        // oracle 是否自证最优。
        bool OptimalityProven)
    {
        /// <summary>诱导搜索相对已证最优的差距；oracle 未证最优时为 `NaN`。</summary>
        public readonly float Gap => OptimalityProven && !float.IsNaN(OracleScore) && !float.IsNaN(InducedScore)
            ? OracleScore - InducedScore
            : float.NaN;

        /// <summary>诱导搜索相对盲搜的改善；任一侧缺失时为 `NaN`。</summary>
        public readonly float GainOverBlind => float.IsNaN(InducedScore) || float.IsNaN(BlindScore)
            ? float.NaN
            : InducedScore - BlindScore;
    }

    /// <summary>一格的读数（含该格的全部起点）。</summary>
    public readonly record struct StageReading(
        PlanCurriculumStage Stage,
        StartReading[] Starts)
    {
        /// <summary>可比起点数（oracle 自证最优且诱导搜索产出了方案）。</summary>
        public readonly int ComparableCount
        {
            get
            {
                var count = 0;
                foreach (var start in Starts)
                {
                    if (start.OptimalityProven && !float.IsNaN(start.Gap))
                        count++;
                }

                return count;
            }
        }

        /// <summary>
        /// 该格**真正不同**的起点数（按 `NowMs` 与状态键去重）。
        ///
        /// <para>
        /// 它与 <see cref="Starts"/> 的长度是两件事：冻结门槛说"每格 8 个采样起点"，
        /// 而如果 8 个里有 7 个是同一帧的重复，那覆盖是 1 而不是 8。
        /// 读数必须能分开这两件事，否则"8/8 可比"会骗人。
        /// </para>
        /// </summary>
        public readonly int DistinctStartCount
        {
            get
            {
                var seen = new HashSet<(long Key, long AtMs)>();
                foreach (var start in Starts)
                    seen.Add((start.StateKey, start.AtMs));

                return seen.Count;

            }
        }

        /// <summary>该格的平均差距；没有可比起点时为 `NaN`（"没测"≠"差距 0"）。</summary>
        public readonly float MeanGap
        {
            get
            {
                var sum = 0f;
                var count = 0;
                foreach (var start in Starts)
                {
                    var gap = start.Gap;
                    if (float.IsNaN(gap))
                        continue;
                    sum += gap;
                    count++;
                }

                return count == 0 ? float.NaN : sum / count;
            }
        }

        /// <summary>该格的最坏差距；没有可比起点时为 `NaN`。</summary>
        public readonly float WorstGap
        {
            get
            {
                var worst = float.NaN;
                foreach (var start in Starts)
                {
                    var gap = start.Gap;
                    if (float.IsNaN(gap))
                        continue;
                    if (float.IsNaN(worst) || gap > worst)
                        worst = gap;
                }

                return worst;
            }
        }
    }

    /// <summary>
    /// 跑完六格：每格用该格的视域与动作上限，每格采 <paramref name="startsPerStage"/> 个起点。
    ///
    /// <para>
    /// 每格各自**重新拟合**估值器，而不是全程共用一份：视域与动作上限变了，
    /// "剩余视域值多少钱"这个量本来就不同。共用一份会让后面几格的估计系统性偏掉，
    /// 而那种偏差在总平均里看不出来。
    /// </para>
    /// </summary>
    /// <param name="kernel">内核。</param>
    /// <param name="seed">采样起点用的种子状态。</param>
    /// <param name="startsPerStage">每格取几个起点。</param>
    /// <param name="induceNodeBudget">诱导搜索的节点预算。</param>
    /// <param name="maxDepth">诱导搜索的最大步数。</param>
    /// <param name="candidateBuffer">候选缓冲。</param>
    /// <param name="stageFilter">
    /// 只跑哪些格。**默认只跑"oracle 能自证最优"的那几格**——因为
    /// 差距（gap）只有在对端有已证最优时才有定义。
    ///
    /// <para>
    /// 为什么必须能过滤：实测跑满六格 × 8 起点要**十几分钟**，因为后四格每格
    /// 都会把 oracle 的上限撞满（`proven=0`）。那既慢又**测不出差距**——
    /// `comparable=0`、`meanGap=NaN`。
    /// </para>
    /// <para>
    /// **撞的是动作数上限，不是节点预算。** 我一开始把原因写成"撞 50 万节点预算"，
    /// 实测逐项排查后是错的：
    /// </para>
    /// <code>
    /// FullCycle (h=12000, MaxActions=6):
    ///   nodes=    500_000  proven=False  capReached=True    6.2s
    ///   nodes=  5_000_000  proven=False  capReached=True   64.5s
    ///   nodes= 20_000_000  proven=False  capReached=True  252.1s
    ///   MaxActions=20      proven=False  capReached=False
    ///   MaxActions=60      proven=False  capReached=False
    /// </code>
    /// <para>
    /// 节点预算加 40 倍、甚至放开动作数上限，都**证不出最优**——后者还更快
    /// （3.1s vs 6.2s），说明真正的约束不是算力而是**搜索形态**：
    /// 12 秒视域里要覆盖一首歌内的资源循环，穷举那条路在这一格上不成立。
    /// </para>
    /// <para>
    /// 所以"后四格没有差距可测"是一条**结构性结论**，而不是"跑得不够久"。
    /// 这个区别重要：前者说明该换证明手段，后者说明该加预算。
    /// </para>
    /// </param>
    public static StageReading[] Run(
        IPlanningKernel kernel,
        in PlannerState seed,
        int startsPerStage,
        int induceNodeBudget,
        int maxDepth,
        Span<PlanAction> candidateBuffer,
        ReadOnlySpan<PlanCurriculumStage> stageFilter = default)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        if (startsPerStage <= 0 || induceNodeBudget <= 0 || maxDepth <= 0)
            return [];

        var baseLimits = PlanOracleLimits.Small;
        var readings = new StageReading[PlanCurriculum.Steps.Length];

        for (var stageIndex = 0; stageIndex < PlanCurriculum.Steps.Length; stageIndex++)
        {
            var step = PlanCurriculum.Steps[stageIndex];

            // 过滤：没被点名的格子记成空读数（`ComparableCount = 0`、`MeanGap = NaN`），
            // 而不是"跑过但没数据"——两者在读数上必须可分。
            if (!stageFilter.IsEmpty && !Contains(stageFilter, step.Stage))
            {
                readings[stageIndex] = new StageReading(step.Stage, []);
                continue;
            }

            var limits = PlanCurriculum.LimitsFor(step, baseLimits);

            // 该格起点：从种子状态出发的可达状态里取。若不够，重复用种子。
            var stageSeeds = new List<PlannerState>();
            var reachable = new PlannerState[256];
            // **深度 3 而不是 2。** 实测深度 2 的 33 个可达状态**全部 `NowMs = 0`**
            // （`distinct NowMs = 1`）——那是**同一帧**的 33 个变体，不是 33 个起点。
            // 深度 3 才有 3 个不同的时刻（0 / 600 / 2500）。
            //
            // 这个区别要紧：冻结门槛说"每格 8 个**采样起点**"，而"同一帧重复 8 次"
            // 会让 `comparable=8/8` 读起来像 8 个独立起点，实际只有 1 个。
            var reachCount = PlanCoverage.EnumerateReachable(
                kernel, [seed], depth: 3, reachable, default, candidateBuffer, out _);
            for (var index = 0; index < reachCount && stageSeeds.Count < startsPerStage; index++)
                stageSeeds.Add(reachable[index]);
            // **不许用重复种子凑数。**
            //
            // 这里原来写 `while (stageSeeds.Count < startsPerStage) stageSeeds.Add(seed);`
            // ——可达状态不够时就重复塞种子。后果是"8 个起点"可以退化成 1 个起点重复 8 次，
            // 而 `comparable=8/8` 照旧显示，读起来完全正常。
            //
            // 现在：不够就**如实少给**，并把"实际有几个不同起点"留在读数里
            // （`StageReading.DistinctStartCount`）。少给是测量结果，凑数是伪造覆盖。

            // 该格自己的估值器：在该格视域的可达状态上拟合。
            var fitFeatures = new List<float[]>();
            var fitTargets = new List<float>();
            for (var index = 0; index < reachCount; index++)
            {
                var sample = reachable[index];
                var sampleHorizon = sample.NowMs + step.HorizonMs;
                var target = BardExactValueJobs.ReturnToGo(kernel, sample, sampleHorizon, limits, candidateBuffer);
                if (float.IsNaN(target))
                    continue;
                fitFeatures.Add(PlanLinearValue.FeaturesOf(sample, sampleHorizon));
                fitTargets.Add(target);
            }

            PlanLinearValue? value = fitTargets.Count >= PlanLinearValue.FeatureCount
                ? PlanLinearValue.Fit(fitFeatures.ToArray(), fitTargets.ToArray())
                : null;

            var starts = new List<StartReading>();
            foreach (var start in stageSeeds)
            {
                var horizon = start.NowMs + step.HorizonMs;
                var oracle = PlanOracle.Solve(kernel, start, horizon, limits, candidateBuffer);

                var induced = value is null
                    ? PlanValueInducedSearch.None(0, budgetReached: false)
                    : PlanValueInducedSearch.Run(
                        kernel, start, horizon, induceNodeBudget, maxDepth,
                        (s, h) => value.ValueOf(s, h), candidateBuffer);

                var blind = PlanValueInducedSearch.Run(
                    kernel, start, horizon, induceNodeBudget, maxDepth, static (_, _) => 0f, candidateBuffer);

                starts.Add(new StartReading(
                    StateKey: start.ComputeCheapKey(),
                    AtMs: start.NowMs,
                    OracleScore: oracle.Reward.HasScore ? oracle.Reward.Score : float.NaN,
                    InducedScore: induced.Score,
                    BlindScore: blind.Score,
                    InducedNodes: induced.ExpandedNodes,
                    OracleNodes: oracle.Statistics.ExpandedNodes,
                    OptimalityProven: oracle.OptimalityProven));
            }

            readings[stageIndex] = new StageReading(step.Stage, starts.ToArray());
        }

        return readings;
    }

    // 某个格是否在过滤名单里。
    private static bool Contains(ReadOnlySpan<PlanCurriculumStage> filter, PlanCurriculumStage stage)
    {
        for (var index = 0; index < filter.Length; index++)
        {
            if (filter[index] == stage)
                return true;
        }

        return false;
    }
}

/// <summary>
/// 给 <see cref="PlanCurriculumInduction"/> 用的薄包装：把 Bard 的精确 V 取成一个不依赖具体内核的调用。
///
/// <para>
/// 它做一次转交，**但不是层边界的缝**：`Jobs/Bard/**` 与其余 `Planning/**` 是同一次编译
/// （以 `<Compile Include>` 链进同一个程序集），所以这里的 `is` 判定是同程序集内的类型检查，
/// 不跨程序集边界。如实写清楚，免得下一个人以为换职业只要实现一个接口。
///
/// <para>
/// **代价：第二个职业会在这里静默拿到 `NaN`**（没有任何提示）。
/// 这是有意的取舍——课程评测目前只对诗人有意义；但它是已知限制，不是设计上的通用性。
/// </para>
/// </summary>
internal static class BardExactValueJobs
{
    /// <summary>从状态出发、到绝对视界的精确 V；证不出最优时为 `NaN`。</summary>
    public static float ReturnToGo(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer) =>
        kernel is Jobs.Bard.BardPlanningKernel
            ? Jobs.Bard.BardExactValue.ReturnToGo(kernel, state, horizonMs, limits, candidateBuffer)
            : float.NaN;
}
