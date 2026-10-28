namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **轨迹改进的结果**：原轨迹与改进后的轨迹，以及它们的分差。
/// </summary>
public readonly record struct PlanTrajectoryImprovement(
    // 改进前的分数。
    float Before,
    // 改进后的分数。
    float After,
    // 改进后的轨迹（**只在真的变好时才给出**；否则为空）。
    ReadOnlyMemory<PlanStep> ImprovedTrajectory)
{
    /// <summary>是否真的变好了（严格大于）。</summary>
    public readonly bool Improved => ImprovedTrajectory.Length > 0 && After > Before;

    /// <summary>收益增量。</summary>
    public readonly float Delta => After - Before;

    /// <summary>没有改进（或无法改进）。</summary>
    public static PlanTrajectoryImprovement None(float before) =>
        new(before, before, ReadOnlyMemory<PlanStep>.Empty);
}

/// <summary>
/// **轨迹改进**：拿一条已有的可行轨迹，用限定的预算把它变得更好。
///
/// <para>
/// 计划给离线教师的职责是"高预算联合搜索、**轨迹改进**与标签生成"（§模块表）。
/// 在此之前"轨迹改进"在 `src/`+`tools/` 里**零代码**——教师要么从头搜一条新的，
/// 要么就用现有那条，没有"在已有解上继续赚"的路径。
/// </para>
/// <para>
/// <b>为什么不能简单地"再跑一遍 oracle"</b>：那是从头搜索，代价与第一次一样。
/// 轨迹改进的价值在于**起点更好**——它已经知道"前 <c>k</c> 步是可行的"，
/// 只需在剩余预算里改善后缀。而这条路径的正确性恰好由
/// <see cref="PlanCheckpoint.CheckSuffix"/> 保证：suffix 与从头重放等价。
/// </para>
/// <para>
/// <b>它只接受更好的解</b>：改进后的分数必须**严格大于**原分数，否则返回
/// <see cref="PlanTrajectoryImprovement.None"/>。这防止"改进"把一条好轨迹换成
/// 一条同样好但更长的轨迹，而读数上看不出来。
/// </para>
/// </summary>
public static class PlanTrajectoryImprover
{
    /// <summary>
    /// 对一条轨迹做改进：从第 <paramref name="checkpointIndex"/> 步起，用 oracle 重搜后缀。
    ///
    /// <para>
    /// ① 先把前 <c>checkpointIndex</c> 步重放到一个状态（checkpoint）；
    /// ② 从那个状态用 <paramref name="limits"/> 重搜到同一个视界；
    /// ③ 把前缀与新的后缀拼起来，用**同一个 Score 算式**算两份分数；
    /// ④ 只有严格更好才返回新轨迹。
    /// </para>
    /// <para>
    /// <b>为什么从中间切而不是从头</b>：前缀已证明可行，重新搜它只会烧预算。
    /// 而"从中间切"的正确性由 <see cref="PlanCheckpoint"/> 的 null-test 保证
    /// ——那是它"用于提速"的前置条件（计划第 6 条原话）。
    /// </para>
    /// </summary>
    /// <param name="baselineScore">
    /// 原轨迹的分数（调用方算好传进来）。**不由本方法重算**：
    /// 重算会让"改进了多少"取决于两个可能不同的算式，而那正是这一路上反复出现的错法。
    /// </param>
    /// <param name="destination">
    /// 改进后轨迹的输出缓冲。**必须比原轨迹宽。**
    ///
    /// <para>
    /// 改进后的轨迹可能比原轨迹**长**（后半段换来更多步）。缓冲装不下时本方法返回
    /// <see cref="PlanTrajectoryImprovement.None"/>，于是调用方看到的
    /// <c>Improved == false</c> 与"这条轨迹已经最优"完全同形——
    /// 实测过：同一起点同预算，缓冲 11 格 ⇒ 0 个可改切点，缓冲 64 格 ⇒ 1 个（`941 -> 1401`）。
    /// </para>
    /// <para>
    /// 按 <c>new PlanStep[trajectory.Length]</c> 开缓冲是最容易犯的那个错，因为它看起来刚好够。
    /// </para>
    /// </param>
    public static PlanTrajectoryImprovement Improve(
        IPlanningKernel kernel,
        in PlannerState start,
        ReadOnlySpan<PlanStep> trajectory,
        int checkpointIndex,
        float baselineScore,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer,
        Span<PlanStep> destination)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        if (trajectory.IsEmpty || checkpointIndex < 0 || checkpointIndex > trajectory.Length || destination.IsEmpty)
            return PlanTrajectoryImprovement.None(baselineScore);

