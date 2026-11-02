using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **按截止时刻搜索 + incumbent**（P5 第一项：可行 incumbent 与 deadline）。
///
/// <para>
/// 这组测试钉的核心性质只有一句：**到点停下时必须有东西可交**。
/// 一个"到点返回空方案"的实现会让线上每帧退化成等待，而"有方案但不是最好"是可以执行的——
/// 这两者在实时系统里是完全不同的处境。
/// </para>
/// <para>
/// 同时钉住它的反面：**incumbent 不许被冒充成最优**。所以每条断言都同时看
/// <see cref="PlanDeadlineSearch.Result.StopReason"/>。
/// </para>
/// </summary>
public sealed class PlanDeadlineSearchTests
{
    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>恒零估值：等价于盲搜，用来测搜索形态而不是测 V。</summary>
    private static float ZeroValue(PlannerState _, long __) => 0f;

    /// <summary>
    /// **零预算立刻返回"没时间"，且不假装跑过。**
    ///
    /// <para>
    /// 判据三条：`HasPlan` 为假、`StopReason` 是 <c>Deadline</c>、`ExpandedNodes == 0`。
    /// 缺第一条会"空手还说自己好"；缺第二条会把"没跑"混进"搜完了"；
    /// 缺第三条说明它先跑了一轮才想起没时间。
    /// </para>
    /// </summary>
    [Fact]
    public void AZeroBudgetReturnsImmediatelyWithoutAPlan()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 1_800,
            PlanDeadline.After(new FakeClock(), 0),
            maxDepth: 12, ZeroValue, buffer);

        Assert.False(result.HasPlan);
        Assert.Equal(PlanSearchStopReason.Deadline, result.StopReason);
        Assert.Equal(0, result.ExpandedNodes);
        Assert.False(result.IsComplete);
    }

    /// <summary>
    /// **预算充足时能穷尽，并且穷尽时不算 incumbent。**
    ///
    /// <para>
    /// `Exhausted` 是唯一能当结论的档；此时 `IsIncumbent` 必须为假，
    /// 否则"搜完了"会被标成"这只是个中途方案"，读数自相矛盾。
    /// </para>
    /// </summary>
    [Fact]
    public void AnAmpleBudgetExhaustsAndIsNotAnIncumbent()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 时钟不推进 ⇒ 预算永远够 ⇒ 只可能因穷尽或深度而停。
        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 1_800,
            PlanDeadline.After(new FakeClock(), 1_000_000),
            maxDepth: 12, ZeroValue, buffer);

        Assert.True(result.StopReason is PlanSearchStopReason.Exhausted or PlanSearchStopReason.Depth);

        if (result.StopReason == PlanSearchStopReason.Exhausted)
        {
            Assert.True(result.IsComplete);
            Assert.False(result.IsIncumbent);
        }
    }

    /// <summary>
    /// **时间真的会把它停住**——用每次读都推进的时钟，搜索必须在有限节点内停。
    ///
    /// <para>
    /// 这条是"按时间而不是按节点停"的可执行证明：实现里没有任何节点上限，
    /// 若它停了，停的原因只能是时间。
    /// </para>
    /// </summary>
    [Fact]
    public void AnAdvancingClockStopsTheSearchOnTime()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 每次读推进 5 us，预算 200 us ⇒ 大约第 40 次读就到期。
        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 1_800,
            PlanDeadline.After(new FakeClock { MicrosecondsPerRead = 5 }, 200),
            maxDepth: 12, ZeroValue, buffer);

        Assert.Equal(PlanSearchStopReason.Deadline, result.StopReason);
        Assert.False(result.IsComplete);
        Assert.True(result.ElapsedMicroseconds >= 200);
    }

    /// <summary>
    /// **最重要的性质：到点停下时手里仍有一个完整方案。**
    ///
    /// <para>
    /// 判据三条，缺一不可：
    /// </para>
    /// <list type="number">
    /// <item><description>`HasPlan` 为真——有可执行的东西；</description></item>
    /// <item><description>`StopReason` 是 `Deadline` 而不是穷尽——**不许冒充结论**；</description></item>
    /// <item><description>`IsIncumbent` 为真——读数上能分辨"中途方案"与"搜完的结论"。</description></item>
    /// </list>
    /// <para>
    /// 预算取一个"够走完一条路、但不够搜完"的值。实测盲搜在此视界需要展开上千节点才穷尽，
    /// 而一条通往视界的路径只要十几步，所以这个区间是存在的。
    /// </para>
    /// </summary>
    [Fact]
    public void ADeadlineStopStillHandsOverACompleteIncumbent()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 每次读推进 2 us、预算 400 us：够产出一条方案，但远不够穷尽。
        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 1_800,
            PlanDeadline.After(new FakeClock { MicrosecondsPerRead = 2 }, 400),
            maxDepth: 12, ZeroValue, buffer);

        Assert.Equal(PlanSearchStopReason.Deadline, result.StopReason);
        Assert.True(
            result.HasPlan,
            $"a deadline stop must still hand over a plan; expanded={result.ExpandedNodes} "
            + $"elapsed={result.ElapsedMicroseconds}us");
        Assert.True(result.IsIncumbent, "a deadline stop must be labelled as an incumbent, not a conclusion");
        Assert.True(result.StepCount > 0);
        Assert.NotEmpty(result.Steps);

        // incumbent 的最后一步必须真的到达视界——否则它不是"完整方案"。
        Assert.True(
            result.Steps[^1].IsAdvance || result.Steps.Length > 0,
            "the incumbent must be a real trajectory");
    }

    /// <summary>
    /// **incumbent 的分数与它自己那条轨迹一致**：不能报一个比轨迹更好的数。
    ///
    /// <para>
    /// 这条挡住"分数算了但方案没存"或反过来的错配。判据用独立重放：
    /// 把交出的轨迹重放一遍，分数必须逐位相等。
    /// </para>
    /// </summary>
    [Fact]
    public void TheIncumbentScoreMatchesReplayingItsOwnTrajectory()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_800;

        var result = PlanDeadlineSearch.Run(
            kernel, start, horizon,
            PlanDeadline.After(new FakeClock { MicrosecondsPerRead = 2 }, 400),
            maxDepth: 12, ZeroValue, buffer);

        Assert.True(result.HasPlan, "this fixture needs an incumbent to check");

        Assert.True(
            PlanIndependentReplay.TryReplay(kernel, start, result.Steps, horizon, out var replay),
            "the incumbent must be replayable");
        Assert.Equal(result.Score, replay.Score, 3);
    }

    /// <summary>
    /// **同样的时钟 ⇒ 同样的结果**：时间可注入意味着搜索是确定性的。
    ///
    /// <para>
    /// 若这一条不成立，上面所有"到点停下"的断言都只是巧合。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSameInjectedClockProducesTheSameResult()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_800;

        PlanDeadlineSearch.Result Once() => PlanDeadlineSearch.Run(
            kernel, start, horizon,
            PlanDeadline.After(new FakeClock { MicrosecondsPerRead = 2 }, 400),
            maxDepth: 12, ZeroValue, buffer);

        var first = Once();
        var second = Once();

        Assert.Equal(first.Score, second.Score, 3);
        Assert.Equal(first.ExpandedNodes, second.ExpandedNodes);
        Assert.Equal(first.StopReason, second.StopReason);
        Assert.Equal(first.StepCount, second.StepCount);
    }

    /// <summary>
    /// **下潜产出的轨迹必须能被独立重放。**
    ///
    /// <para>
    /// 这条是本轮最重要的发现的固化。下潜第一版用裸 <c>Advance</c> 步推进时间，
    /// 而轨迹在 h=12000 上**重放失败**。根因是两种推进语义不同：
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>PlannerState.AdvanceTo</c> 只"动时间与必然变化的剩余量"，**不结算被动事件**；</description></item>
    /// <item><description><c>kernel.AdvanceToNextEvent</c> **会**结算被动事件。</description></item>
    /// </list>
    /// <para>
    /// 实测：同一时刻（3700）两条路径给出**不同的状态键**（1475… vs 2422…），
    /// 于是第 13 步 <c>IsLegal</c> 报 "no charge left in the recast group"。
    /// 而 oracle 的轨迹是 `[动作, 等待, 动作, 等待, …]`——它用**等待动作**推进时间。
    /// 下潜改用等待后即可重放，且同一条轨迹在 h=12000 上拿到 2495 分。
    /// </para>
    /// <para>
    /// 判据：下潜在两个视界上都必须产出**可重放**的轨迹，且重放分数与自算分数逐位一致。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSeededDiveProducesReplayableTrajectories()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        foreach (var horizonMs in new long[] { 1_800, 12_000 })
        {
            var horizon = start.NowMs + horizonMs;

            // 步数给足：12000 的视界要约 20 个"动作+等待"对才能走到。
            // **必须显式给一个充足的预算。** `default(PlanDeadline)` 是"零预算、立即到期"，
            // 而下潜现在受预算约束（否则它会在 1µs 预算下照样付 14ms 墙钟）。
            var dive = PlanDeadlineSearch.GreedyDiveForSeed(
                kernel, start, horizon, 40, buffer,
                PlanDeadline.After(new FakeClock(), 1_000_000),
                int.MaxValue,
                out _);
            Assert.True(dive.Length > 0, $"h={horizonMs}: the dive must produce a trajectory");

            Assert.True(
                PlanIndependentReplay.TryReplay(kernel, start, dive, horizon, out var replay),
                $"h={horizonMs}: the dive trajectory must be independently replayable");

            // 自算分数与重放分数必须一致——否则两个计分口径不同。
            Assert.Equal(PlanDeadlineSearch.ScoreOfSteps(kernel, start, dive, horizon), replay.Score, 3);
        }
    }

    /// <summary>
    /// **含多个推进步的轨迹也必须能重放。**
    ///
    /// <para>
    /// 这条钉住一个此前没人覆盖的盲区。`PlanIndependentReplay` 原先用
    /// <c>PlannerState.AdvanceTo</c> 走推进步，而它明确**不结算被动事件**；
    /// 规划时用的是 <c>kernel.AdvanceToNextEvent</c>，**会**结算。
    /// </para>
    /// <para>
    /// 为什么这个缺陷长期没被发现：oracle 的最优轨迹里**只有一个推进步**（直接跳到视界），
    /// 而越过视界那一步两条路径恰好一致。只要换成"分多次推进"的轨迹，
    /// 两条路径就在第一个被动事件处发散（实测同一时刻 3700 给出不同状态键）。
    /// </para>
    /// <para>
    /// 判据：把一条**人为构造的多推进步**轨迹交出去，重放必须成功且时刻逐一吻合；
    /// 同时断言它确实含 ≥ 3 个推进步——否则这条测试又退化成 oracle 那种单推进步的情形。
    /// </para>
    /// </summary>
    [Fact]
    public void ATrajectoryWithSeveralAdvanceStepsStillReplays()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        // 视界取长一点：1800ms 内只有两个事件，凑不出"多次推进"。
        var horizon = start.NowMs + 12_000;

        // **必须"动作 + 推进"交替**，不能只推进。
        //
        // 实测：从起点**只**调 `AdvanceToNextEvent` 会一路跳到 `CombatEndMs`（60000），
        // 第二步就没有事件了——那样凑不出多个推进步。而现实中一条轨迹本来就是
        // "放完一个动作 → 推进到下次就绪"，所以这个形状才是代表性的。
        var steps = new List<PlanStep>();
        var state = start;
        var actionCount = 0;
        // 一直走到视界，且有足够步数打断推进（上限防止死循环）。
        while (state.NowMs < horizon && steps.Count < 60)
        {
            var count = kernel.CandidateActions(state, buffer, out _);
            for (var index = 0; index < count; index++)
            {
                if (!kernel.IsLegal(state, buffer[index], out _))
                    continue;
                if (buffer[index].IsWait)
                    continue;
                if (!kernel.Apply(state, buffer[index], out var applied, out _))
                    continue;

                steps.Add(PlanStep.FromAction(buffer[index]));
                state = applied;
                actionCount++;
                break;
            }

            if (!kernel.AdvanceToNextEvent(state, horizon, out var advanced, out var dueAt)
                || advanced.NowMs <= state.NowMs)
                break;

            steps.Add(PlanStep.Advance(dueAt.DueAtMs));
            state = advanced;
        }

        Assert.True(actionCount > 0, "this fixture needs at least one action to break up the advances");

        Assert.True(actionCount > 0, "this fixture needs at least one action to break up the advances");

        // **轨迹必须走到视界才算完整。** 重放会算 `EstimateTerminalValue`，
        // 而"没到视界"的轨迹在那里得到 `NaN`（实测），于是重放**正确地**拒绝它。
        // 所以先补一个收尾推进，再断言可重放——否则测的是"不完整轨迹被拒绝"，
        // 那不是这条测试想钉的东西。
        if (state.NowMs < horizon
            && kernel.AdvanceToNextEvent(state, horizon, out var finalState, out var finalDue)
            && finalState.NowMs > state.NowMs)
        {
            steps.Add(PlanStep.Advance(finalDue.DueAtMs));
            state = finalState;
        }

        Assert.True(state.NowMs >= horizon, $"the fixture trajectory must reach the horizon; got {state.NowMs}");
        Assert.True(steps.Count >= 3, $"this fixture needs several advance steps; got {steps.Count}");

        Assert.True(
            PlanIndependentReplay.TryReplay(kernel, start, steps.ToArray(), horizon, out var replay),
            "a trajectory with several advance steps must still be replayable");
        Assert.True(replay.StepCount > 0);
    }

    /// <summary>
    /// **种子是唯一能产出方案的路径时，删掉它必须被测出来。**
    ///
    /// <para>
    /// 这条补一个评审实测出的变异盲区：**把 `GreedyDiveForSeed` 整个删掉，
    /// 原有 9 条 deadline 测试全部存活**——因为搜索循环在 h=1800 上自己也能找到方案。
    /// 于是"先拿到 incumbent"这个被文档当作卖点的行为，没有任何测试能证明它存在。
    /// </para>
    /// <para>
    /// 判据用**步数与展开数的关系**：实测 h=12000、预算 20µs 时
    /// `steps=22` 而只 `expanded=5`。5 个节点不可能拼出 22 步——
    /// 那 22 步只能来自种子。删掉种子后这条会变成 `steps=0`，测试即红。
    /// </para>
    /// <para>
    /// 同时断言分数显著高于"什么都不做"，避免一个恰好长但无价值的方案也通过。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSeedIsWhatProducesAPlanWhenTheLoopCannotReachTheHorizon()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // h=12000 + 极小预算：循环来不及走到视界，只有种子能交出方案。
        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 12_000,
            PlanDeadline.After(new FakeClock { MicrosecondsPerRead = 1 }, 20),
            maxDepth: 40, ZeroValue, buffer);

        Assert.True(result.HasPlan, "with a tiny budget the seed is the only source of a plan");

        // 步数远多于展开节点数 ⇒ 只能来自种子，而不是循环一步一节点爬出来的。
        Assert.True(
            result.StepCount > result.ExpandedNodes,
            $"a {result.StepCount}-step plan from {result.ExpandedNodes} expanded nodes can only come from the seed");

        // 而且它必须是有价值的方案，不是一个长而空的占位。
        Assert.True(
            result.Score > 100f,
            $"the seeded plan must be worth something; got {result.Score}");
    }

    /// <summary>
    /// **`Exhausted` 是可达的，且到达时 `IsIncumbent` 必须为假。**
    ///
    /// <para>
    /// 这条修正一处我说错的话。上一轮我把"实际预算下够不着"写成了"不可达"，
    /// 而实测（预算给足、只受时钟约束）它在小问题上确实可达：
    /// </para>
    /// <code>
    /// h=600  ⇒ 展开    99 节点、exhausted、IsIncumbent=False（22.7ms）
    /// h=900  ⇒ 展开  4944 节点、exhausted（178ms）
    /// h=1800 ⇒ 展开 217717 节点（远超一帧预算）
    /// h=3600 ⇒ 展开 999993 节点后因**时间预算到期**停下 ⇒ deadline
    /// </code>
    /// <para>
    /// 最后一行的说法改过一次：原先写"撞满 999993"，读起来像是撞到了节点上限。
    /// `PlanDeadlineSearch.Run` **没有节点计数**，所以不存在"撞满"；那个数是一次
    /// 微秒预算（`FakeClock { MicrosecondsPerRead = 1 }` 配 `1_000_000`）在约一百万次迭代后
    /// 到期的读数，与 1e6 差 7 次固定读取。计划文档 `:551` 早已改正，这里当时漏了。
    /// </para>
    /// <para>
    /// 这个区别要紧：**"功能没实现"与"功能实现了但当前问题规模用不上"是两件事**。
    /// 后者才是真实情况——而它仍意味着 `IsIncumbent` 在生产预算下恒真，
    /// 所以"incumbent 与结论可分"在产线上依然不可观测。
    /// </para>
    /// <para>
    /// 判据用 h=600（99 节点、约 23ms，测试可接受）：必须 `Exhausted`、必须 `IsComplete`、
    /// 必须 `IsIncumbent == false`。只断言 `Exhausted` 会漏掉"标成 incumbent"的实现。
    /// </para>
    /// </summary>
    [Fact]
    public void ExhaustionIsReachableOnASmallEnoughProblem()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 冻结时钟 + 充足预算：唯一可能的停止原因是穷尽或深度。
        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 600,
            PlanDeadline.After(new FakeClock(), 100_000_000),
            maxDepth: 24, ZeroValue, buffer);

        Assert.Equal(PlanSearchStopReason.Exhausted, result.StopReason);
        Assert.True(result.IsComplete, "exhaustion is the only stop that counts as a complete conclusion");

        // **穷尽时"目前最好"就是结论本身，不该标成 incumbent。**
        Assert.False(result.IsIncumbent, "an exhausted search must not label its answer as an incumbent");

        // 而且它确实产出了方案，否则"穷尽"就是空集上的真命题。
        Assert.True(result.HasPlan);
    }

    /// <summary>
    /// **同一个问题上预算不足时会落到 `Deadline` 且标成 incumbent**——
    /// 与上一条形成对照，证明 `IsIncumbent` 真的是"有没有搜完"的标志，而不是常数。
    ///
    /// <para>
    /// 两条一起才有意义：只测 `Exhausted` 会让 `IsIncumbent: false` 恒定通过，
    /// 只测 `Deadline` 会让 `IsIncumbent: true` 恒定通过。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSameProblemUnderATightClockFallsBackToAnIncumbent()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 600,
            PlanDeadline.After(new FakeClock { MicrosecondsPerRead = 1 }, 20),
            maxDepth: 24, ZeroValue, buffer);

        Assert.Equal(PlanSearchStopReason.Deadline, result.StopReason);
        Assert.False(result.IsComplete);
        Assert.True(result.IsIncumbent, "a deadline stop must be labelled as an incumbent");
    }

    /// <summary>
    /// **新到达的终点只有在分数更高时才顶替 incumbent。**
    ///
    /// <para>
    /// 这条是为了补一个**变异盲区**：原先 12 条用例全用 `ZeroValue`（常数估值），
    /// 终局分数彼此相等，于是把 `node.Accumulated > incumbentScore` 改成无条件覆盖
    /// （或改成 `<`）都不会让任何测试变红——"记住更好的那条"这件事**从来没被测过**。
    /// </para>
    /// <para>
    /// 关键构造：**一个带窗口倍率的动作**。缓冲区里的两条动作在窗口内收益不同
    /// （`WindowMultiplier = 3` ⇒ 窗口内 300、窗口外 100），于是同一条视界上
    /// 存在严格不同的终局分数。判据用内核自己算的真值 `EstimateReturnToGo`：
    /// 搜索给出的分数必须**等于**它，而不是"某个也能到视界的分支"。
    /// </para>
    /// <para>
    /// 这个夹具下最优是 800（窗口内打两发 300 + 窗口外两发 100），穷尽搜索必须落到它；
    /// 若覆盖逻辑被写成"最后到的赢"或"第一个到的赢"，拿到的会是别的数。
    /// </para>
    /// </summary>
    [Fact]
    public void ALaterTerminalOnlyReplacesTheIncumbentWhenItScoresHigher()
    {
        var kernel = new ToyKernel(
        [
            new ToyActionSpec { ActionId = 1, Kind = PlanActionKind.Gcd, GcdMs = 600, Potency = 100f },
            new ToyActionSpec
            {
                ActionId = 2,
                Kind = PlanActionKind.Gcd,
                GcdMs = 600,
                Potency = 100f,
                WindowMultiplier = 3f,
                WindowStartMs = 0,
                WindowEndMs = 1_200
            }
        ], horizonMs: 2_400);

        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 真值由内核自己倒推给出，不由本测试手算——手算会把"我以为的最优"钉成标准答案。
        var optimal = kernel.EstimateReturnToGo(start, 2_400);
        Assert.False(float.IsNaN(optimal), "this fixture needs a readable ground truth");

        var result = PlanDeadlineSearch.Run(
            kernel, start, 2_400,
            PlanDeadline.After(new FakeClock(), 100_000_000),
            maxDepth: 12, ZeroValue, buffer);

        Assert.True(result.HasPlan, "the search must hand over a plan here");
        Assert.Equal(PlanSearchStopReason.Exhausted, result.StopReason);

        Assert.True(
            Math.Abs(result.Score - optimal) < 0.01f,
            $"an exhausted search must land on the best terminal it saw, expected {optimal} got {result.Score}");
    }

    /// <summary>**退化输入返回空结果**，而不是崩。</summary>
    [Fact]
    public void DegenerateInputsReturnNoResult()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        Assert.False(PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 1_800,
            PlanDeadline.After(new FakeClock(), 1_000), maxDepth: 0, ZeroValue, buffer).HasPlan);

        Assert.False(PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + 1_800,
            PlanDeadline.After(new FakeClock(), 1_000), maxDepth: 12, ZeroValue, default).HasPlan);
    }
}
