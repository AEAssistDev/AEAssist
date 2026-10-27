namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// oracle 搜索读数：在 <see cref="PlanSearchStatistics"/> 之上，记下"哪一个自身上限曾经剪掉过分支"。
///
/// <para>
/// 契约（<c>docs/contracts/planner-acceptance-v1.md</c> §2.1）要求：oracle **任何一种自身上限
/// （节点预算、动作数、等待数、推进数、候选缓冲）撞到，就不能再用它证明最优或证明不可行**。
/// 只记一个 <see cref="PlanSearchStatistics.BudgetReached"/> 是不够的——
/// "动作数上限剪掉了分支"与"节点预算用完"是两种不同的截断，而两者都让"穷举完成"这句话不成立。
/// </para>
/// <para>
/// <b>为什么要单独一个类型而不是往 <see cref="PlanSearchStatistics"/> 里加字段</b>：
/// 后者是通用搜索读数（近似求解器也报它），<c>CapReached</c> 是 oracle 自证能力的唯一凭据。
/// 混在一起会让"这次搜索触顶了吗"与"这个 oracle 的最优性被证明了吗"变成同一个问题的两种说法。
/// </para>
/// </summary>
public readonly record struct PlanOracleStatistics(
    // 通用搜索读数。
    PlanSearchStatistics Search,
    // 动作数 / 等待数 / 候选缓冲 / 计划长度这几路上限里有任何一路剪过分支。
    // 名字带 ByLimits 是为了说清它**只是这几路的读数**：推进剪枝在 AdvanceCapPrunes 里单独记，
    // 两者由下面的 CapReached 合并。合并放在属性里而不是靠调用方记得相加——
    // "记得相加"这种约定迟早会漏掉一次，而漏掉的那一次会让被剪过的搜索自称最优。
    bool CapReachedByLimits,
    // 因动作数上限被剪掉的分支数。
    int ActionCapPrunes,
    // 因等待数上限被剪掉的分支数。
    int WaitCapPrunes,
    // 因候选缓冲不够（内核自报域截断，或缓冲被写满）而丢掉的候选数。
    int BufferPrunes,
    // 因计划长度上限被剪掉的分支数。与候选缓冲是**两个**上限，分开记。
    int PlanLengthPrunes)
{
    /// <summary>
    /// 因推进上限被剪掉的分支数。**具名 init 属性、默认 0**：它在位置参数之外加，
    /// 因为位置参数一改，按旧形状编译的调用方（含反序列化与解构）就会在运行期对不上。
    ///
    /// <para>
    /// 推进步骤不是动作，所以它不占 <see cref="PlanOracleLimits.MaxActions"/> /
    /// <see cref="PlanOracleLimits.MaxWaits"/> 的额度；但它仍然要有上限（否则"一直往下一个事件跨"
    /// 可以无限展开而不可观测），那条上限是"总步数不超过动作数 + 等待数"。
    /// 撞到它同样是一次真实截断，因此必须进 <see cref="CapReached"/>。
    /// </para>
    /// </summary>
    public int AdvanceCapPrunes { get; init; }

    /// <summary>
    /// 走到过、但**分数读不出来**（<c>NaN</c>）的末端数。**具名 init 属性、默认 0**：
    /// 与 <see cref="AdvanceCapPrunes"/> 同一个理由——位置参数一改，按旧形状编译的调用方会对不上。
    ///
    /// <para>
    /// 为什么它必须被看见：一个末端"读不出分数"意味着那条完整路径**没有被评估过**，
    /// 而不是"它不存在"或"它更差"。于是两句话同时失去依据——"最优已证明"（有一条分支从没被比较过）
    /// 与"穷举完成却无解"（我们并不知道那条分支是否可行）。把它压成 0 或干脆不记，
    /// 会让一次"所有末端都读不出数"的搜索在读数上与一次干净的穷举完全同形，而结论已经在骗人。
    /// </para>
    /// </summary>
    /// <summary>
    /// 联合支持方案检查是否撞到过它自己的上限。**具名 init 属性、默认 false**：
    /// 位置参数一改，按旧形状编译的调用方会在运行期对不上。
    ///
    /// <para>
    /// 撞到它意味着"我没算完那项覆盖检查"，于是"没有联合支持方案"这句话不成立——
    /// 它必须进 <see cref="CapReached"/>，让 <see cref="OptimalityProven"/> 自动收紧。
    /// 漏掉这一路，被剪断的支持检查会让 oracle 继续自称最优。
    /// </para>
    /// </summary>
    /// <summary>
    /// 冲突检测是否撞到过它自己的容量。**具名 init 属性、默认 false。**
    ///
    /// <para>
    /// 撞到它意味着"我只看到这么多冲突"，而"只有这么多"是另一句话。
    /// 它必须进 <see cref="CapReached"/>：否则一次被剪断的冲突检测会让
    /// "没有冲突"这个结论建立在没看完的清单上。
    /// </para>
    /// </summary>
    public bool ConstraintConflictTruncated { get; init; }
    /// <summary>
    /// 联合支持方案检查的**结论**（`NotChecked` / `Reachable` / `GreedyFailed` / `Indeterminate`）。
    ///
    /// <para>
    /// 为什么它必须出现在 oracle 读数里（评审 N7）：这个检查的返回值在 <see cref="PlanOracle.Solve"/>
    /// 里曾被 `out _` 丢弃，于是 `GreedyFailed`（"算完了、这个贪心没找到"）在结果物上
    /// **完全不可见**——既不进截断、也不进证据。而它与 `Indeterminate` 的处置不同：
    /// 前者该换算法，后者该加预算。压成"没有方案"会让调用方分不清该做哪件事。
    /// </para>
    /// <para>
    /// 它**不参与** <see cref="OptimalityProven"/>：本检查不证明最优，它只回答"联合够不够用"。
    /// </para>
    /// </summary>
    public PlanSupportVerdict SupportVerdict { get; init; }
    public bool SupportCheckTruncated { get; init; }
    public int UnscoredTerminals { get; init; }

    /// <summary>
    /// **搜索内部实际用于排序的那个分数**；没报过就是 <c>NaN</c>（"不知道"）。
    ///
    /// <para>
    /// 为什么要把它抬出来：oracle 有**两个**分数，一个是搜索内部用来比大小的局部变量，
    /// 一个是 <see cref="PlanRewardBreakdown.Score"/> 重算出来报给上层的数。
    /// 两者本应恒等，但它们写在两个地方；于是"只在其中一处多加一项"这种错误
    /// 既不会让报告数字变形，也不会让任何断言失败——它只是让搜索去挑错的分支。
    /// 这类"两个值本该是同一个"的裂缝在本项目里已经出过很多次，治法是让它可观测。
    /// </para>
    /// <para>
    /// 它不参与任何判定（不进 <see cref="CapReached"/> 也不进 <see cref="OptimalityProven"/>），
    /// 只是一格读数，用来让"搜索用的分数"与"报出去的分数"的相等关系能被测试钉住。
    /// </para>
    /// <para>
    /// <b>"没报"必须是 <c>NaN</c>，而这条不变式由类型自己守，不交给调用方。</b>
    /// 有两个坑同时要避开：
    /// </para>
    /// <list type="number">
    /// <item><description>
    /// 这是个 <c>readonly record struct</c>，<c>default</c> 与 <c>new()</c> **不执行**初始化器，
    /// 所以写 <c>= float.NaN</c> 在 <c>default</c> 上会静默给出 0——读起来像"按 0 分排的"。
    /// </description></item>
    /// <item><description>
    /// 但**再加一个可写的"报没报过"布尔同样不行**：两个字段就允许互相矛盾，
    /// <c>default with { HasRankedScore = true }</c> 能把"未知读成 0"重新造出来。
    /// </description></item>
    /// </list>
    /// <para>
    /// 所以：<c>HasRankedScore</c> 是**只读计算属性**（没有 init，外部无法单独改它），
    /// 唯一能改状态的入口是 <see cref="RankedScore"/> 的 init——它见 <c>NaN</c> 就原样退回，
    /// 让整个结构体保持与 <c>default</c> 逐位相同。于是"没报"只有一种编码（全零），
    /// 两份同为"没报"的读数连 <c>Equals</c> 与哈希都相等，而"真的报了 0 分"靠布尔位分开。
    /// </para>
    /// </summary>
    public float RankedScore
    {
        get => _hasRankedScore ? _rankedScore : float.NaN;
        init
        {
            // NaN 意味着"没报"：什么都不写，保持全零编码。
            // 这样 `default`、`new()`、`{ RankedScore = float.NaN }` 三者逐位相同，
            // 不会出现"可观测上完全一样、Equals 却说不等"的两种表示。
            if (float.IsNaN(value))
                return;
            _rankedScore = value;
            _hasRankedScore = true;
        }
    }

    /// <summary>
    /// 是否报告过排序分数（即 <see cref="RankedScore"/> 不是 <c>NaN</c>）。
    ///
    /// <para>
    /// **只读计算属性、没有 init**：调用方无法把它与值写成互相矛盾的组合。
    /// 唯一的状态入口是 <see cref="RankedScore"/> 的 init，而它自己维护这条不变式。
    /// </para>
    /// </summary>
    public bool HasRankedScore => _hasRankedScore;

    // 唯一状态：一个 0 也是合法分数的值 + 一个"报过"位。
    // 两者只由 RankedScore 的 init 一起写，所以不存在"位真值为 NaN"或"位假值非零"。
    private readonly float _rankedScore;
    private readonly bool _hasRankedScore;

    /// <summary>
    /// **是否有任何一种自身上限剪掉过分支**。推进剪枝也算在内：把它排除在外，
    /// 会让"推进被砍掉一半"的搜索仍然自称最优或自称穷举完成，那正是本字段要防的形状。
    /// </summary>
    public bool CapReached => CapReachedByLimits || AdvanceCapPrunes > 0 || SupportCheckTruncated || ConstraintConflictTruncated;

    /// <summary>
    /// **最优性是否被证明**：找到了可行解，且没有任何上限剪掉过分支，且没有任何一端的分数读不出来。
    /// 只有它为真时，oracle 的收益才可以被当成最优值参与 gap 计算。
    ///
    /// <para>
    /// <see cref="UnscoredTerminals"/> 一栏是"没被评估过的分支"，它和"被剪掉的分支"对最优性的伤害
    /// 一模一样：两者都让"没有更好的解"这句话缺一块。区别只在原因（上限 vs 读不出估值），
    /// 而结论不能因为原因不同就放宽。
    /// </para>
    /// </summary>
    public bool OptimalityProven =>
        Search.BudgetReached == false && CapReached == false && UnscoredTerminals == 0;

    /// <summary>
    /// 是否有任何一种截断发生过（诊断用的一行判断）。
    /// 读不出分数的末端也算：它不是"上限"，但同样让"整个域都走完并评估过了"不成立。
    /// </summary>
    public bool AnyTruncation => Search.BudgetReached || CapReached || UnscoredTerminals > 0;
}
