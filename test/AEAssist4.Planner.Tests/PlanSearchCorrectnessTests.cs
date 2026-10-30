using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **搜索的四类口径反例**（计划 §6.1 的五条缺陷，逐条一条测试）。
///
/// <para>
/// 这组测试用的内核不是玩具机制，而是一个**可以逐项注入缺陷形状**的脚本内核
/// （<see cref="ScriptedKernel"/>）：它让"推进这一段有没有被动收益"、"动作能不能 Apply
/// 但非法"、"候选域有没有被截断"、"收益读不读得出"各自成为一个开关。
/// 用 <c>ToyKernel</c> 写不出这些反例——它上面几处缺陷恰好互相抵消
/// （推进不产生收益 ⇒ 推进边漏掉被动也看不出来），所以它在旧实现下全绿。
/// </para>
/// <para>
/// 每个缺陷的判据都写成**手算的数值**或**可复核的等式**，不写成"看起来变了"：
/// 例如推进边的被动收益断言的是 <c>Score == 4000</c>（1000 + 3000 两段手算），
/// 而不是"Score 大于零"。
/// </para>
/// </summary>
public sealed class PlanSearchCorrectnessTests
{
    private const long Unknown = PlannerClock.UnknownMs;

    /// <summary>
    /// **推进边必须结算它跨过的那段区间里的被动收益。**
    ///
    /// <para>
    /// 夹具刻意做成"只有推进边能拿到收益"，否则播种下潜会替它把分拿到，这条断言就没有分辨力
    /// （第一版正是这样：下潜先做动作再推进，分数照样对，于是把缺陷改回去也能通过）：
    /// </para>
    /// <list type="bullet">
    /// <item><description>动作 1 推进 1000ms、自身收益 <b>0</b>、把 <c>Mp</c> 置 1，
    /// 但**只在 <c>Mp == 0</c> 时合法**；</description></item>
    /// <item><description>常态被动 0/ms，<c>Mp != 0</c> 时 3/ms；</description></item>
    /// <item><description>事件步长 1000ms、视界 3000ms、不给等待候选。</description></item>
    /// </list>
    /// <para>
    /// 手算：唯一的正收益路径是「动作 1（t 0→1000，<c>Mp</c> 变 1，收益 0）→ 两次推进
    /// （各 1000ms × 3）」，合计 <c>6000</c>。动作 1 用掉以后就非法，所以后两段**只能**由推进边产生。
    /// 播种下潜拿不到它（动作 1 的即时收益是 0，下潜只做正收益动作），于是分数只能来自推进边：
    /// 旧实现把 <c>node.Accumulated</c> 原样传下去，那两段各得 0，最终交出的仍是 0 分的方案。
    /// </para>
    /// </summary>
    [Fact]
    public void TheAdvanceEdgeCarriesThePassiveRewardItCrosses()
    {
        var kernel = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 1_000, Reward: 0f)
                {
                    SetsMp = true,
                    RequiresMpZero = true
                }
            ],
            horizonMs: 3_000,
            eventStepMs: 1_000)
        {
            OfferWaits = false,
            PassivePerMs = 0f,
            PassivePerMsWhenMp = 3f
        };
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 3_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 8, ZeroValue, buffer);

        Assert.True(result.HasPlan);
        Assert.Equal(6_000f, result.Score);

        // 交出的轨迹必须真的是"先动作 1、再推进"。
        Assert.Equal(1, FirstAction(result.Steps)!.Value.ActionId);

        // 并且它必须能被独立重放复现——搜索报的分与重放算的分是同一个数。
        Assert.True(PlanIndependentReplay.TryReplay(kernel, start, result.Steps, start.NowMs + 3_000, out var replay));
        Assert.Equal(result.Score, replay.Score);
    }

    /// <summary>
    /// **只有等待才能拿到的那段收益，必须靠"等待"这个一等动作拿到。**
    ///
    /// <para>
    /// 计划 §6.1 点名的第一道手算题：收益不在动作上、也不在被动里，而在"等到某个时刻之后"。
    /// 夹具里动作 1 与动作 2 自身收益都是 0、都把 <c>Mp</c> 置 1；区别只在推进多少：
    /// 动作 1 只推进 500ms，动作 2 推进 2000ms。之后 <c>Mp != 0</c> 的被动是 3/ms。
    /// </para>
    /// <list type="bullet">
    /// <item><description>动作 1 之后还剩 2500ms（视界 3000）⇒ <c>500 × 0 + 2500 × 3 = 7500</c>；</description></item>
    /// <item><description>动作 2 之后只剩 1000ms ⇒ <c>0 + 1000 × 3 = 3000</c>。</description></item>
    /// </list>
    /// <para>
    /// 手算最优是动作 1（7500）。这条题的意义在于：偏心的"短动作"要靠**后续推进**才能兑现收益，
    /// 所以推进边一旦漏掉被动，动作 1 就只剩 0 分而动作 2 也只剩 0 分——两条同分，答案变成任意的。
    /// 断言 7500 同时钉住推进边的被动与"等待/推进也是可比较的收益来源"。
    /// </para>
    /// </summary>
    [Fact]
    public void RewardThatOnlyWaitingCanReachIsStillFound()
    {
        var kernel = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 500, Reward: 0f) { SetsMp = true },
                new ScriptedKernel.Spec(2, 2_000, Reward: 0f) { SetsMp = true }
            ],
            horizonMs: 3_000,
            eventStepMs: 500)
        {
            OfferWaits = false,
            PassivePerMs = 0f,
            PassivePerMsWhenMp = 3f
        };
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 3_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 12, ZeroValue, buffer);

        Assert.True(result.HasPlan);
        Assert.Equal(7_500f, result.Score);
        Assert.Equal(1, FirstAction(result.Steps)!.Value.ActionId);

        Assert.True(PlanIndependentReplay.TryReplay(kernel, start, result.Steps, start.NowMs + 3_000, out var replay));
        Assert.Equal(result.Score, replay.Score);
    }

    /// <summary>
    /// **`Apply` 说行不等于合法：展开前必须独立过 `IsLegal`。**
    ///
    /// <para>
    /// 夹具里动作 1 对 <see cref="IPlanningKernel.IsLegal"/> 永远说不合法、却对其
    /// <see cref="IPlanningKernel.Apply"/> 返回 true，而且收益是 10000；动作 2 合法、收益 100。
    /// 手算的最优只能是动作 2。
    /// </para>
    /// <para>
    /// 旧实现只看 <c>Apply</c>，于是会把动作 1 展开成一条 10000 分的"方案"——
    /// 而重放器第一步就拒绝它（重放先查 <c>IsLegal</c>）。断言"方案里没有动作 1 且分数是 100"
    /// 同时钉住两件事：搜索域与重放域一致、非法分支不进 incumbent。
    /// </para>
    /// </summary>
    [Fact]
    public void AnActionThatApplyAcceptsIsNotExpandedUnlessItIsLegal()
    {
        var kernel = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 2_000, Reward: 10_000f) { Legal = false },
                new ScriptedKernel.Spec(2, 2_000, Reward: 100f)
            ],
            horizonMs: 2_000,
            eventStepMs: 1_000)
        {
            OfferWaits = false
        };
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 2_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 4, ZeroValue, buffer);

        Assert.True(result.HasPlan);
        Assert.Equal(100f, result.Score);
        Assert.All(result.Steps, step => Assert.NotEqual(1, step.IsAdvance ? 0 : step.Action.ActionId));

        // 交出的轨迹必须能被独立重放（重放先过 IsLegal ⇒ 非法动作进不了重放）。
        Assert.True(PlanIndependentReplay.TryReplay(kernel, start, result.Steps, start.NowMs + 2_000, out _));
    }

    /// <summary>
    /// **两条轨迹累计相同、但一条把资源留到视界之后：比较必须看见后者。**
    ///
    /// <para>
    /// 夹具：动作 1 与动作 2 都推进到视界、自身收益都是 0；只有动作 2 会把 <c>Mp</c> 置 1，
    /// 而注入的估值函数在 <c>Mp != 0</c> 时给 50。手算：动作 2 的比较分是 50，动作 1 是 0。
    /// </para>
    /// <para>
    /// 旧实现到视界只拿裸 <c>Accumulated</c> 比（两者都是 0），于是"哪条先被弹出"决定结果；
    /// 断言"方案第一步是动作 2"就要求叶值真的进了比较。
    /// 同时断言分配关系：<c>Score</c>（ledger 数）是 0，<c>EstimatedTotal</c>（比较分）是 50，
    /// 两者分开存——把估值混进 <c>Score</c> 会让"重放自己的轨迹"从此对不上分。
    /// </para>
    /// </summary>
    [Fact]
    public void TheLeafValueEntersTheComparisonWithoutContaminatingTheLedgerScore()
    {
        var kernel = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 2_000, Reward: 0f),
                new ScriptedKernel.Spec(2, 2_000, Reward: 0f) { SetsMp = true }
            ],
            horizonMs: 2_000,
            eventStepMs: 1_000)
        {
            OfferWaits = false
        };
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 2_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 4, TailValue, buffer);

        Assert.True(result.HasPlan);

        // **必须从方案里挑出第一个动作步再断言**，不能直接读 `Steps[0].Action`：
        // 缺陷版本交出的是一条"直接推进到视界"的轨迹（首步是推进步），读它只会得到
        // 一个 `InvalidOperationException`——那说明的是"读错了步骤种类"，而不是
        // "哪条轨迹更优"，失败的形状会和要钉的性质无关。
        var first = FirstAction(result.Steps);
        Assert.True(first.HasValue, "the plan must contain at least one action step");
        Assert.Equal(2, first.Value.ActionId);

        Assert.Equal(0f, result.Score);
        Assert.Equal(50f, result.EstimatedTotal);
        Assert.True(result.ComparisonUsedEstimate);
    }

    /// <summary>方案里第一个动作步；全是推进步时返回 <c>null</c>。</summary>
    private static PlanAction? FirstAction(PlanStep[] steps)
    {
        foreach (var step in steps)
        {
            if (step.IsAction)
                return step.Action;
        }

        return null;
    }

    /// <summary>
    /// **同一时刻的事件只结算一次。**
    ///
    /// <para>
    /// 夹具里主动作与推进都落在同一个时刻（动作 1 推进 2000ms、事件步长 1000ms，
    /// 于是动作之后再推进两次会先后落在 1000 与 2000）。若推进在"已经到过的时刻"上再计一次被动，
    /// 分数就会随"走了几步"虚增而与重放对不上。
    /// </para>
    /// <para>
    /// 判据不是"分数等于某个数"，而是**搜索报的分与重放同一条轨迹算出的分逐位相等**：
    /// 重放只按轨迹里记的落地时刻结算，重复计时会在两边拉开差。这条同时覆盖契约要求的
    /// "同刻事件恰好一次"。
    /// </para>
    /// </summary>
    [Fact]
    public void EventsAtTheSameInstantAreSettledExactlyOnce()
    {
        var kernel = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 2_000, Reward: 0f) { SetsMp = true }
            ],
            horizonMs: 4_000,
            eventStepMs: 1_000)
        {
            OfferWaits = false,
            PassivePerMs = 1f,
            PassivePerMsWhenMp = 1f
        };
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 4_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 8, ZeroValue, buffer);

        Assert.True(result.HasPlan);

        // 整段 4000ms 的被动是 4000（1/ms，全程同价）。**多算一次就大于它。**
        Assert.Equal(4_000f, result.Score);

        // 搜索与重放必须逐位一致——重复结算会在两边拉开差。
        Assert.True(PlanIndependentReplay.TryReplay(kernel, start, result.Steps, start.NowMs + 4_000, out var replay));
        Assert.Equal(result.Score, replay.Score);
    }

    /// <summary>
    /// **候选域被截断 ⇒ 停因是 `Capacity`、结论不成立。**
    ///
    /// <para>
    /// 内核自报 <c>truncated = true</c>（"我给出的域比缓冲区大"）。此时即使搜出一条方案，
    /// 那条也只是"我看得见的部分里最好的"。旧实现把 <c>out _</c> 丢掉，于是这种情况
    /// 与"域正好这么大"在搜索结果上完全同形，前沿空了还会被报成 <c>Exhausted</c>。
    /// </para>
    /// </summary>
    [Fact]
    public void ATuncatedCandidateDomainIsReportedAsCapacityNotAsExhaustion()
    {
        var kernel = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 2_000, Reward: 10f)
            ],
            horizonMs: 2_000,
            eventStepMs: 2_000)
        {
            OfferWaits = false,
            TruncateDomain = true
        };
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 2_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 3, ZeroValue, buffer);

        Assert.True((result.TruncatedDimensions & PlanSearchTruncation.Candidates) != 0);
        Assert.Equal(PlanSearchStopReason.Capacity, result.StopReason);
        Assert.False(result.IsComplete);

        // 域没收全 ⇒ 既不能说可行也不能说不可行。
        Assert.Equal(PlanFeasibility.Unknown, result.Feasibility);
    }

    /// <summary>
    /// **步子到顶 ⇒ 停因是 `Depth`，不是"域穷尽"。**
    ///
    /// <para>
    /// 视界 10000ms、事件步长 1000ms、深度上限 2：任何一条轨迹都走不到视界，
    /// 于是"前沿空了"只说明"我砍掉了更深的节点"。旧实现静默 continue 之后无条件报
    /// <c>Exhausted</c>，把"我没搜完"讲成"搜完了"。
    /// </para>
    /// </summary>
    [Fact]
    public void HittingTheDepthLimitIsNotReportedAsExhaustion()
    {
        var kernel = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 1_000, Reward: 1f)
            ],
            horizonMs: 10_000,
            eventStepMs: 1_000)
        {
            OfferWaits = false
        };
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 10_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 2, ZeroValue, buffer);

        Assert.True((result.TruncatedDimensions & PlanSearchTruncation.Depth) != 0);
        Assert.Equal(PlanSearchStopReason.Depth, result.StopReason);
        Assert.False(result.IsComplete);
    }

    /// <summary>
    /// **收益读不出 ⇒ 停因是 `InformationGap`（要靠补事实解决，不是加预算）。**
    ///
    /// <para>
    /// 动作边读不出收益（<c>NaN</c>）而推进边读得出。那条动作**不该**被当成"收益是 0"展开，
    /// 也不该让整次搜索自称穷尽。断言两件事：截断位含 <c>Information</c>；
    /// 即便交出了一条方案，可行性的三态仍是 <c>Unknown</c>（因为域没收全）。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnreadableRewardEndsAsInformationGapAndKeepsFeasibilityUnknown()
    {
        var kernel = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 1_000, Reward: 10f) { Unreadable = true }
            ],
            horizonMs: 2_000,
            eventStepMs: 1_000)
        {
            OfferWaits = false
        };
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 2_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 4, ZeroValue, buffer);

        Assert.True((result.TruncatedDimensions & PlanSearchTruncation.Information) != 0);
        Assert.Equal(PlanSearchStopReason.InformationGap, result.StopReason);
        Assert.Equal(PlanFeasibility.Unknown, result.Feasibility);
    }

    /// <summary>
    /// **"域收全但一条轨迹都没有"才是已证明不可行；域没收全时只能说不知道。**
    ///
    /// <para>
    /// 两个夹具只差一个开关 <c>TruncateDomain</c>，其余完全相同：都没有合法动作、
    /// 也没有可推进的事件。第一个报 <c>ProvenInfeasible</c>（且是完整结论），
    /// 第二个报 <c>Unknown</c>——**这就是"预算耗尽但没找到"不许冒充"不可行"的那条契约**。
    /// </para>
    /// </summary>
    [Fact]
    public void InfeasibilityIsOnlyProvenWhenTheDomainIsComplete()
    {
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var closed = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 1_000, Reward: 1f) { Legal = false }
            ],
            horizonMs: 1_000,
            eventStepMs: 1_000)
        {
            OfferWaits = false,
            AdvanceEnabled = false
        };
        var closedStart = closed.CreateStart();
        var proven = PlanDeadlineSearch.Run(
            closed, closedStart, closedStart.NowMs + 1_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 3, ZeroValue, buffer);

        Assert.False(proven.HasPlan);
        Assert.Equal(PlanFeasibility.ProvenInfeasible, proven.Feasibility);
        Assert.True(proven.IsComplete);

        var truncated = new ScriptedKernel(
            [
                new ScriptedKernel.Spec(1, 1_000, Reward: 1f) { Legal = false }
            ],
            horizonMs: 1_000,
            eventStepMs: 1_000)
        {
            OfferWaits = false,
            AdvanceEnabled = false,
            TruncateDomain = true
        };
        var truncatedStart = truncated.CreateStart();
        var unknown = PlanDeadlineSearch.Run(
            truncated, truncatedStart, truncatedStart.NowMs + 1_000,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 3, ZeroValue, buffer);

        Assert.False(unknown.HasPlan);
        Assert.Equal(PlanFeasibility.Unknown, unknown.Feasibility);
        Assert.False(unknown.IsComplete);

        // 两边的"域是否收全"必须真的不同，否则上面那条对照只是名字不同。
        Assert.NotEqual(proven.DomainComplete, unknown.DomainComplete);
    }

    /// <summary>恒零估值：等价于盲搜。</summary>
    private static float ZeroValue(PlannerState _, long __) => 0f;

    /// <summary>只在 <c>Mp</c> 非零时给 50：用来区分"资源留到视界之后"的两条轨迹。</summary>
    private static float TailValue(PlannerState state, long _) => state.Mp != 0 ? 50f : 0f;

    /// <summary>
    /// **可逐项注入缺陷形状的脚本内核**：每个开关对应计划 §6.1 里的一条缺陷。
    ///
    /// <para>
    /// 它刻意不做任何机制建模——没有 GCD、没有复唱、没有状态。要测的是搜索的口径，
    /// 所以机制的复杂度只会让"这个数为什么是它"变得不可手算。
    /// </para>
    /// </summary>
    private sealed class ScriptedKernel : IPlanningKernel
    {
        /// <summary>一个动作：推进多少、给多少收益、合不合法、读不读得出。</summary>
        /// <param name="ActionId">动作 id（正数）。</param>
        /// <param name="AdvanceMs">应用它时推进多少毫秒（必须为正，否则是自环）。</param>
        /// <param name="Reward">它自身的收益。</param>
        public sealed record Spec(int ActionId, long AdvanceMs, float Reward)
        {
            /// <summary>是否合法；<c>false</c> 时 <see cref="Apply"/> **仍然**会成功（模拟更宽松的 Apply）。</summary>
            public bool Legal { get; init; } = true;

            /// <summary>应用后把 <c>Mp</c> 置 1（用来造"资源留到视界之后"的两条轨迹）。</summary>
            public bool SetsMp { get; init; }

            /// <summary>只在 <c>Mp == 0</c> 时合法：用来把收益逼到"动作之后的那几段推进"上。</summary>
            public bool RequiresMpZero { get; init; }

            /// <summary>收益读不出（<c>NaN</c>）。</summary>
            public bool Unreadable { get; init; }
        }

        private readonly Spec[] _specs;
        private readonly long _horizonMs;
        private readonly long _eventStepMs;

        public ScriptedKernel(Spec[] specs, long horizonMs, long eventStepMs)
        {
            ArgumentNullException.ThrowIfNull(specs);
            if (specs.Length == 0)
                throw new ArgumentException("at least one action", nameof(specs));
            if (horizonMs <= 0)
                throw new ArgumentOutOfRangeException(nameof(horizonMs));
            if (eventStepMs <= 0)
                throw new ArgumentOutOfRangeException(nameof(eventStepMs));

            foreach (var spec in specs)
            {
                if (spec.AdvanceMs <= 0)
                {
                    throw new ArgumentException(
                        $"action {spec.ActionId} would advance {spec.AdvanceMs} ms; a zero-advance action is a self-loop",
                        nameof(specs));
                }
            }

            _specs = specs;
            _horizonMs = horizonMs;
            _eventStepMs = eventStepMs;
        }

        /// <summary>是否给出等待候选（默认给）。<c>false</c> 时只能靠动作与推进步走时间。</summary>
        public bool OfferWaits { get; init; } = true;

        /// <summary>被动收益：每毫秒多少。</summary>
        public float PassivePerMs { get; init; }

        /// <summary><c>Mp != 0</c> 时的被动收益（每毫秒）；0 表示与常态相同。</summary>
        public float PassivePerMsWhenMp { get; init; }

        /// <summary>候选域自报截断。</summary>
        public bool TruncateDomain { get; init; }

        /// <summary>是否允许推进事件（<c>false</c> 时只能靠动作走时间）。</summary>
        public bool AdvanceEnabled { get; init; } = true;

        /// <summary>起点：时间 0、<c>Mp = 0</c>、战斗终点**未知**（于是打分窗口会截断 ⇒ 分数是下界）。</summary>
        public PlannerState CreateStart()
        {
            var state = default(PlannerState);
            state.NowMs = 0;
            state.GcdDurationMs = 2_500;
            state.GcdRemainingMs = 0;
            state.Hp = 100_000;
            state.MaxHp = 100_000;
            state.Mp = 0;
            state.CombatEndMs = Unknown;
            state.Versions = PlanStateVersions.Initial;
            return state;
        }

        public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
        {
            if (action.IsWait)
            {
                var legal = action.WaitUntilMs > state.NowMs && action.WaitUntilMs <= _horizonMs;
                reason = legal ? null : "wait must move forward and stay inside the horizon";
                return legal;
            }

            var spec = Find(action.ActionId);
            if (spec is null)
            {
                reason = "unknown action";
                return false;
            }

            reason = spec.Legal ? null : "the action is not legal here";
            if (spec.RequiresMpZero && state.Mp != 0)
            {
                reason = "only legal while mp is zero";
                return false;
            }

            return spec.Legal;
        }

        public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
        {
            truncated = TruncateDomain;

            if (destination.IsEmpty)
                return 0;

            var count = 0;
            foreach (var spec in _specs)
            {
                if (count >= destination.Length)
                {
                    truncated = true;
                    return count;
                }

                destination[count++] = PlanAction.Of(spec.ActionId, PlanActionKind.Gcd, PlanTarget.Self);
            }

            if (OfferWaits && count < destination.Length)
            {
                var until = Math.Min(state.NowMs + _eventStepMs, _horizonMs);
                if (until > state.NowMs)
                    destination[count++] = PlanAction.Wait(until);
            }

            return count;
        }

        public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
        {
            nextState = state;
            effectiveAtMs = state.NowMs;

            if (action.IsWait)
            {
                nextState.AdvanceTo(action.WaitUntilMs);
                return true;
            }

            // **故意不复查合法性与 GCD**：这正是真实内核的行为形状——
            // `Apply` 比 `IsLegal` 宽松，所以"能 Apply"不能当成"合法"的证据。
            var spec = Find(action.ActionId);
            if (spec is null)
                return false;

            // **把落地时刻夹在本内核的视界内。** 不夹的话一个动作可以越过视界落地，
            // 而它跨过的那段区间已经超出打分窗口，于是"动作收益 + 之后的推进收益"会
            // 重复计算同一段时间。夹住之后每个动作的贡献区间必然落在窗口内，
            // 与重放的分才可能逐位相等。
            var target = Math.Min(state.NowMs + spec.AdvanceMs, _horizonMs);
            if (PlannerClock.IsKnown(state.CombatEndMs) && target > state.CombatEndMs)
                target = state.CombatEndMs;

            nextState.AdvanceTo(target);
            if (spec.SetsMp)
                nextState.Mp = 1;

            // **生效时刻 = 落地时刻**，于是这一发自己占掉的那 1000ms 里的被动收益
            // 会由 `RewardOfTransition(before, action, after, NowMs, effectiveAtMs)` 结算。
            // 若把它写成提交时刻，动作占掉的那段区间就既不进动作收益、也不进推进边——
            // 两边都不算，静默丢失。真实内核的读条/动画锁形状正是"生效在落地那一刻"。
            effectiveAtMs = target;
            return true;
        }

        public float RewardOfTransition(
            in PlannerState before,
            in PlanAction action,
            in PlannerState after,
            long fromMs,
            long toMs)
        {
            if (action.HasAction)
            {
                var spec = Find(action.ActionId);
                if (spec is null)
                    return 0f;
                if (spec.Unreadable)
                    return float.NaN;
            }

            var perMs = before.Mp != 0 && PassivePerMsWhenMp != 0f ? PassivePerMsWhenMp : PassivePerMs;
            var passive = perMs * (toMs - fromMs);
            return passive + (action.HasAction ? Find(action.ActionId)!.Reward : 0f);
        }

        public float HorizonScore(in PlannerState state, long horizonMs) => 0f;

        public bool IsTerminal(in PlannerState state, long horizonMs) => state.NowMs >= horizonMs;

        public bool AdvanceToNextEvent(
            in PlannerState state,
            long horizonMs,
            out PlannerState nextState,
            out PlanEventKey atMs)
        {
            if (!AdvanceEnabled || state.NowMs >= _horizonMs)
            {
                nextState = state;
                atMs = default;
                return false;
            }

            var next = Math.Min(state.NowMs + _eventStepMs, _horizonMs);
            nextState = state;
            nextState.AdvanceTo(next);
            atMs = PlanEventOrder.Key(next, PlanEventKind.WaitBoundary);
            return true;
        }

        public float EstimateTerminalValue(in PlannerState state, long horizonMs) => 0f;

        public float EstimateReturnToGo(in PlannerState state, long horizonMs) => float.NaN;

        private Spec? Find(int actionId)
        {
            foreach (var spec in _specs)
            {
                if (spec.ActionId == actionId)
                    return spec;
            }

            return null;
        }
    }
}
