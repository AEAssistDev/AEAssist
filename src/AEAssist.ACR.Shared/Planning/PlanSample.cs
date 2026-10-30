namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一条训练样本/候选记录：状态 + 候选动作 + 两个标签量 + 可行性 + 证据等级 +
/// 教师预算 + 视界 + 随机场景（<c>docs/contracts/planner-v1.md</c> "样本与产物"）。
///
/// <para>
/// 契约逐项要求："样本至少记录：状态、环境、契约、候选动作/目标/时间、<c>ReturnToGo</c>、
/// <c>TerminalValue</c>、可行性、教师预算、视界、随机场景（含 seed 与配对组标识）、证据等级"。
/// 这个类型就是那份清单的可编译形式——**类型在 P0 冻结，填写要等 P3 的教师**。
/// </para>
/// <para>
/// <b>为什么标签量是两个独立字段而不是一个"收益"</b>：
/// <see cref="ReturnToGo"/> 是训练标签（从这一刻起沿最优续解还能拿多少），
/// <see cref="TerminalValue"/> 是截断补偿（视界之外还剩多少）。
/// 混成一个数会让"这一把打得远不远"与"这一刻价值高不高"再也分不开，
/// 而标签算术 <c>ReturnToGo(s) − ReturnToGo(s') = r</c> 恰恰只在两者分开时才成立。
/// </para>
/// <para>
/// <b>未知不是零</b>：两个标签量在样本里允许是 <c>NaN</c>（教师没跑/不可达），
/// 但那时 <see cref="HasLabels"/> 会为假，训练侧不得把它当成 0 参与拟合。
/// </para>
/// </summary>
public sealed class PlanSample
{
    /// <summary>构造一条样本（P3 教师与离线管道用它；字段全部由调用方给出，不做静默补齐）。</summary>
    public PlanSample(
        in PlannerState state,
        ReadOnlyMemory<PlanAction> candidates,
        ReadOnlyMemory<long> candidateAtMs,
        float returnToGo,
        float terminalValue,
        bool isFeasible,
        int teacherNodeBudget,
        long horizonMs,
        PlanStochasticScenario stochasticScenario,
        PlanEvidenceLevel evidenceLevel,
        ReadOnlyMemory<PlanConstraint> constraints = default,
        PlanEpisodeTermination termination = PlanEpisodeTermination.Unknown)
    {
        State = state;
        Candidates = candidates;
        CandidateAtMs = candidateAtMs;
        ReturnToGo = returnToGo;
        TerminalValue = terminalValue;
        IsFeasible = isFeasible;
        TeacherNodeBudget = teacherNodeBudget;
        HorizonMs = horizonMs;
        StochasticScenario = stochasticScenario;
        EvidenceLevel = evidenceLevel;
        Constraints = constraints;
        Termination = termination;
    }

    /// <summary>决策时刻的状态快照。</summary>
    public PlannerState State { get; }

    /// <summary>当时的候选动作（来自同一个 <see cref="IPlanningKernel.CandidateActions"/> 域）。</summary>
    public ReadOnlyMemory<PlanAction> Candidates { get; }

    /// <summary>
    /// 每个候选的可用时刻（与 <see cref="Candidates"/> 等长、同序），且**非降**：
    /// 同一刻可以并列多个候选（两发 oGCD 同时就绪），但顺序不能回退。
    /// 回退意味着"候选动作/时间"这一对不再是同一个时刻的配对，<see cref="Validate"/> 会拒收。
    /// </summary>
    public ReadOnlyMemory<long> CandidateAtMs { get; }

    /// <summary>当时的契约快照（约束集内容；用于复盘"为什么这个候选被禁"）。</summary>
    public ReadOnlyMemory<PlanConstraint> Constraints { get; }

    /// <summary>训练标签：从这一刻起沿最优续解还能拿到的收益。算不出时为 NaN。</summary>
    public float ReturnToGo { get; }