        // ① 重放到 checkpoint。
        if (!PlanCheckpoint.TryReplayForImprovement(
                kernel, start, trajectory[..checkpointIndex], horizonMs, out var checkpoint))
        {
            return PlanTrajectoryImprovement.None(baselineScore);
        }

        // ② 从 checkpoint 重搜后缀——**额度必须扣掉前缀已用的那部分**。
        //
        // P3 第六次评审的决定性对照：原实现把**完整**的 `limits` 传给 `Solve`，
        // 于是"前缀 + 后缀"的总动作数是 `prefixActions + MaxActions`。
        // 实测 `cut=3` 拼接后 `actions=7 > limits.MaxActions=6`，
        // 而报出的增量与"把 cap 抬高到 9 再从头搜"逐位相同
        // （`cut=1→1447==Solve(cap=7)`、`cut=3→1884==Solve(cap=9)`）。
        //
        // 也就是说那些"改进"**全部来自重新获得一份完整动作额度**，不是来自"在更好
        // 的起点上继续"。扣掉前缀额度后，评审实测 5 个切点全部无法改进
        // ——那才是"在遵守同一预算的前提下"的真实结论。
        //
        // 这里的修法：`MaxActions` 与 `MaxWaits` 都减去前缀已用的部分。
        // 剩余额度不足以走完后缀时 `Solve` 会返回预算耗尽，本方法随之返回 `None`
        // （那是**正确**结果：同一预算下改不动）。
        var prefixSteps = trajectory[..checkpointIndex];
        var prefixActions = 0;
        var prefixWaits = 0;
        for (var index = 0; index < prefixSteps.Length; index++)
        {
            var step = prefixSteps[index];
            if (step.IsAdvance)
                continue;
            if (step.Action.IsWait)
                prefixWaits++;
            else
                prefixActions++;
        }

        var remainingActions = limits.MaxActions - prefixActions;
        var remainingWaits = limits.MaxWaits - prefixWaits;
        if (remainingActions <= 0 || remainingWaits < 0)
            return PlanTrajectoryImprovement.None(baselineScore);

        var suffixLimits = limits with { MaxActions = remainingActions, MaxWaits = remainingWaits };
        var suffix = PlanOracle.Solve(kernel, checkpoint, horizonMs, suffixLimits, candidateBuffer);
        if (suffix.Status != PlanResultStatus.Feasible || !suffix.Reward.HasScore)
            return PlanTrajectoryImprovement.None(baselineScore);

        // ③ 拼接：前缀 + 新后缀。
        var suffixSteps = suffix.Steps.Length;
        if (checkpointIndex + suffixSteps > destination.Length)
            return PlanTrajectoryImprovement.None(baselineScore);

        trajectory[..checkpointIndex].CopyTo(destination);
        suffix.Steps.Span.CopyTo(destination[checkpointIndex..]);
        var stitched = destination[..(checkpointIndex + suffixSteps)];

        // ④ 用**同一个算式**给拼接结果打分，再比。
        //
        // **拼接后的分数必须从 `start` 重算，不能拿 suffix 的那份。**
        //
        // 我第一版这里踩了和 `PlanCheckpoint` 同一个坑：`suffix.Reward.Score`
        // 是从 checkpoint 出发的分数，**不含前缀收益**。实测 cut=3 时报 `delta=667`
        // ——那不可能，因为从 checkpoint 重搜不可能超过全局最优。
        //
        // 所以这里重放**拼接结果**（前缀 + 新后缀）并从 `start` 计分——
        // 与 `baselineScore` 同一个口径。
        if (!PlanCheckpoint.TryScoreForImprovement(kernel, start, stitched, horizonMs, out var improvedScore))
            return PlanTrajectoryImprovement.None(baselineScore);

        // **只接受严格更好。**
        //
        // 注意：这里的"更好"可以是**真的更好**，而不只是"同样好的另一条路"。
        // 实测（`h=12 000`、`Small` 预算）：`PlanOracle.Solve` 返回
        // `score=1217, OptimalityProven=False`（50 万节点撞上限），
        // 而从第 3 步切进去重搜后缀能得到 `1884`——独立重放确认那个数是真的。
        //
        // 也就是说**轨迹改进能改进 oracle 自己的预算内解**。这不是悖论：
        // `Solve` 的"最优"只在 `OptimalityProven` 时才是最优，否则只是"预算内最好"。
        // 而"从已知可行的前缀之后重搜"是一个**不同的搜索问题**——它把预算
        // 全花在后缀上，所以能走到 `Solve` 走不到的分支。
        //
        // 这正是计划把"轨迹改进"单列出来的理由。
        if (!(improvedScore > baselineScore))
            return PlanTrajectoryImprovement.None(baselineScore);

        return new PlanTrajectoryImprovement(
            baselineScore,
            improvedScore,
            stitched.ToArray());
    }
}
