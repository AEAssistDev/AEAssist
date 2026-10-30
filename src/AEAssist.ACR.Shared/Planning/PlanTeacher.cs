namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **离线教师**：用高预算搜索在一个状态上生成 <c>ReturnToGo</c> 标签与可执行轨迹。
///
/// <para>
/// 计划里这个模块的职责是"高预算联合搜索、轨迹改进与标签生成"，禁止事项是
/// "**不声称教师值就是 V\***"。本类型逐条对应：
/// </para>
/// <list type="bullet">
/// <item><description><b>标签与轨迹一起给</b>：只有数值没有轨迹的标签无法复核，
/// 也无法做"从这条轨迹重放能不能复现这个分数"的 null-test；</description></item>
/// <item><description><b>可信度随标签走</b>（<see cref="PlanTeacherConfidence"/>）：
/// 截断过的搜索只报 `BudgetLimited`，绝不冒充 `Proven`；</description></item>
/// <item><description><b>不声称是 V\*</b>：即使 `Proven`，那也只是"在**本内核的模型**下、
/// **本视界内**的最优"，而模型本身有误差。这一点写在类型上，
/// 因为"教师值"这个名字天生诱导人把它当真理。</description></item>
/// </list>
/// <para>
/// <b>它复用 <see cref="PlanOracle"/> 而不是另写一套搜索</b>：那个 oracle 已经有
/// 三态纪律、上限可观测、`OptimalityProven` 的完整判据。教师层如果自己再写一份搜索，
/// 就会出现"两个搜索对最优性有两种理解"——而那正是契约禁止的第二份真相。
/// </para>
/// </summary>
public static class PlanTeacher
{
    /// <summary>
    /// **把一次标注变成一条契约要求的训练样本**（<see cref="PlanSample"/>）。
    ///
    /// <para>
    /// `PlanSample` 的注释从 P0 起就写着"类型在 P0 冻结，**填写要等 P3 的教师**"。
    /// 教师现在有了，本方法兑现那句话——在此之前 `PlanSample` 在 `src/`+`tools/` 里
    /// **零生产者**，契约要求的"完整教师元数据"没有可编译的载体。
    /// </para>
    /// <para>
    /// <b>两个标签量分开填</b>：<see cref="PlanTeacherLabel.ReturnToGo"/> 进
    /// `returnToGo`；末端截断补偿单独取，**读不出就是 `NaN`**（`HasLabels` 随之为假）。
    /// 混成一个数会让标签算术 <c>ReturnToGo(s) − ReturnToGo(s') = r</c> 不再成立。
    /// </para>
    /// <para>
    /// **证据等级由可信度决定**，不是由调用方随口给：`Proven` ⇒
    /// <see cref="PlanEvidenceLevel.Oracle"/>，`BudgetLimited` ⇒
    /// <see cref="PlanEvidenceLevel.HighBudgetTeacher"/>。这样"这条样本多可信"与"教师当时多可信"
    /// 不会各说各话。
    /// </para>
    /// </summary>
    public static PlanSample ToSample(
        IPlanningKernel kernel,
        in PlannerState state,
        in PlanTeacherLabel label,
        long horizonMs,
        int teacherNodeBudget,
        PlanEvidenceLevel? evidenceOverride = null)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        // 末端状态要重放一遍才拿得到——`PlanTeacherLabel` 只带轨迹，不带末端。
        var terminalValue = label.CanBeReplayed
            ? ReplayTerminalValue(kernel, state, label.Trajectory, horizonMs)
            : float.NaN;

        var evidence = evidenceOverride
            ?? label.Confidence switch
            {
                // **证据等级只说"搜索多可信"，不说"视界之外有没有未来"。**
                //
                // 我一度在这里把截断的 `Proven` 降级成 `HighBudgetTeacher`，那是个错误：
                // 它把两个正交的字段压成了一维。一次在 600ms 窗口内穷尽的搜索**确实**
                // 证明了"在这个窗口内最优"，降级会让这个真实事实消失；
                // 而"这个窗口早于战斗终点"由 `Termination` 单独承载、由
                // `IsTerminalSample` 与 `PlanSample.Validate` 消费。
                // 换句话说：等级回答"搜索得怎么样"，`Termination` 回答"窗口到哪儿为止"，
                // 两者都要有，任何一个都不许替另一个说话。
                PlanTeacherConfidence.Proven => PlanEvidenceLevel.Oracle,
                PlanTeacherConfidence.BudgetLimited => PlanEvidenceLevel.HighBudgetTeacher,
                _ => PlanEvidenceLevel.Heuristic
            };

