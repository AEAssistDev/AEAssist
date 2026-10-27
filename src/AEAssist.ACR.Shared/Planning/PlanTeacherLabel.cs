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
    /// <summary>这份标签能不能当训练目标。</summary>
    public readonly bool IsUsable => !float.IsNaN(ReturnToGo) && Confidence != PlanTeacherConfidence.Unusable;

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