    /// <summary>截断补偿：视界之外还剩多少价值。不可达时为 NaN。</summary>
    public float TerminalValue { get; }

    /// <summary>这一时刻是否存在可行续解。</summary>
    public bool IsFeasible { get; }

    /// <summary>教师搜索的节点预算（"教师的证据有多强"必须可核对，不能只写等级）。</summary>
    public int TeacherNodeBudget { get; }

    /// <summary>视界终点（毫秒）。</summary>
    public long HorizonMs { get; }

    /// <summary>随机场景（seed + 配对组标识）。</summary>
    public PlanStochasticScenario StochasticScenario { get; }

    /// <summary>证据等级（Oracle / HighBudgetTeacher / Model / Heuristic）。</summary>
    public PlanEvidenceLevel EvidenceLevel { get; }

    /// <summary>
    /// **这条样本的续跑为什么停下来**（真实终局 vs 截断）。
    ///
    /// <para>
    /// 与 <see cref="EvidenceLevel"/> 正交，两者都要有：等级说"搜索多可信"，
    /// 本字段说"视界之外还有没有未来"。一次把窗口钉在战斗终点之前的穷举两者都正常，
    /// 而它的 <see cref="TerminalValue"/> 是"我算到这儿为止"——没有本字段就无法分辨。
    /// </para>
    /// <para>
    /// 具名位置参数带默认值（<see cref="PlanEpisodeTermination.Unknown"/>）而不是
    /// 具名 <c>init</c> 属性：它和 <see cref="EvidenceLevel"/> 属于同一组"这条样本凭什么"的
    /// 元数据，而 <see cref="Validate"/> 要在同一处查它们的一致性。
    /// 默认值仍然是"不知道"，不是"战斗打完了"。
    /// </para>
    /// </summary>
    public PlanEpisodeTermination Termination { get; }

    /// <summary>
    /// 两个标签量是否都可读。**有一个是 NaN 就只能一起不用**：单独用其中一个会把
    /// "还没有末端估值"的样本当成"末端确实为零"来拟合。
    /// </summary>
    public bool HasLabels => !float.IsNaN(ReturnToGo) && !float.IsNaN(TerminalValue);