        return new PlanSample(
            state,
            // **候选动作不能是空的。**
            //
            // 契约 `planner-v1.md` "样本与产物"要求样本记录"候选动作/目标/时间"，
            // 而 P3 第四次评审 N4 指出：这里恒传 `Empty`，且 `PlanSample.Validate`
            // 只查"两个数组长度相等"，于是 `0 == 0` **静默通过**——
            // 三个维度结构性为空，而 `samples=8` 看起来像齐了。
            //
            // 这里取**该状态的候选域**：它就是"教师当时看到的选择集"。
            // 时刻用状态自己的 `NowMs`（同一刻可见的候选，非降条件自然成立）。
            candidates: BuildCandidateDomain(kernel, state, out var candidateTimes),
            candidateAtMs: candidateTimes,
            returnToGo: label.ReturnToGo,
            terminalValue: terminalValue,
            isFeasible: label.IsUsable,
            teacherNodeBudget: teacherNodeBudget,
            horizonMs: horizonMs,
            // **随机场景要如实声明**（评审 N5）：样本来自确定性世界，
            // 但"未声明"与"确定性"是两件事——`None` 的 `IsDeclared` 为假，
            // 下游无法区分"没声明"与"确实无随机"。这里声明 seed 0 + 配对组标识。
            stochasticScenario: new PlanStochasticScenario(0L, "deterministic-world"),
            evidenceLevel: evidence,
            // **终止档随样本走。** 一条截断的标签被标成 `Heuristic` 之后仍然
            // 会把"窗口结束"的 0 当成"没有未来"用；这个字段是唯一的抗体。
            termination: label.Termination);
    }

    // 取该状态的候选域，并给出每个候选的可见时刻。
    //
    // 候选时刻全部取 `state.NowMs`：它们是**同一刻**可见的选择集，所以"非降"自然成立
    // （`PlanSample.Validate` 要求候选时刻按记录顺序非降，允许相等）。
    private static ReadOnlyMemory<PlanAction> BuildCandidateDomain(
        IPlanningKernel kernel,
        in PlannerState state,
        out ReadOnlyMemory<long> candidateAtMs)
    {
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, buffer, out _);
        if (count <= 0)
        {
            candidateAtMs = ReadOnlyMemory<long>.Empty;
            return ReadOnlyMemory<PlanAction>.Empty;
        }

        var actions = new PlanAction[count];
        var times = new long[count];
        for (var index = 0; index < count; index++)
        {
            actions[index] = buffer[index];
            times[index] = state.NowMs;
        }

        candidateAtMs = times;
        return actions;
    }

    // 重放到末端并读它的截断补偿。任何一步不可重放就返回 NaN（未知不是零）。
    private static float ReplayTerminalValue(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> trajectory,
        long horizonMs)
    {
        var state = start;
        if (PlannerClock.IsKnown(horizonMs))
        // **不要为了"让读数可算"而把战斗终点钉在视界上。**
        //
        // P3 第五次评审 B2（blocker）：这里原来写 `state.CombatEndMs = horizonMs`，
        // 于是末端必然"越过终点" ⇒ `TerminalValue` 恒走 `0` 那条分支。
        // 六格 48 个 feasible 样本的 `tv` **全是 0**，而 `Validate()` 只查 `NaN` 不查 0，
        // 所以一路绿灯——一个结构性的 0 被当成"确实没有未来"。
        //
        // 正确做法：终点保持 `start` 里的真实值（可能未知）。
        // 若在那里读不出 `TerminalValue`（`NaN`），那是**如实**的"这条样本没有截断补偿"，
        // `HasLabels` 会随之为假，下游不会把它当 0 用。
        //
        // 注意：这里**不影响** `Label`/`ReplayResidual` 的视界对齐——那条对齐是
        // "估值口径与生成标签时一致"，是必需的；本条只针对**样本字段**的取值。

        foreach (var step in trajectory)
        {
            if (step.IsAdvance)
            {
                if (!kernel.AdvanceToNextEvent(state, step.AdvancedToMs, out var advanced, out var atMs))
                    return float.NaN;
                if (atMs.DueAtMs != step.AdvancedToMs || advanced.NowMs <= state.NowMs)
                    return float.NaN;

                state = advanced;
                continue;
            }

            if (!kernel.IsLegal(state, step.Action, out _)
                || !kernel.Apply(state, step.Action, out var next, out _))
            {
                return float.NaN;
            }

            state = next;
        }

        return kernel.EstimateTerminalValue(state, horizonMs);
    }

    /// <summary>
    /// 在一个状态上生成教师标签。
    /// </summary>
    /// <param name="kernel">内核（教师与学生在同一个模型下工作）。</param>
    /// <param name="state">被标注的状态。</param>
    /// <param name="horizonMs">
    /// **绝对时刻**（不是"从此刻起算的时长"）。直接传给 <see cref="PlanOracle.Solve"/>，
    /// 而那里校验 <c>horizonMs &gt;= state.NowMs</c>。
    ///
    /// <para>
    /// 这条文档原来写的是"从此刻起算的视界"——**是错的**，而它正是这一轮四次
    /// "相对/绝对混用"的上游：读者按它传相对时长，于是在晚起点上抛
    /// <c>ArgumentOutOfRangeException</c>。批量入口
    /// （<see cref="LabelAll"/>、<see cref="PlanReconciler.Run"/>）收的是相对时长，
    /// 但它们**在内部**把它加到了各状态自己的 <c>NowMs</c> 上。
    /// </para>
    /// </param>
    /// <param name="limits">高预算上限（教师比在线规划器有更多预算，但仍是有限的）。</param>
    /// <param name="candidateBuffer">候选缓冲。</param>
    public static PlanTeacherLabel Label(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var key = state.ComputeCheapKey();
        var result = PlanOracle.Solve(kernel, state, horizonMs, limits, candidateBuffer);

        // **终止档要按"调用方给的起点"判，不能按被搜索的那份。**
        //
        // `Solve` 会把起点的 `CombatEndMs` 收紧到本次视界（为了末端估值可读），
        // 于是"这场战斗本来比窗口更长"这一个事实在结果物上完全消失。
        // 在这里用 `state`（调用方给的原始起点）判，那个事实才留得下来；
        // 判据本身只看起点与读数，与 `Solve` 内部怎么钉终点无关。
        var termination = PlanEpisodeTerminations.Classify(state, horizonMs, result.OracleStatistics);

        // 只有 Feasible 才有标签可言。其余两态都**不是**"未来收益是零"：
        // 一个是"我没找到"（预算耗尽），一个是"证明不存在"（不可行）。
        // 给它们填 0 是这一整轮反复禁止的那个错。
        if (result.Status != PlanResultStatus.Feasible || !result.Reward.HasScore)
        {
            // **把"为什么没算出来"带上。** 一个笼统的 `Unusable` 让"预算不够"与
            // "这个局面真的无解"在读数上同形，而它们的处置相反（加预算 / 换策略）。
            return PlanTeacherLabel.Unusable(key, state.NowMs, termination);
        }

        var steps = result.Steps.ToArray();
        var confidence = result.OptimalityProven
            ? PlanTeacherConfidence.Proven
            : PlanTeacherConfidence.BudgetLimited;

        return new PlanTeacherLabel(
            StateKey: key,
            AtMs: state.NowMs,
            ReturnToGo: result.Reward.Score,
            Confidence: confidence,
            ExpandedNodes: result.Statistics.ExpandedNodes,
            StepCount: steps.Length)
        {
            // `Label` 走的是 `PlanOracle.Solve`，它的 `Score` = 累计收益 + 视界剩余 + 末端补偿，
            // 而 oracle 只在**末端可读**时才收这个末端——所以这个数确实带估值分量。
            // **计算出来，不声明。** P3 第五次评审 N3：原来写死 `true`，
            // 而真实域实测 `rtt - cum ≡ 0`（h=600/1800/5000/20000 全部 delta=0）
            // ——那是一个虚假声明。判据只能从数值来：两项估值之和是否真的非零。
            IsValueEstimate = PlanTeacherLabel.ComputeIsValueEstimate(
                cumulativeReward: result.Reward.CumulativeReward,
                horizonScore: result.Reward.HorizonScore,
                terminalValue: result.Reward.TerminalValue),

            // **把轨迹一起带走**：null-test 要重放的就是这一条，
            // 而不是"再调一次 Solve 拿到的那一条"。
            Trajectory = steps,

            // 单次续跑：次数 1，方差按定义估不出（NaN，不是 0）。
            Termination = termination,
            RolloutCount = 1,
            ReturnToGoVariance = float.NaN
        };
    }

    /// <summary>
    /// 在一批状态上生成标签，返回**实际产出**的条数。
    ///
    /// <para>
    /// 不可用的标签也写进 <paramref name="destination"/>（值 <see cref="PlanTeacherLabel.Unusable"/>）：
    /// 静默丢弃会让"这批状态里有 40% 标不出来"这件事消失，
    /// 而那正是调用方最该知道的信息。调用方用 <see cref="PlanTeacherLabel.IsUsable"/> 过滤。
    /// </para>
    /// </summary>
    public static int LabelAll(
        IPlanningKernel kernel,
        ReadOnlySpan<PlannerState> states,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer,
        Span<PlanTeacherLabel> destination)
    {
        var count = Math.Min(states.Length, destination.Length);
        for (var index = 0; index < count; index++)
            // **视界是绝对时刻，所以每个状态要相对它自己算。**
            //
            // 与 `PlanReconciler.Run` 同一条缺陷、同一条修法：`PlanOracle.Solve` 的
            // `horizonMs` 是绝对时刻且校验 `>= start.NowMs`，而一批状态各自的 `NowMs`
            // 不同（采样器实测 600…16700）。传同一个值会让"晚状态 + 短视界"直接抛
            // `ArgumentOutOfRangeException`。
            //
            // 这条缺陷是**接进 CLI 之后才暴露的**——它在此之前只在测试里被调用，
            // 而测试用的都是 `NowMs = 0` 的起点。这正是"类型进生产路径"的价值。
            destination[index] = Label(
                kernel, states[index], states[index].NowMs + horizonMs, limits, candidateBuffer);

        return count;
    }

    /// <summary>
    /// **把同一状态上的多次独立续跑合成一条标签**（均值 + 方差 + 合并后的终止档）。
    ///
    /// <para>
    /// 计划 §7.1 第 3 条："同一状态多次独立完整续跑，标签为未来事件收益的均值，
    /// 记录方差、rollout 数、教师版本/预算、截断原因。"本方法就是那一条的实现。
    /// </para>
    /// <para>
    /// <b>为什么单次续跑不够。</b>一次续跑给出的数里混着"这个状态多好"与"这一次世界线
    /// 恰好发生了什麼"（诗心判定、暴击）。拿它当训练目标等于让学生拟合一次抽样。
    /// 只有多于一次的续跑才能把这两件事分开，而分开的读数就是方差。
    /// </para>
    /// <para>
    /// <b>不可用的续跑不进均值，也不污染终止档。</b>一条没算出数的续跑说明"这一次没解开"，
    /// 它不说明"这一集怎么结束的"。把它并进终止档会让一份八次续跑里只要有一次失败
    /// 就整体变成 <see cref="PlanEpisodeTermination.Unknown"/>，而那个信息在
    /// <see cref="RolloutCount"/>（小于 <c>rollouts.Length</c>）上已经如实记着。
    /// </para>
    /// <para>
    /// <b>可信度取最弱的那一份。</b>均值只有在**每一次**都自证最优时才能自称
    /// <see cref="PlanTeacherConfidence.Proven"/>：把八次里七次 <c>Proven</c> 加一次
    /// <c>BudgetLimited</c> 的平均值标成"已证明最优"，就是用多数票给少数派的截断盖章。
    /// </para>
    /// </summary>
    /// <param name="rollouts">同一状态下、同一视界的若干次续跑。</param>
    /// <param name="state">被标注的状态（用来填 <c>StateKey</c>/<c>AtMs</c>，并作为空输入的兜底）。</param>
    public static PlanTeacherLabel Aggregate(
        ReadOnlySpan<PlanTeacherLabel> rollouts,
        in PlannerState state)
    {
        var key = state.ComputeCheapKey();
        if (rollouts.IsEmpty)
            return PlanTeacherLabel.Unusable(key, state.NowMs);

        var contributors = 0;
        var sum = 0f;
        var combined = PlanEpisodeTermination.Unknown;
        var confidence = PlanTeacherConfidence.Proven;
        var expanded = 0;
        var stepCount = 0;
        // 方差先用**未中心化**的二阶矩累积，最后一次性减去 n·mean²。
        // 两遍式（先求均值再求平方和）要多存一份数值；而这两组量在同一次循环里
        // 都算得出来，没有理由为了"更直观"多走一遍。
        var sumOfSquares = 0f;

        for (var index = 0; index < rollouts.Length; index++)
        {
            var rollout = rollouts[index];
            expanded += rollout.ExpandedNodes;
            if (!rollout.IsUsable)
                continue;

            contributors++;
            sum += rollout.ReturnToGo;
            sumOfSquares += rollout.ReturnToGo * rollout.ReturnToGo;
            // 合并终止档：取"更不可信"的那一档（见 `PlanEpisodeTerminations.Combine`）。
            combined = contributors == 1
                ? rollout.Termination
                : combined.Combine(rollout.Termination);
            // 可信度取最弱：一次 `BudgetLimited` 就把整份均值降级。
            if (rollout.Confidence != PlanTeacherConfidence.Proven)
                confidence = PlanTeacherConfidence.BudgetLimited;
            // 轨迹取**最长**的那一条：它是"这个状态能打到多远"的证据，
            // 而均值的轨迹本身没有意义（八条轨迹没有逐位可比的前缀）。
            if (rollout.Trajectory.Length > stepCount)
                stepCount = rollout.Trajectory.Length;
        }

        if (contributors == 0)
            return PlanTeacherLabel.Unusable(key, state.NowMs);

        var mean = sum / contributors;

        // **样本方差（除以 n−1），不是总体方差。** 这些 rollout 是同一状态上的
        // 抽样，我们估的是那个分布的方差；除以 n 会系统性低估。n=1 时**估不出**，
        // 返回 NaN 而不是 0——见 `ReturnToGoVariance` 的说明。
        var variance = contributors < 2
            ? float.NaN
            : MathF.Max(0f, (sumOfSquares - contributors * mean * mean) / (contributors - 1));

        return new PlanTeacherLabel(
            StateKey: key,
            AtMs: state.NowMs,
            ReturnToGo: mean,
            Confidence: confidence,
            ExpandedNodes: expanded,
            // 只报**最长那条**的步数并注明口径：均值的步数没有定义。
            StepCount: stepCount)
        {
            Termination = combined,
            RolloutCount = contributors,
            ReturnToGoVariance = variance,
            // 均值带不带估值分量，靠"有没有哪一次读出了非零估值"判——
            // 不能声明，因为声明式的布尔永远可能说谎（同 `IsValueEstimate` 那条教训）。
            IsValueEstimate = AnyValueEstimate(rollouts)
        };
    }

    // 有没有任何一次续跑的估值分量真的非零。
    private static bool AnyValueEstimate(ReadOnlySpan<PlanTeacherLabel> rollouts)
    {
        foreach (var rollout in rollouts)
        {
            if (rollout.IsValueEstimate)
                return true;
        }

        return false;
    }

    /// <summary>
    /// **null-test**：把教师给出的轨迹从起点重放，检查它的分数是否与标签一致。
    ///
    /// <para>
    /// 计划里的"checkpoint suffix 与从头重放做 null-test 后再用于提速"说的就是这件事：
    /// 一条标签只有在**它的轨迹能重放出同一个分数**时才算可信。
    /// 不一致说明标注与执行用了不同的口径（或轨迹本身不可执行），
    /// 而那种分叉在读数上只表现为"学生学不好"。
    /// </para>
    /// <para>
    /// <b>返回重放分数与标签的差（标签 − 重放）</b>；标签不可用或轨迹不可执行时返回 <c>NaN</c>。
    /// 判据交给调用方：`|差| ≤ 容差` 才算这条标签通过。
    /// </para>
    /// </summary>
    /// <remarks>
    /// <paramref name="horizonMs"/> 是**绝对时刻**，且应当与生成该标签时传给
    /// <see cref="Label"/> 的那个值**相同**。它只用于两件事：
    /// ① 把 `CombatEndMs` 对齐（与 `Label` 内部同一条）；
    /// ② 重放末端的 `HorizonScore` 与 `EstimateTerminalValue`。
    ///
    /// <para>
    /// 推进步**不**用这个值：它用该步自己的 `AdvancedToMs`（见循环内注释）。
    /// 传错会让残差恒为 `NaN`，而 `NaN` 在读数上"没有信息"，
    /// 于是很容易被当成"这条轨迹不可重放"而不是"调用方传错了"。
    /// </para>
    /// </remarks>
    public static float ReplayResidual(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> trajectory,
        in PlanTeacherLabel label,
        long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        if (!label.IsUsable)
            return float.NaN;

        // **重放也要把战斗终点对齐到本次视界**——与 `Label`→`Solve` 那一侧同一条。
        //
        // 不对齐的话：`state.CombatEndMs` 还是构造内核时的 60 000，而
        // 重放结束时 `NowMs` 才到 1200 ⇒ `TerminalValue` 判"未来还没结束"返回 `NaN`
        // ⇒ **每一次重放都返回 `NaN`**（实测 8/8 全 NaN），null-test 一次都没真跑过。
        //
        // 这是同一个缺陷族的第三次出现：`Label`、`Solve`、`ReplayResidual` 三个入口
        // 各算一次视界，而只有前两个做了对齐。
        var state = start;
        if (PlannerClock.IsKnown(horizonMs))
            state.CombatEndMs = horizonMs;
        var cumulative = 0f;
        for (var index = 0; index < trajectory.Length; index++)
        {
            var step = trajectory[index];

            if (step.IsAdvance)
            {
                // **推进步必须走内核接口，不能用 `PlannerState.AdvanceTo` 直接跳时刻。**
                //
                // 评审 B6：两条路径对**复唱组结算**不同——`AdvanceTo` 只搬时刻，
                // 而执行器走 `AdvanceToNextEvent` → `BardMechanics.AdvanceTo`，
                // 后者按到期切段、逐段恢复复唱层数与到期状态。
                // 实测同一发之后再推 3 个事件：`chargesKernel=24 / chargesPlain=23`，
                // 末端状态 `ValueEquals=False`。
                //
                // 也就是说：**任何含推进步的轨迹，重放出的末端状态都不是执行器会到达的状态**
                // ——包括我自己那条 12 步真实轨迹里的 `ADV@30000`。
                // 玩具域看不见，因为 `ToyKernel.Apply` 自己结算时间。
                //
                // 判据用 `atMs.DueAtMs` 而不是 `state.NowMs`：`AdvanceToNextEvent` 只解出
                // "下一个事件在哪一刻"，轨迹里记的是"我要到哪一刻"。两者不等时说明
                // 这条轨迹的推进步与内核的事件表已经**不一致**（世界变了），
                // 那正是 null-test 该报的——不是静默地跳到记的那个时刻。
                // **推进步的视界是"这一步要去的那一时刻"，不是整条轨迹的总视界。**
                //
                // P3 第三次评审 B1：原来传 `horizonMs`（= 调用方给的总视界），
                // 而多段轨迹里前面那几步的推进目标是更早的时刻。内核在总视界下解出的
                // "下一个事件"因此可能**越过**那一步的目标 ⇒ `atMs.DueAtMs != step.AdvancedToMs`
                // ⇒ 返回 `NaN`。实测：`n=1` 残差 0，`n=2/3` 全部 `NaN`。
                //
                // 传 `step.AdvancedToMs` 表达的是正确的问题："**走到这一刻**，内核说会先发生什么"。
                // 若落点不等于记下来的那一刻，说明世界变了——那时仍应拒绝。
                if (!kernel.AdvanceToNextEvent(state, step.AdvancedToMs, out var advanced, out var atMs))
                    return float.NaN;
                if (atMs.DueAtMs != step.AdvancedToMs)
                    return float.NaN;
                if (advanced.NowMs <= state.NowMs)
                    return float.NaN;
                // **推进步也要记录跨过区间的被动收益**——与 `PlanOracle` 的推进边同一条。
                //
                // P3 第五次评审 B1：`PlanOracle` 原来丢弃推进边的收益，而 `ReplayResidual`
                // 用同一个漏记算式重放 ⇒ `meanResidual=0` 是**两个错数互相印证**：
                // 看起来像"标签自洽"，实际是"两边都少算了同一笔"。
                //
                // 只修 `PlanOracle` 而不修这里，残差会从 0 变成真实差值（实测 17.25）——
                // 那正好证明两边必须同步。
                var advanceReward = kernel.RewardOfTransition(
                    state, default, advanced, state.NowMs, advanced.NowMs);
                if (float.IsNaN(advanceReward))
                    return float.NaN;

                cumulative += advanceReward;
                state = advanced;
                continue;
            }

            if (!kernel.IsLegal(state, step.Action, out _))
                return float.NaN;
            if (!kernel.Apply(state, step.Action, out var next, out var effectiveAtMs))
                return float.NaN;

            var reward = kernel.RewardOfTransition(state, step.Action, next, state.NowMs, effectiveAtMs);
            if (float.IsNaN(reward))
                return float.NaN;

            cumulative += reward;
            state = next;
        }

        // 与 oracle 同一个 Score 算式：累计收益 + 视界剩余收益 + 截断补偿。
        var replayed = cumulative
            + kernel.HorizonScore(state, horizonMs)
            + kernel.EstimateTerminalValue(state, horizonMs);

        if (float.IsNaN(replayed))
            return float.NaN;

        return label.ReturnToGo - replayed;
    }
}
