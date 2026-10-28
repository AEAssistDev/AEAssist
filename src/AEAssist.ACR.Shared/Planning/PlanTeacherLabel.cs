namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **教师标签**：一个状态上的 <c>ReturnToGo</c> 估计，**带上它是怎么来的**。
///
/// <para>
/// 契约把 <c>TerminalValue</c> 与 <c>ReturnToGo</c> 定义为"同一个函数作用在不同的参上"
/// （前者作用在视界末端、后者作用在被标注的那个状态）。而那个函数是**从该状态到终点的
/// 期望收益**——精确值要解整个 MDP，内核不提供（`BardPlanningKernel.EstimateReturnToGo`
/// 因此返回 `NaN`，那个立场是对的）。
/// </para>
/// <para>
/// 教师层的职责就是**用高预算搜索去近似那个值**，而它的第一纪律是
/// "**不声称教师值就是 V\***"（计划 §模块表的原话）。所以这个类型把
/// **可信度与来源**和数值放在一起，而不是只返回一个 <c>float</c>：
/// 一个 `return 123.4f` 无法区分"搜完了、已证明最优"与"预算用完了、这是半条路"。
/// </para>
/// </summary>
public readonly record struct PlanTeacherLabel(
    // 被标注的状态的缓存键（用于对齐样本，不用于判等）。
    long StateKey,
    // 标注时刻（战斗毫秒）。
    long AtMs,
    // `ReturnToGo` 的估计值；不可用为 `NaN`（"没算出来"≠"未来收益是零"）。
    float ReturnToGo,
    // **这份标签凭什么可信**。
    PlanTeacherConfidence Confidence,
    // 搜索展开的节点数（可复核性：同一个问题重跑应该得到同一量级）。
    int ExpandedNodes,
    // 找到的可执行轨迹长度（0 = 没找到轨迹）。
    int StepCount)
{
    /// <summary>
    /// 标签**自己那条**可执行轨迹。
    ///
    /// <para>
    /// 评审 P3-1：`PlanTeacher.Label` 拿到 `steps` 只用来填 <see cref="StepCount"/> 然后**丢弃**，
    /// 于是做 null-test 的时候要**再调一次 `PlanOracle.Solve`**——
    /// "被验证的轨迹"与"生成标签的轨迹"成了两个来源。
    /// 那不但浪费一次搜索（教师本来就很贵），更要紧的是：
    /// **它让"这条标签的轨迹能重放出这条标签的数值"这句话不再是一个可核对的命题。**
    /// </para>
    /// <para>
    /// 具名 `init` 属性、不占位置参数：位置参数一改，按旧形状编译的调用方会在运行期对不上。
    /// 默认空数组（"没带轨迹"），`Unusable` 标签就是这一档。
    /// </para>
    /// </summary>
    public PlanStep[] Trajectory { get; init; } = [];

    /// <summary>
    /// 这份标签的 <see cref="ReturnToGo"/> **是不是真的价值估计**（而不只是轨迹的累计奖励）。
    ///
    /// <para>
    /// P3 第三次评审 B2：真实诗人域上 `ReturnToGo` 逐位等于累计奖励——
    /// `HorizonScore(末端, 末端)` 按定义恒 0，`TerminalValue` 因战斗终点远在末端之后而返回 `NaN`。
    /// 于是那个数**不是** "从该状态出发的期望收益"，只是"这条轨迹已经赚到的"。
    /// </para>
    /// <para>
    /// 这个字段存在的理由是**让下游能分辨**。一个 `IsUsable` 为真、数值有限、
    /// 却没有一格读数提示"它不是 ReturnToGo"的标签，比一个明确报错的标签更危险——
    /// 后者会被发现，前者会被当成训练目标。
    /// </para>
    /// <para>
    /// <b>它是计算出来的，不是声明的。</b> P3 第五次评审 N3 指出：`PlanTeacher.Label`
    /// 原来写死 `IsValueEstimate = true`，而真实域实测 `rtt − cum ≡ 0`
    /// （h=600/1800/5000/20000 全部 delta=0）——**那是一个虚假声明**。
    /// </para>
    /// <para>
    /// 根因是恒等式：标签末端必然 `NowMs == horizon` ⇒ `HorizonScore = 0`；
    /// 而 `HorizonOf` 把 `CombatEndMs` 收紧到视界 ⇒ `TerminalValue = 0`。
    /// 两项之和恒为 0，所以 `ReturnToGo` 就是累计奖励。
    /// </para>
    /// <para>
    /// 所以判据只能从**数值**来：两项估值之和是否真的非零。
    /// 声明式布尔永远可能说谎，而"估值为 0"是一个可核对的事实。
    /// </para>
    /// </summary>
    public bool IsValueEstimate { get; init; }

    /// <summary>
    /// 用**已知的估值分量**构造一份标签，并据此决定 <see cref="IsValueEstimate"/>。
    ///
    /// <para>
    /// 生成方不再有机会"声称"它是价值估计——只能把两个估值分量交出来。
    /// 任一分量读不出（`NaN`）或两者之和为 0 时，它就是"轨迹的累计奖励"。
    /// </para>
    /// </summary>
    public static bool ComputeIsValueEstimate(float cumulativeReward, float horizonScore, float terminalValue) =>
        !float.IsNaN(horizonScore)
        && !float.IsNaN(terminalValue)
        && Math.Abs(horizonScore) + Math.Abs(terminalValue) > 0f;

    /// <summary>这份标签能不能当训练目标。</summary>
    public readonly bool IsUsable => !float.IsNaN(ReturnToGo) && Confidence != PlanTeacherConfidence.Unusable;

    /// <summary>
    /// 这份标签**能不能做 null-test**：可用，且真的带着轨迹。
    ///
    /// <para>
    /// 单独一个判据而不是让调用方自己查 `Trajectory.Length > 0`：
    /// "能训练"与"能自证"是两件事——一条 `BudgetLimited` 标签可以进训练，
    /// 但它若没带轨迹就无法被重放核对。压成一个布尔会让后者静默消失。
    /// </para>
    /// </summary>
    public readonly bool CanBeReplayed => IsUsable && Trajectory.Length > 0;

    /// <summary>"没算出来"的标签：数值 `NaN`、可信度 `Unusable`。</summary>
    public static PlanTeacherLabel Unusable(long stateKey, long atMs) => new(
        StateKey: stateKey,
        AtMs: atMs,
        ReturnToGo: float.NaN,
        Confidence: PlanTeacherConfidence.Unusable,
        ExpandedNodes: 0,
        StepCount: 0);
}

