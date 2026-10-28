namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **反例**：同一个状态下，一个"被选中但明显更差"的动作，以及它离最优差多少。
///
/// <para>
/// 它是 P4 第 4 条"反例回灌"的载体。计划 §10.4 要求状态分布"包含模型自身访问的新状态
/// 与**有针对性的反例**"——而"反例"这个词如果不给形状，就只是一个形容词。
/// 这里给它一个可机械定义、可测量的形状：
/// </para>
/// <code>
/// 反例 = (状态 s, 被选动作 a_chosen, 最优动作 a_best, 后悔值 regret = A(s,a_best) − A(s,a_chosen))
/// 其中 regret &gt; 阈值，且两个动作都在同一帧的合法域里。
/// </code>
/// <para>
/// 实测（真实诗人内核，视域 1200，起手）：最优 `3558`（`A=0.00`）、最差 `101`（`A=-260.00`），
/// 后悔值 **260**。也就是说"选错一发"在同一条帧上可以有 260 点代价——那正是最值得回灌的样本。
/// </para>
/// <para>
/// <b>为什么带 regret 而不只是"选错了"。</b> 一个"选了非最优"的样本，若后悔值是 0.2，
/// 它和最优几乎没差别；把它当反例回灌会让训练把资源花在噪声上。
/// 所以要按**代价**排序，而代价必须是同一个 V 口径下的差值。
/// </para>
/// </summary>
public readonly record struct PlanCounterExample(
    // 状态键（与优势标签同一口径）。
    long StateKey,
    // 该状态的打分时刻。
    long AtMs,
    // 被选中的动作（模型/策略选的）。
    int ChosenActionId,
    // 最优动作（oracle 的 argmax）。
    int BestActionId,
    // 被选动作的优势。
    float ChosenAdvantage,
    // 最优动作的优势。
    float BestAdvantage,
    // 目标（同动作不同目标是两个选择，所以必须记）。
    PlanTarget Target)
{
    /// <summary>
    /// 后悔值 = 最优优势 − 被选优势。
    ///
    /// <para>
    /// 一定是非负的**当且仅当** <see cref="BestAdvantage"/> 确实是最大值。
    /// 若算出来是负的，说明"最优"是错的（不是被选动作错了）——
    /// 所以本类型不把负值夹到 0：那会把"最优标错了"这个信号抹掉。
    /// </para>
    /// </summary>
    public readonly float Regret => float.IsNaN(ChosenAdvantage) || float.IsNaN(BestAdvantage)
        ? float.NaN
        : BestAdvantage - ChosenAdvantage;

    /// <summary>这份反例能不能用：后悔值可读。</summary>
    public readonly bool IsUsable => !float.IsNaN(Regret);

    /// <summary>被选的其实不是最优（同 id 同目标就不算反例）。</summary>
    public readonly bool IsMischoice => IsUsable && (ChosenActionId != BestActionId || Regret > 0.01f);

    /// <summary>一行可读描述（不含中文）。</summary>
    public readonly string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"at={AtMs} chosen={ChosenActionId}(A={ChosenAdvantage:F2}) best={BestActionId}(A={BestAdvantage:F2}) regret={Regret:F2}");
}

