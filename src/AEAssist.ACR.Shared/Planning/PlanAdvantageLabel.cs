namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一条优势标签**：同一个状态下、某一个候选动作的 <c>A(s, a) = r + V(s') − V(s)</c>。
///
/// <para>
/// 它是 P4 第一条（"先实现正确 V/优势标签与表示，再选择函数类"）里"优势标签"那一半。
/// <c>V</c> 侧由 <c>BardExactValue</c> 承担；本类型负责把**一个动作选择的后果**记成可训练的量。
/// </para>
/// <para>
/// <b>为什么不用 <c>Q</c> 而用 <c>A</c>。</b> 同一帧上状态主项 <c>V(s)</c> 对所有候选相同，
/// 于是 <c>argmax_a A(s,a) = argmax_a Q(s,a)</c>；而 <c>A</c> 有一个 <c>Q</c> 没有的性质：
/// <c>max_a A(s,a) = 0</c>。那是一条**可机械检查**的自洽判据——若某个状态上
/// 最大优势不为 0，说明 <c>V</c> 与动作集合不自洽（<c>V</c> 不是这些 <c>Q</c> 的最大值）。
/// 用 <c>Q</c> 时同样的错误只表现为"整体偏高一个数"，看不出是哪一侧错了。
/// </para>
/// <para>
/// <b>本类型必须能区分三件事</b>（契约 <c>planner-v1.md</c> "同状态动作比较可学优势或 pairwise 排序，
/// 但动作身份、资源变化、状态后果必须可区分"）：
/// </para>
/// <list type="bullet">
/// <item><description><b>动作身份</b>：<see cref="ActionId"/> + <see cref="ActionKind"/>；</description></item>
/// <item><description><b>目标</b>：<see cref="Target"/>（带生命周期身份的 <see cref="PlanTargetId"/>，
/// 所以"同动作、不同目标"是两个不同的选择）；</description></item>
/// <item><description><b>状态后果</b>：<see cref="Consequence"/>——这一发把状态变成了什么。</description></item>
/// </list>
/// <para>
/// 三者都进标签而不是留给调用方自己记得比：只存一个 <see cref="Advantage"/> 的标签无法回答
/// "这个值属于哪个选择"，而训练要的正是"在状态 <c>s</c> 上选 <c>a</c> 比选别的多赚多少"。
/// </para>
/// </summary>
public readonly record struct PlanAdvantageLabel(
    // 被标注状态的状态键（与 `PlanTeacherLabel.StateKey` 同一口径，用于对齐样本）。
    long StateKey,
    // 打分时刻（战斗毫秒，绝对时刻）。
    long AtMs,
    // 动作身份：机制侧动作 id。
    int ActionId,
    // 动作身份：动作种类（GCD / oGCD / 道具 / 药水 / 等待）。
    PlanActionKind ActionKind,
    // 目标形式与身份。**同动作不同目标必须可区分**，所以它进标签。
    PlanTarget Target,
    // 这一发的即时收益 `r(s, a)`；读不到为 `NaN`。
    float Reward,
    // 后继状态的价值 `V(s')`；读不到为 `NaN`。
    float NextValue,
    // 打分状态的价值 `V(s)`；读不到为 `NaN`。
    float Value)
{
    /// <summary>
    /// 优势值 <c>A = r + V(s') − V(s)</c>。任一分量读不到就是 <see cref="float.NaN"/>。
    ///
    /// <para>
    /// <b>不把缺失的分量当 0。</b> 契约要求"未知不是零"：把读不到的 <c>V(s')</c> 当 0 会让
    /// 每一个后继不可估的动作都得到一个巨大的负优势，而它在读数上只是"这个动作不太好"——
    /// 于是模型会稳定地避开那些恰好没算出来的动作，而不是避开真正差的动作。
    /// </para>
    /// </summary>
    public readonly float Advantage => float.IsNaN(Reward) || float.IsNaN(NextValue) || float.IsNaN(Value)
        ? float.NaN
        : Reward + NextValue - Value;

    /// <summary>
    /// 这份标签能不能当训练目标。
    ///
    /// <para>
    /// <b>不拿 <see cref="Target"/> 是否为零值当判据。</b> 我第一版写的是
    /// <c>!Target.Equals(default(PlanTarget))</c>，而 <see cref="PlanTarget.Self"/> **本身就是零值**
    /// ——于是每一条"以自己为目标"的标签都被判成不可用，而那正是诗人域里最多的一类。
    /// 这是本仓已经定性过的那个错误：**以自己为目标是一个真实的目标，不是"没有目标"**。
    /// 判断"这份标签有没有意义"只需要看优势值算不算得出来。
    /// </para>
    /// </summary>
    public readonly bool IsUsable => !float.IsNaN(Advantage);

    /// <summary>
    /// 这一发把状态变成了什么。
    ///
    /// <para>
    /// 它是"状态后果"那一维的载体：两个动作可以有相同的动作身份前缀（同 id 不同分支？不存在）
    /// 或相同的即时收益，但把状态带向不同的地方。**优势值本身已经含了后果**
    /// （<c>V(s')</c> 就是在度量后果），所以这一格不是用来算优势的，而是用来让
    /// "同收益、不同后果"的一对选择在**表示**上可区分——见 <see cref="Describe"/>。
    /// </para>
    /// </summary>
    public PlanAdvantageConsequence Consequence { get; init; }

    /// <summary>这份标签凭什么可信。</summary>
    public PlanEvidenceLevel EvidenceLevel { get; init; } = PlanEvidenceLevel.Oracle;

    /// <summary>生成它的教师预算（节点数）；0 表示未记录。</summary>
    public int TeacherNodeBudget { get; init; }

    /// <summary>
    /// 一行可读描述（不含中文，符合 AEAS0001）。数值走不变文化，跨区域设置必须逐字节一致。
    /// </summary>
    public string Describe()
    {
        var target = Target.IsEnemy
            ? string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"target={Target.Kind}#{Target.Enemy.LifecycleOrdinal}/{Target.Enemy.ObjectId}")
            : $"target={Target.Kind}";
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"a={ActionId}/{ActionKind} {target} r={Reward:F2} v'={NextValue:F2} v={Value:F2} adv={Advantage:F2}");
    }

    /// <summary>
    /// **同一个状态上，优势的最大值必须是 0**（<c>max_a A(s,a) = 0</c>）。
    ///
    /// <para>
    /// 它是 <c>A = Q − V</c> 且 <c>V = max_a Q</c> 的直接推论，也是"这份优势标签是否与
    /// <c>V</c> 自洽"的**唯一**可机械检查的判据。全部候选都读不出时返回 <see cref="float.NaN"/>
    /// ——"没算出来"与"最大优势确实为 0"是两件事。
    /// </para>
    /// <para>
    /// 任一候选的优势读不出（`NaN`）时**不参与取最大**，也不把结果压成 0：
    /// 拿一个不完整的集合去判"最大是 0"会给出假自洽，而假自洽比不自洽更难发现。
    /// </para>
    /// </summary>
    public static float MaxAdvantage(ReadOnlySpan<PlanAdvantageLabel> labels)
    {
        var best = float.NaN;
        for (var index = 0; index < labels.Length; index++)
        {
            var value = labels[index].Advantage;
            if (float.IsNaN(value))
                continue;
            if (float.IsNaN(best) || value > best)
                best = value;
        }

        return best;
    }
}