    /// <summary>
    /// 自检：数据形状是否自洽。返回 null 表示一致，否则返回问题描述。
    /// 这是"样本形状在 P0 冻结"的可执行部分——形状错了要在写入数据集之前就红。
    ///
    /// <para>
    /// "候选取值"这一项查两件事，两件事有各自的措辞：每个候选时刻都必须是已知时刻
    /// （不是 <see cref="PlannerClock.UnknownMs"/>），且整串按记录顺序**非降**
    /// （允许相等、不允许回退，理由见 <see cref="CandidateAtMs"/>）。
    /// </para>
    /// </summary>
    public string? Validate()
    {
        if (Candidates.Length != CandidateAtMs.Length)
            return "candidate times must match candidates one to one";

        // **空候选集不是"自洽"，是"没填"。**
        //
        // P3 第四次评审 N4：原来只查"两个数组长度相等"，于是 `0 == 0` 静默通过，
        // 而契约要求样本记录"候选动作/目标/时间"。三个维度结构性为空、
        // `samples=8` 看起来却像齐了——这正是"读数看起来合理"的最坏形态。
        if (IsFeasible && Candidates.IsEmpty)
            return "a feasible sample must record the candidate domain the teacher saw";
        if (!PlannerClock.IsKnown(HorizonMs))
            return "sample horizon must be a known instant";
        if (TeacherNodeBudget < 0)
            return "teacher budget must not be negative";
        if (EvidenceLevel == PlanEvidenceLevel.Oracle && !IsFeasible)
            return "an oracle sample must state whether a feasible plan exists";

        // **`Oracle` 证据等级必须知道自己的窗口是怎么结束的。**
        //
        // 计划 §7.1 第 3 条禁止"预算截止当成终局"。等级与终止档是两维，
        // 但一维是 `Oracle`（"这个标签是精确搜索得到的"）而另一维是 `Unknown`
        // （"不知道窗口在哪结束"）时，下游没有依据判断末端那笔 0 该不该当"没有未来"。
        // 这不是在降级证据，而是在要求这条精确性**有出处**。
        if (EvidenceLevel == PlanEvidenceLevel.Oracle && !Termination.IsKnown())
            return "an oracle sample must state how its window ended";

        // **声称真终局的样本，末端补偿必须是零。**
        //
        // 反过来读就是 R4.1 要挡的那件事：一条 `Termination = CombatEnded` 而
        // `TerminalValue` 非零的样本自相矛盾——战斗都结束了，之后不可能还有收益。
        // 而更常见的方向（截断却带 0 终值）**不在这里拦**：战斗有可能正好在窗口内结束，
        // 那种 0 是真的。所以只拦得住"声称终局却说还有未来"这一种，
        // 另一种靠 `Termination` 自己如实标注 + 下游读 `IsTerminalSample`。
        if (IsFeasible && Termination.IsTerminal() && !float.IsNaN(TerminalValue) && TerminalValue != 0f)
            return "a terminal sample must not carry a non-zero future value";
        // **`ReturnToGo` 必须可读；`TerminalValue` 允许"未知"。**
        //
        // P3 第五次评审 B2：原来只查 `HasLabels`（两个都要可读）。
        // 而 `TerminalValue` 是"从末端到**战斗终点**的期望收益"——
        // 当终点远在视界之后时，内核的既定立场就是返回 `NaN`（精确 V 要解整个 MDP）。
        //
        // 我上一版为了让样本"齐"，把 `CombatEndMs` 钉在视界上，
        // 于是 `TerminalValue` 恒走"越过终点 ⇒ 0"分支——
        // **那正是 §10.3 点名禁止的"短视界加零终值"**。
        //
        // 所以判据改成：可行样本必须有 `ReturnToGo`；`TerminalValue` 读不出就是 `NaN`，
        // 那是如实读数，不是缺陷。
        if (float.IsNaN(ReturnToGo) && IsFeasible)
            return "a feasible sample must carry a ReturnToGo label";

        // 两件事分开查、分开报，因为它们修法不同：未知时刻要回去问时钟，乱序要回去查教师的
        // 记录顺序。同一个字符串会让这两种缺陷在日志里再也分不开。
        for (var index = 0; index < CandidateAtMs.Length; index++)
        {
            if (!PlannerClock.IsKnown(CandidateAtMs.Span[index]))
                return string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"candidate time at index {index} must be a known instant, not the unknown sentinel");
        }

        // 关系是**非降**而不是严格递增：候选时刻是"这个候选什么时候能打"，
        // 同一刻可以有多个候选（两发 oGCD 同时就绪、一个 GCD 加一个药水），
        // 严格递增会把这种完全合法的并列判成错。重复允许，回退不允许。
        for (var index = 1; index < CandidateAtMs.Length; index++)
        {
            var previous = CandidateAtMs.Span[index - 1];
            var current = CandidateAtMs.Span[index];
            if (current < previous)
                return string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"candidate times must be non-decreasing: index {index} ({current} ms) is earlier than index {index - 1} ({previous} ms)");
        }

        return null;
    }

    /// <summary>
    /// 一条可读摘要（不含中文，符合 AEAS0001；数值走不变文化以保持逐字节确定）。
    /// </summary>
    public string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"evidence={EvidenceLevel} feasible={IsFeasible} candidates={Candidates.Length} returnToGo={ReturnToGo:R} terminal={TerminalValue:R} budget={TeacherNodeBudget} horizon={HorizonMs} seed={StochasticScenario.Seed} pairing={StochasticScenario.PairingId}");
}
