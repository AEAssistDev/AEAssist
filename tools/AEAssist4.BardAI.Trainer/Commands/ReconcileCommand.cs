using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **P1.4 端到端对账**：在固定局面上把四个数并排打出来——
/// 教师标签值 → 特征行摘要 → 线上估值 → 搜索最终分数。
///
/// <para>
/// 存在的理由是 §1.4 登记的口径分歧：训练标签按 60 秒终点算、特征按 37.5 秒视界写、
/// 线上估值又是一个第三方的闭式量、最终分数还是第四个数。四个数各不相同本身**不是缺陷**
/// （它们回答四个不同的问题），缺陷是**没有一行能让它们并排可比**——
/// 于是"我改了估值函数，读数为什么不动"只能靠猜。
/// </para>
/// <para>
/// 判据是**差异可解释**，不是"四个数相等"。相等反而是错的：标签是到终点的完整回报，
/// 估值是截断补偿，两者本来就不该等。这个命令打的是"差在哪、差多少"。
/// </para>
/// <para>
/// 它还顺带把 P1.3 的三段拆账放在同一行上：直伤 / DoT / 队伍。三段之和若对不上总收益，
/// 那一列会自己露出来，不必再等某个人想起来去比。
/// </para>
/// <para>
/// <b>两个局面各跑一遍。</b>冷起点上闭式估值**必然**是 0（没有 DoT、没有增益），
/// 只跑那一格会让"估值链恒为 0"这个已知缺陷看起来像是这个命令的实现问题。
/// 所以第二个局面先唱歌、上 DoT、推过两跳，让估值那段真的有东西可算。
/// </para>
/// </summary>
internal static class ReconcileCommand
{
    // 固定局面：冷起点 + 一个目标。用固定局面而不是随机采样，是为了让两次运行的差值
    // 只可能来自被改的代码——采样一变，读数变了也说不清是谁动的。
    private const long KernelHorizonMs = 60_000;
    private const long LookAheadMs = 37_500;
    private const int SearchDepth = 90;
    private const int SearchNodeBudget = 250;

    // 第二个局面的形状（唱歌 → 上 DoT → 推过 9 秒）住在 `BardFixture` 里：
    // `eval siblings` 用的是同一个起点，两份各写一份夹具迟早会漂开。
    private const int TargetObjectId = BardFixture.TargetObjectId;

    /// <summary>
    /// 拆账用的区间长度。取 6 000 ms（两个 DoT 跳间隔）而不是一格 GCD，
    /// 理由见调用点：2 500 ms 的窗可能一次跳都不含，`dot` 段会恒为 0。
    /// </summary>
    private const long SplitWindowMs = 6_000;

    internal static int Run(CliOptions options)
    {
        _ = options;

        var coldResult = Reconcile(coldStart: true);
        var engagedResult = Reconcile(coldStart: false);
        return coldResult == 0 && engagedResult == 0 ? 0 : 1;
    }

