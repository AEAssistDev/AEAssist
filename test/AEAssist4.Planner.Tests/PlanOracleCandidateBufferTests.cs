using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **候选缓冲必须按递归层分开**：父层还没走完的候选不许被子层的 <c>CandidateActions</c> 覆写。
///
/// <para>
/// 这条钉的不是某一组数字，而是一个结构性质。修复前 <c>OracleSearch</c> 只有一份
/// <c>_candidateBuffer</c> 字段：<c>Expand</c> 让内核把本层候选写进去，然后逐条读；
/// 递归进入子节点时子节点又写同一份，于是父层从第二条候选起读到的其实是**子层的候选**。
/// 那些候选在父层往往非法（它们属于子层状态的域），于是一条 <c>continue</c> 就把分支丢掉，
/// 而且不记在任何计数器上——搜索看起来仍然是一次干净的穷举，<c>OptimalityProven</c> 也照样为真。
/// </para>
/// <para>
/// 所以夹具要能让"父层候选被顶掉"这件事在**读数**上现形：
/// 根层给 3 个候选（id 1/2/3，收益 100/200/300），子层给另外 3 个完全不同的候选（id 11/12/13，
/// 收益 10/20/30），并且交叉身份在对方那一层**非法**。手算（视界 4000、每层都通到视界）：
/// </para>
/// <list type="bullet">
/// <item><description>收益：三个父候选分别在 1000/2000/3000 落地，各自只有子层那条 30 分的续解，
/// 于是三条完整方案的分数是 130 / 230 / 330，最优 = <b>330</b>（<c>3 → 13</c>）。</description></item>
/// <item><description>节点数：根 1 + 三个子节点 3 + 九条完整路径的末端 9 = <b>13</b>。</description></item>
/// </list>
/// <para>
/// 缓冲被共用时两个读数都会变：根层读完第一条（id 1）后缓冲变成子层的 [11,12,13]，
/// 剩下两条在根层非法而被静默跳过，于是只有 1 + 1 + 3 = <b>5</b> 个节点、最优 <b>130</b>。
/// 所以这两条断言一起构成"父层候选活到了自己那一轮"的证据；
/// 只断言最优值会在某些夹具上与"恰好的巧合"无法区分，节点数把它钉死。
/// </para>
/// </summary>
public sealed class PlanOracleCandidateBufferTests
{
    /// <summary>
    /// **父层候选必须活到父层自己那一轮**：三个父候选全部被展开，最优是它们里最好的一条。
    /// </summary>
    [Fact]
    public void ParentCandidatesSurviveChildExpansion()
    {
        const long horizonMs = 4_000;
        var kernel = new LayeredCandidateKernel(horizonMs);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanOracle.Solve(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());

        // 三个父候选各带一条 30 分的续解：130 / 230 / 330，最优是最后一个（父 id 3 + 子 id 13）。
        Assert.Equal(330f, result.Reward.Score, 3);
        Assert.Equal(330f, result.Reward.CumulativeReward, 3);

        // 最优方案必须**从第三个父候选出发**：这正是"父层候选被顶掉"时会消失的那一条。
        Assert.Equal(2, result.Steps.Length);
        var steps = result.Steps.Span;
        Assert.True(steps[0].IsAction);
        Assert.Equal(3, steps[0].Action.ActionId);
        Assert.True(steps[1].IsAction);
        Assert.Equal(13, steps[1].Action.ActionId);

        // 节点数是"三条父分支都真的被走过"的独立读数：根 1 + 子节点 3 + 末端 9。
        // 共用缓冲的实现在这里只会数到 5（只走了父候选 id 1 的分支）。
        Assert.Equal(13, result.Statistics.ExpandedNodes);
        Assert.Equal(2, result.Statistics.MaxDepthReached);
        Assert.False(result.Statistics.BudgetReached);

        // 被静默跳过的分支不会进任何计数器，所以"最优性"曾经照样被证明——这几条把那个缺口一起钉住。
        Assert.False(result.OracleStatistics.CapReached);
        Assert.Equal(0, result.OracleStatistics.UnscoredTerminals);
        Assert.True(result.OptimalityProven);
        Assert.Equal(result.Reward.Score, result.OracleStatistics.RankedScore);
    }

    /// <summary>
    /// **按层分区不能变成"每层各自 new 一份"**：铺开一块按层分区的池子之后，
    /// 展开节点时**逐节点零分配**（池子只在"第一次走到新深度"时按 2 倍扩一次）。
    ///
    /// <para>
    /// 这条与 <see cref="ParentCandidatesSurviveChildExpansion"/> 是同一个修法的两条边：
    /// 前者钉正确性，这条钉代价。少了它，"每层 new 一份缓冲"也能让上一条绿，
    /// 而那是把热路径改成"每节点一次分配"——它不会让任何断言失败，只会让每决策分配门在 P5 才炸，
    /// 到时候没人会把账算到 oracle 头上。
    /// </para>
    /// <para>
    /// 度量口径与 <c>PlannerStatePurityTests</c> 一致：先跑一遍把池子扩到最终大小（扩容只在首次触深时发生），
    /// 再量第二遍——所以被量到的是**热路径**，不是"第一次见到这么深的题"。
    /// 同一道题展开 13 个节点、两层深度，任何逐节点分配都会立刻现形。
    /// </para>
    /// <para>
    /// 取多轮**最小值**：<see cref="GC.GetAllocatedBytesForCurrentThread"/> 量的是这条线程的账，
    /// xUnit 会在同一条线程上跑别的测试，那些分配与本类型无关。最小值而不是平均值，
    /// 是因为"混进来的噪声只会把读数抬高"——最小值是这条代码路径自己的成本的上界。
    /// </para>
    /// </summary>
    [Fact]
    public void NodeExpansionDoesNotAllocateAfterThePoolIsGrown()
    {
        const long horizonMs = 4_000;
        var kernel = new LayeredCandidateKernel(horizonMs);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 预热：确认这道题真的会展开节点（也把"池子扩容"这段一次性代价挪到测量之外）。
        var warmup = PlanOracle.Solve(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);
        Assert.Equal(13, warmup.Statistics.ExpandedNodes);

        var minimum = int.MaxValue;
        for (var round = 0; round < 8; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var result = PlanOracle.Solve(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);
            minimum = Math.Min(minimum, (int)(GC.GetAllocatedBytesForCurrentThread() - before));
            Assert.Equal(13, result.Statistics.ExpandedNodes);
        }

        Assert.True(
            minimum <= PerNodeAllocationCeiling,
            $"node expansion allocated at least {minimum} bytes per solve; "
            + $"the ceiling is {PerNodeAllocationCeiling} bytes (one pre-grown pool plus the result object), "
            + "so the candidate regions are no longer a single pre-grown block.");
    }

