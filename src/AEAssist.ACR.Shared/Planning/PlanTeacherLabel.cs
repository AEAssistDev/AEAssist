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
    /// 这份标签的 <see cref="ReturnToGo"/> **是不是一次到真实终局的完整回报**
    /// （而不只是某个搜索窗口里赚到的那一段）。
    ///
    /// <para>
    /// <b>判据不是"尾项非零"。</b> 那条旧判据（<c>|视界分| + |末端估值| > 0</c>）看着像是
    /// "从数值识别来源"，实际是在惩罚一件正确的事：从被标注状态一路走到**真实终局**时，
    /// 终局之后没有未来，`V(终局) = 0` 是**对的**；末端的视界分同样是 0。
    /// 于是"完整回报"恰好等于"累计未来奖励"，旧判据却把它判成"不是价值估计"。
    /// </para>
    /// <para>
    /// 计划 §2.4 的裁决把两件事分开：**来源**由终止档回答
    /// （<see cref="Termination"/> 是不是真终局 <see cref="PlanEpisodeTermination.CombatEnded"/>
    /// / <see cref="PlanEpisodeTermination.Died"/>），**数值**只回答"读不读得出"。
    /// 非法的是拿短搜索窗口冒充战斗终点、混入 root 之前的历史、无来源地补尾值——
    /// 这三件都不是"尾值恰好为零"。
    /// </para>
    /// <para>
    /// 所以这个字段现在是**来源标志**：真终局的完整回报为真，截断窗口的回报为假。
    /// 一份截断标签的数值仍然有意义（它是"这条轨迹已经赚到的"），但它不是
    /// `ReturnToGo`，不能当训练目标——见 <see cref="IsTerminalSample"/>。
    /// </para>
    /// </summary>
    public bool IsValueEstimate { get; init; }

    /// <summary>
    /// **这次标注为什么停下来**（真实终局 vs 我们只是不再往下看了）。
    ///
    /// <para>
    /// 计划 §7.1 第 3 条要求"真实战斗结束为 terminal；预算截止是 truncated，不给零尾回报"。
    /// 本字段就是那条纪律的载体。它**不能**由 <see cref="Confidence"/> 推出来：
    /// 一次把视界钉在战斗终点上的穷举既是 <see cref="PlanTeacherConfidence.Proven"/>
    /// 又是真终局；一次在战斗打到一半时到点的搜索既 <c>BudgetLimited</c> 又是截断。
    /// </para>
    /// <para>
    /// 具名 <c>init</c> 属性、默认 <see cref="PlanEpisodeTermination.Unknown"/>：
    /// 位置参数一改，按旧形状编译的调用方会在运行期对不上。
    /// <b>默认值是"不知道"，不是"战斗打完了"</b>——一个没填这个字段的标签
    /// 不许被下游当成终局样本。
    /// </para>
    /// </summary>
    public PlanEpisodeTermination Termination { get; init; }

    /// <summary>
    /// 这条标签是**几次独立续跑**的均值。1 表示单次，0 表示没跑（不可用标签）。
    ///
    /// <para>
    /// 计划 §7.1 第 3 条："同一状态多次独立完整续跑，标签为未来事件收益的均值，
    /// 记录方差、rollout 数、教师版本/预算、截断原因"。单次续跑的标签值里混着
    /// "这个状态多好"与"这一次掷出了什么"，两者不可分；<see cref="ReturnToGoVariance"/>
    /// 是唯一能说明这件事的读数。
    /// </para>
    /// <para>
    /// **1 与大于 1 的差别要能被下游看见**：方差在 n=1 时按定义不可估，
    /// 若把它记成 0，一批"只跑了一次"的标签会与"跑了八次、每次都一样"的标签同形。
    /// </para>
    /// </summary>
    public int RolloutCount { get; init; }

    /// <summary>
    /// 多次续跑之间 <see cref="ReturnToGo"/> 的**样本方差**。
    ///
    /// <para>
    /// <c>NaN</c> 表示**估不出来**（<see cref="RolloutCount"/> &lt; 2，或其中有读不出的 rollout）。
    /// 不用 0 顶替：0 是"每次都一模一样"，那是一个强得多的断言，
    /// 而把它当成默认值会让所有单次标签都声称自己零方差。
    /// </para>
    /// </summary>
    public float ReturnToGoVariance { get; init; }

    /// <summary>
    /// 这条标签**能不能当终局样本**：可用，且终止档是真的终局。
    ///
    /// <para>
    /// 单独一个判据而不是让调用方自己 `&& label.Termination.IsTerminal()`：
    /// "能用"（数值可读）与"能当终局用"是两件事。
    /// 一条 <see cref="PlanEpisodeTermination.HorizonReached"/> 的标签可以进训练，
    /// 但它的末端那笔 0 不是"没有未来"——拿它当终局目标会把"窗口结束"教成"战斗打完了"。
    /// </para>
    /// </summary>
    public readonly bool IsTerminalSample => IsUsable && Termination.IsTerminal();

    /// <summary>
    /// 判断一份 <see cref="ReturnToGo"/> **是不是到真实终局的完整回报**。
    ///
    /// <para>
    /// 判据只有来源：数值读得出，且这次标注停在**真终局**
    /// （<see cref="PlanEpisodeTermination.CombatEnded"/> 或 <see cref="PlanEpisodeTermination.Died"/>）。
    /// 窗口到期、预算用完、步数封顶、信息缺失——这四档都是"我们不再往下看了"，
    /// 它们产出的数仍然有意义（是这条轨迹已经赚到的），但**不是** <c>ReturnToGo</c>。
    /// </para>
    /// <para>
    /// <b>为什么不再看数值。</b> 旧判据是 <c>|视界分| + |末端估值| &gt; 0</c>，它想回答的是
    /// "这个数里有没有未来成分"，实际却把唯一正确的答案判成错的：走到真实终局时，
    /// 终局之后没有未来，两项都必须是 0。计划 §2.4 的裁决原话是
    /// "完整执行到真实终局的未来累计奖励，就是有效的 Monte Carlo return；真终局 <c>V=0</c> 正确"。
    /// </para>
    /// <para>
    /// 于是"零"不再是一个可以据以判否的读数：一份**合法**的零回报（真终局、轨迹上什么都没赚到）
    /// 与一份**非法**的零尾值（拿窗口冒充终点）在数值上完全同形，只能靠
    /// <see cref="Termination"/> 分开。这也正是计划里那句"不能凭数值识别来源"的意思。
    /// </para>
    /// </summary>
    /// <param name="returnToGo">标签的回报值；<c>NaN</c> 表示读不出。</param>
    /// <param name="termination">这次标注停下来的原因。</param>
    public static bool ComputeIsValueEstimate(float returnToGo, PlanEpisodeTermination termination) =>
        !float.IsNaN(returnToGo) && termination.IsTerminal();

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
    /// <remarks>
    /// <paramref name="termination"/> 默认 <see cref="PlanEpisodeTermination.Unknown"/>：
    /// 没算出来就没有终止可言。**调用方可以把它填成具体的截断档**
    /// （例如"预算用完所以没算出解"），那比一个笼统的 Unusable 有用得多——
    /// 但它绝不能被填成真终局：没有数值的标签不能声称"战斗在我算的那里结束了"。
    /// </remarks>
    public static PlanTeacherLabel Unusable(
        long stateKey,
        long atMs,
        PlanEpisodeTermination termination = PlanEpisodeTermination.Unknown) => new(
        StateKey: stateKey,
        AtMs: atMs,
        ReturnToGo: float.NaN,
        Confidence: PlanTeacherConfidence.Unusable,
        ExpandedNodes: 0,
        StepCount: 0)
    {
        Termination = termination,
        // 没跑过：次数 0、方差估不出。
        RolloutCount = 0,
        ReturnToGoVariance = float.NaN
    };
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