/// <summary>
/// 教师标签的**可信度三档**。三档而不是一个布尔，因为三者的用法完全不同。
///
/// <para>
/// 这与项目里反复出现的"把两件事压成一个值"是同一个教训：
/// "已证明最优"与"预算内找到的最好"在**排序**上可以互换，
/// 但在**训练权重**上不能——后者可能是半条路，拿它当目标会把学生教偏。
/// </para>
/// </summary>
public enum PlanTeacherConfidence : byte
{
    /// <summary>不可用：没算出来，或连一条可行轨迹都没有。</summary>
    Unusable = 0,

    /// <summary>
    /// **预算内最好**：找到了可行轨迹，且搜索被上限截断过。
    /// 可以当训练目标，但**必须**在元数据里带上"被截断过"这件事。
    /// </summary>
    BudgetLimited = 1,

    /// <summary>
    /// **已证明最优**：搜完了、没有截断、且 oracle 自证。
    ///
    /// <para>
    /// 它说的是"在**本内核的模型**下、**本视界内**、**按本奖励函数**的最优"，
    /// **不是**"这个标签就是 V\*"。标签值含 `HorizonScore`（那是估值、不是真实收益），
    /// 而模型本身有误差——所以"教师值就是 V\*"永远不成立。
    /// </para>
    /// <para>
    /// 我原来在这里写"唯一可以说'这个标签就是该状态的最优值'的一档"，与
    /// <see cref="PlanTeacher"/> 的类型注释（"即使 Proven 也只是本模型本视界内的最优"）
    /// 自相矛盾，且抵触计划的禁令（"不声称教师值就是 V\*"）。改掉了。
    /// </para>
    /// </summary>
    Proven = 2
}