    // 一次 Solve 允许的分配：候选池（1 层起步 → 扩到 2 层 = 2 × 64 格 × 48 字节 ≈ 6 KB）+ 结果与统计对象。
    // 逐节点分配会是 13 × 64 格 ≈ 40 KB 的量级，远超这个上界。
    private const int PerNodeAllocationCeiling = 32 * 1024;

    /// <summary>
    /// 回归夹具：**根层与子层的候选域互不相同**，且交叉身份在对方那一层非法。
    ///
    /// <para>
    /// 时间只有两档（0 = 根层，1000 / 2000 / 3000 = 子层，视界 4000 = 末端），
    /// 于是"哪一层"完全由 <see cref="PlannerState.NowMs"/> 决定，手算不需要任何推理。
    /// 收益直接在转移上给出，不依赖任何机制细节；视界分与末端估值恒 0
    /// （这道题里视界末端确实没有未来，0 是精确读数而不是占位）。
    /// </para>
    /// </summary>
    private sealed class LayeredCandidateKernel : IPlanningKernel
    {
        // 根层的三个候选。
        private static readonly int[] RootActions = [1, 2, 3];
        // 子层的三个候选：与根层不重叠，正是"被顶掉就会在父层非法"的那一组。
        private static readonly int[] ChildActions = [11, 12, 13];

        private readonly long _horizonMs;

        public LayeredCandidateKernel(long horizonMs) => _horizonMs = horizonMs;

        /// <summary>起点：t=0、GCD 就绪、战斗按视界结束。</summary>
        public PlannerState CreateStart()
        {
            var state = default(PlannerState);
            state.NowMs = 0;
            state.GcdRemainingMs = 0;
            state.GcdDurationMs = 2_500;
            state.Hp = 100_000;
            state.MaxHp = 100_000;
            state.CombatEndMs = _horizonMs;
            state.Versions = PlanStateVersions.Initial;
            return state;
        }

        /// <inheritdoc />
        public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
        {
            var layer = LayerOf(state.NowMs);
            if (Array.IndexOf(layer == 0 ? RootActions : ChildActions, action.ActionId) < 0)
            {
                reason = "not a candidate of this layer";
                return false;
            }

            reason = null;
            return true;
        }

        /// <inheritdoc />
        public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
        {
            var ids = LayerOf(state.NowMs) == 0 ? RootActions : ChildActions;
            var count = 0;
            for (var index = 0; index < ids.Length; index++)
            {
                if (count >= destination.Length)
                {
                    truncated = true;
                    return count;
                }

                destination[count++] = PlanAction.Of(ids[index], PlanActionKind.Gcd, PlanTarget.Self);
            }

            truncated = false;
            return count;
        }

        /// <inheritdoc />
        public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
        {
            nextState = state;
            effectiveAtMs = state.NowMs;

            if (action.IsWait || !IsLegal(state, action, out _))
                return false;

            nextState.AdvanceTo(ArrivalOf(action.ActionId));
            effectiveAtMs = nextState.NowMs;
            return true;
        }

        /// <inheritdoc />
        public float RewardOfTransition(in PlannerState before, in PlanAction action, in PlannerState after, long fromMs, long toMs) =>
            action.IsWait ? 0f : RewardOf(action.ActionId);

        /// <inheritdoc />
        public float HorizonScore(in PlannerState state, long horizonMs) => 0f;

        /// <inheritdoc />
        public bool IsTerminal(in PlannerState state, long horizonMs) => state.NowMs >= horizonMs;

        /// <inheritdoc />
        public bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs)
        {
            // 这道题不需要推进边：每个候选都真的把时间推到终点，于是"没有候选"就是死路。
            nextState = state;
            atMs = default;
            return false;
        }

        /// <inheritdoc />
        public float EstimateTerminalValue(in PlannerState state, long horizonMs) => 0f;

        /// <inheritdoc />
        public float EstimateReturnToGo(in PlannerState state, long horizonMs) => float.NaN;

        // 层号：0 = 根层（t=0），其余一律算子层。根层的三个父候选落在 1000/2000/3000。
        private static int LayerOf(long nowMs) => nowMs == 0 ? 0 : 1;

        // 每个候选落到的时刻。
        private static long ArrivalOf(int actionId) => actionId switch
        {
            1 => 1_000,
            2 => 2_000,
            3 => 3_000,
            _ => 4_000
        };

        // 每个候选的即时收益（子层只有 10/20/30，所以最优必然走"收益最高的父候选"）。
        private static float RewardOf(int actionId) => actionId switch
        {
            1 => 100f,
            2 => 200f,
            3 => 300f,
            11 => 10f,
            12 => 20f,
            _ => 30f
        };
    }
}