/// <summary>
/// **反例回灌**：从一批优势标签里挑出"选错且代价显著"的样本，并给出采集顺序。
///
/// <para>
/// 它回答的是 §10.4 的后半句："候选探索不能永久由当前模型封死。"
/// 做法不是"多加点样本"，而是**按后悔值排序**——模型错得最厉害的那些状态才是
/// 下一轮最该被标注的。随机多采样本会把预算摊在已经会做的状态上。
/// </para>
/// <para>
/// 本类型不做搜索、不产生状态：它只**筛选与排序**。产生状态是探索器的职责，
/// 而"该把预算花在哪"必须能独立复核——若筛选器自己也在采样，它就总能证明自己挑得对。
/// </para>
/// </summary>
public static class PlanCounterExampleMiner
{
    /// <summary>
    /// 从同一帧的优势标签里挑反例，写进 <paramref name="destination"/>，返回条数。
    ///
    /// <para>
    /// 判据是**后悔值超过阈值**，而不是"不等于 argmax"。理由见
    /// <see cref="PlanCounterExample.Regret"/>：后悔值很小的"选错"与正确选择几乎无差别，
    /// 拿它回灌只会把预算花在噪声上。
    /// </para>
    /// <para>
    /// 写不下时置 <paramref name="truncated"/>：一次缩水的筛选不能自称"只有这么多反例"。
    /// </para>
    /// </summary>
    /// <param name="labels">同一帧（或任意多帧）的优势标签。</param>
    /// <param name="minRegret">后悔值阈值；必须 &gt; 0，否则"每个非最优选择都是反例"。</param>
    /// <param name="destination">输出缓冲。</param>
    /// <param name="truncated">输出是否因缓冲不足而截断。</param>
    public static int Mine(
        ReadOnlySpan<PlanAdvantageLabel> labels,
        float minRegret,
        Span<PlanCounterExample> destination,
        out bool truncated)
    {
        truncated = false;
        if (labels.IsEmpty || destination.IsEmpty)
            return 0;
        if (!(minRegret > 0f))
        {
            throw new ArgumentOutOfRangeException(
                nameof(minRegret), minRegret,
                "A counter-example threshold must be positive; otherwise every non-optimal pick counts.");
        }

        // 按 (状态键, 目标) 分组：同一帧上比动作，不同帧之间没有可比性。
        var groups = new Dictionary<(long StateKey, PlanTarget Target), (int Best, float BestAdvantage)>();

        for (var index = 0; index < labels.Length; index++)
        {
            var label = labels[index];
            var advantage = label.Advantage;
            if (float.IsNaN(advantage))
                continue;

            var key = (label.StateKey, label.Target);
            if (!groups.TryGetValue(key, out var current) || advantage > current.BestAdvantage)
                groups[key] = (label.ActionId, advantage);
        }

        var written = 0;
        for (var index = 0; index < labels.Length; index++)
        {
            var label = labels[index];
            var advantage = label.Advantage;
            if (float.IsNaN(advantage))
                continue;

            if (!groups.TryGetValue((label.StateKey, label.Target), out var best))
                continue;

            // 被选的就是最优 ⇒ 不是反例。
            //
            // **这一行在当前判据下是冗余的**（第七次变异 C3 存活，我复核确认）：
            // 阈值必须 &gt; 0，而最优动作的后悔值恒为 0，所以下面那行 `regret &lt; minRegret`
            // 一定会把它滤掉。删掉这里不会改变任何行为。
            //
            // 保留它是为了**表达意图**：`regret == 0` 恰好经过阈值过滤是巧合的结果，
            // 而"最优不是反例"是一条独立于阈值的语义。若将来阈值允许为 0
            // （或改成别的判据），这行会变成唯一挡住它的东西。
            // 换句话说：它不是靠测试守住的，是靠"阈值必须为正"那条不变量守住的——
            // 而那条不变量**有**测试（`ANonPositiveThresholdIsRejected`）。
            if (label.ActionId == best.Best)
                continue;

            var regret = best.BestAdvantage - advantage;
            if (regret < minRegret)
                continue;

            if (written >= destination.Length)
            {
                truncated = true;
                break;
            }

            destination[written++] = new PlanCounterExample(
                StateKey: label.StateKey,
                AtMs: label.AtMs,
                ChosenActionId: label.ActionId,
                BestActionId: best.Best,
                ChosenAdvantage: advantage,
                BestAdvantage: best.BestAdvantage,
                Target: label.Target);
        }

        return written;
    }

    /// <summary>
    /// 按后悔值**从大到小**排序（原地）。回灌顺序就是采集顺序，而"错得最狠的先采"
    /// 是这条流水线存在的意义；按输入顺序采会把预算摊平。
    /// </summary>
    public static void SortByRegretDescending(Span<PlanCounterExample> examples) =>
        examples.Sort(static (left, right) =>
        {
            var l = left.Regret;
            var r = right.Regret;
            // NaN 排到最后：读不出的反例不该占据采集队列的头。
            if (float.IsNaN(l))
                return float.IsNaN(r) ? 0 : 1;
            if (float.IsNaN(r))
                return -1;
            return r.CompareTo(l);
        });
}