    private static int Reconcile(bool coldStart)
    {
        var kernel = BardFixture.CreateKernel(KernelHorizonMs);
        var start = BardFixture.CreateStart(kernel);

        if (!coldStart && !BardFixture.Engage(kernel, ref start, out var reason))
        {
            Console.Error.WriteLine($"reconcile: could not build the engaged fixture: {reason}");
            return 1;
        }

        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
        var features = new float[PlanFeatures.Count];
        var mask = new byte[PlanFeatures.MaskBytes];

        // ── ① 教师标签：从同一起点、按**训练器的**终点算。 ──
        //
        // **动作上限必须显式写出来并跟着读数一起打印。** `PlanOracleLimits.Small` 只允许 6 个
        // 非等待动作，而搜索那条路在同一段时间里能走 50 步以上——两者算出的"未来还值多少"
        // 因此天然差一个量级。不把这个上限印出来，读者会把"标签比搜索小 5 倍"当成缺陷去追，
        // 而它只是"教师被授权打 6 发"这件事的直接后果。这是计划 §1.4 那类口径分歧的一个**实例**，
        // 打印它是让分歧可见，不是让分歧消失。
        var limits = PlanOracleLimits.Small with { NodeBudget = 200_000 };
        var label = PlanTeacher.Label(kernel, start, KernelHorizonMs, limits, candidateBuffer);

        // ── ② 特征行：按**生产的**视界写。 ──
        PlanFeatures.Write(in start, LookAheadMs, features, mask);
        var setFlags = 0;
        for (var index = 0; index < PlanFeatures.MaskBytes; index++)
            setFlags += System.Numerics.BitOperations.PopCount(mask[index]);
        var nonZero = 0;
        for (var index = 0; index < features.Length; index++)
        {
            if (features[index] != 0f)
                nonZero++;
        }

        // ── ③ 线上估值：**生产实际走的那一档**（无模型 ⇒ 闭式兜底）。 ──
        var values = new BardValueEstimator(kernel, LookAheadMs, valueModel: null);
        var online = values.EstimateReturnToGo(start, start.NowMs + LookAheadMs);

        // ── ④ 搜索最终分数：与生产同参数（深度 90 / 预算 250 / 无限期）。 ──
        var plan = PlanDeadlineSearch.Run(
            kernel, start, start.NowMs + LookAheadMs, PlanDeadline.Unbounded, SearchDepth,
            (state, horizon) => values.EstimateReturnToGo(state, horizon),
            candidateBuffer, SearchNodeBudget);

        // ── ⑤ 三段拆账：把"打一发普通 GCD"的那笔账拆开。 ──
        //
        // 区间取 **6 秒**而不是一格 GCD：DoT 每 3 秒跳一次，2.5 秒的窗有相当高的概率
        // 一次跳都不含，于是 `dot` 段恒为 0——那样这个夹具就只是在证明"没跳的时候没有跳"。
        // 6 秒保证跨过至少一个跳点，三段才都有机会非零。
        var refulgent = PlanAction.Of(7_409, PlanActionKind.Gcd, PlanTarget.Self);
        var fromMs = start.NowMs;
        var toMs = start.NowMs + SplitWindowMs;
        var split = kernel.RewardSplitOfTransition(in start, refulgent, fromMs, toMs);
        var transition = kernel.RewardOfTransition(in start, refulgent, in start, fromMs, toMs);

        Console.WriteLine(
            $"reconcile fixture={(coldStart ? "cold" : "engaged")} kernelHorizon={KernelHorizonMs}ms lookAhead={LookAheadMs}ms depth={SearchDepth} budget={SearchNodeBudget} now={start.NowMs}ms");
        Console.WriteLine(
            $"  label     returnToGo={label.ReturnToGo,12:0.###}  confidence={label.Confidence} steps={label.StepCount} expanded={label.ExpandedNodes} usable={label.IsUsable} maxActions={limits.MaxActions} maxWaits={limits.MaxWaits}");
        Console.WriteLine(
            $"  features  count={features.Length} nonZero={nonZero} flags={setFlags} maskBytes={PlanFeatures.MaskBytes}");
        Console.WriteLine(
            $"  estimate  online={online,12:0.###}  horizon={start.NowMs + LookAheadMs}");
        Console.WriteLine(
            $"  search    score={plan.Score,12:0.###}  steps={plan.StepCount} expanded={plan.ExpandedNodes} stop={plan.StopReason} hasPlan={plan.HasPlan}");
        Console.WriteLine(
            $"  split     direct={split.Direct,10:0.###} dot={split.Dot,10:0.###} party={split.Party,10:0.###} sum={split.Total,10:0.###} transition={transition,10:0.###}");
        Console.WriteLine(
            $"  tierCounters calls={values.Calls} terminal={values.TerminalHits} modelled={values.ModelledHits} closedForm={values.ClosedFormHits} rejected={values.ModelRejectedHits}");

        // 差异逐项解释：四个数各自回答什么、差从哪来。这些是**读数**，不是断言。
        Console.WriteLine("  gaps:");
        Console.WriteLine($"    label - estimate = {Difference(label.ReturnToGo, online):0.###}  (label goes to the fight end, estimate is a truncation term)");
        Console.WriteLine($"    search - estimate = {Difference(plan.Score, online):0.###}  (search adds the first-step reward the estimate cannot see)");
        Console.WriteLine($"    split - transition = {Difference(split.Total, transition):0.###}  (must be 0: the split is the same account, reshaped)");

        // **起点上估值恒为 0 是一个读数，不是缺陷。** 闭式兜底只算"已经挂上的东西"：
        // 冷起点没有 DoT、没有增益 ⇒ 剩余收益确实是 0。写成一句显式读法，
        // 是为了让下一次 `online=0` 出现时不用重新推一遍"是不是坏了"。
        if (online == 0f)
        {
            Console.WriteLine(
                "  note      the closed-form estimate is 0 here because nothing is on the board yet"
                + " (no DoT, no buff); that is the fixture, not a broken tier.");
        }

        if (!split.IsKnown)
        {
            Console.Error.WriteLine("reconcile: the split is unreadable on this fixture -- that is a finding, not a crash.");
            return 1;
        }

        var discrepancy = Difference(split.Total, transition);
        if (Math.Abs(discrepancy) > 0.01)
        {
            Console.Error.WriteLine(
                $"reconcile: split total {split.Total:0.###} does not reconcile with transition {transition:0.###}.");
            return 1;
        }

        // **战斗局面夹具存在的唯一理由就是让三段都非零。** 如果 `dot` 或 `party` 在这里
        // 还是 0，那这个夹具就没在测它声称要测的东西——那是一种失败，不是"数据稀疏"。
        // 第一版正是踩在这里：区间取了 2 500 ms，DoT 每 3 000 ms 跳一次 ⇒ `dot` 恒为 0，
        // 而命令照样退 0，看起来"跑通了"。
        if (!coldStart)
        {
            if (split.Dot <= 0f)
            {
                Console.Error.WriteLine(
                    "reconcile: the engaged fixture produced no DoT segment -- the window does not cover a tick,"
                    + " so the split is not being exercised.");
                return 1;
            }

            if (split.Party <= 0f)
            {
                Console.Error.WriteLine(
                    $"reconcile: the engaged fixture produced no party segment at now={start.NowMs} ms"
                    + " -- the split window is not inside a support window.");
                return 1;
            }
        }

        return 0;
    }

    private static double Difference(double left, double right) =>
        double.IsNaN(left) || double.IsNaN(right) ? double.NaN : left - right;
}