/// <summary>
/// 一个动作选择的**状态后果**：它把状态带到哪里。
///
/// <para>
/// 它存在是为了让"同收益、不同后果"的一对动作在<strong>表示</strong>上不同形
/// （验收契约 <c>planner-acceptance-v1.md</c> §2.2 的编码碰撞硬判据）。
/// </para>
/// <para>
/// 字段刻意是**离散且可逐位比较**的整数/键：浮点后果会让"同一后果"因为表示误差变成两个，
/// 而碰撞检测需要的是"这两个选择是不是同一件事"这个问题有唯一答案。
/// </para>
/// </summary>
public readonly record struct PlanAdvantageConsequence(
    // 后继状态的状态键（0 = 没算）。
    long NextStateKey,
    // 这一发生效后，目标身上状态的条数变化（正=新挂了状态，负=掉了状态）。
    int TargetStatusDelta,
    // 这一发生效后，自己身上状态的条数变化。
    int SelfStatusDelta,
    // 这一发生效后，量谱槽位的变化条数（挂/掉）。
    int GaugeSlotDelta,
    // 这一发用掉的资源（动作事实表的 ResourceCost，未变则为 0）。
    uint ResourceSpent)
{
    /// <summary>没有记录后果（"没算"与"确实什么都没变"是两件事，用 <see cref="IsKnown"/> 区分）。</summary>
    public static PlanAdvantageConsequence Unknown { get; } = new(0, 0, 0, 0, 0);

    /// <summary>后果是否被记录过（状态键非 0）。</summary>
    public readonly bool IsKnown => NextStateKey != 0;
}
