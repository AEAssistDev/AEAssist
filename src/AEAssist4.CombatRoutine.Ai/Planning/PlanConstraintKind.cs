namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 约束的种类。契约（<c>docs/contracts/planner-v1.md</c> "约束/许可/义务"）列出至少这九种，
/// 每一格的语义都必须在代码里钉死——尤其是 <see cref="WindowBan"/> 与 <see cref="ActionLock"/>，
/// 它们是"不许动作"和"连等待都不许"两件不同的事，混用会把"这段时间只能不打"误判成不可行。
/// </summary>
public enum PlanConstraintKind : byte
{
    /// <summary>指定动作（按 <see cref="PlanConstraint.Subject"/> 匹配动作 id）在窗口内不许**发起**。</summary>
    ActionBan = 0,
    /// <summary>指定动作类别（按 <see cref="PlanActionKind"/>）在窗口内不许发起。</summary>
    CategoryBan = 1,
    /// <summary>
    /// 窗口禁令：这个窗口里不许发起**任何动作**（GCD / oGCD / 道具 / 药水）。
    ///
    /// <para>
    /// **它不禁等待。** 等待不是"动作选择"，而是"这段时间不选动作"；禁掉等待会让状态在本窗口里
    /// 变成"零合法动作"，于是求解器会把"这段时间只能不打"误判成不可行——那是一个错误结论，
    /// 而不是一个更严格的约束。需要"连等待都不许"时用 <see cref="ActionLock"/>。
    /// </para>
    /// </summary>
    WindowBan = 2,
    /// <summary>指定目标（按生命周期序号）在窗口内不许被选中。</summary>
    TargetBan = 3,
    /// <summary>指定目标上的指定动作须在窗口内生效。</summary>
    ActionObligation = 4,
    /// <summary>某事件时效果必须有效（防击退、减伤覆盖、护盾或血线）。</summary>
    EffectObligation = 5,
    /// <summary>HP 等条件触发指定动作。</summary>
    TriggerRequirement = 6,
    /// <summary>已知伤害后的存活余量与声明的不确定性包络。</summary>
    RiskBudget = 7,
    /// <summary>
    /// 行动锁：窗口内**连等待都不许**（演出/点名锁行动）。
    ///
    /// <para>
    /// 与 <see cref="WindowBan"/> 分开是契约的硬要求：两者禁的东西不同，合成一格就再也表达不出
    /// "只能不打"与"连不打都不行"的差别。它仍然必须**保证存在推进时间的路径**——
    /// 行动锁的窗口是有限且已知的，窗口结束本身就是一条推进路径，所以合法域不会在这里变成空集。
    /// </para>
    /// </summary>
    ActionLock = 8,

    /// <summary>
    /// 敌对目标面义务：窗口内**至少 N 次效果落在某个敌人身上**。<see cref="PlanConstraint.Subject"/> 是
    /// 这个 N，**不是动作 id**——这正是这一格存在的全部理由。
    ///
    /// <para>
    /// <b>名字里的"敌对"是判据的一部分，不是修饰。</b> 每一个技能都有目标，而目标的形式有几种
    /// （自己 / 单个敌人 / 自己或队友 / 周围一群 / 一个地面位置）。所以"这一发有目标"
    /// **恒为真**、什么也筛不出来；要问的是"落在**敌人**身上"。自我 buff、队友 buff、
    /// 地面 AoE 都不能满足它——那是它与"随便哪个目标就算"的根本差别。
    /// </para>
    /// <para>
    /// <b>目标 ≠ 效果范围，两者是两个维度。</b> 一个以自身为目标的技能可以给全队上 buff；
    /// 一个以敌人为目标的技能可能只打单体，也可能打周围全部。本格判的是**目标**
    /// （这一发瞄的是谁），不是**效果覆盖了谁**——后者的判据是
    /// <see cref="PlanConstraintKind.EffectObligation"/>（"某效果在窗口内有效"）。
    /// 混起来会让"我给自己上了 buff，全队因此有效"被算成"我打了敌人"。
    /// </para>
    /// <para>
    /// <b>为什么不能复用 <see cref="ActionObligation"/>。</b> `ActionObligation` 按定义必须点名一个
    /// 动作 id（"指定目标上的指定动作须在窗口内生效"）。而契约明令课程/教师
    /// "不提供职业优先级或固定爆发顺序"——用一条点名 id 的义务去逼出带目标的动作，
    /// 拿到的证据是被点名逼出来的，而不是"目标面本来就会被用到"。实测过这一条：
    /// 把 subject 换成域里不存在的 id，`hostile` 立刻回到 0。
    /// </para>
    /// <para>
    /// 它换一种问法：不问"你有没有打这一发"，只问"你有没有**在敌人身上落过效果**"。
    /// 这个问法不含任何职业优先级（任何一条带目标动作都能满足它），但它**不能**被自我 buff 满足——
    /// 判据是目标身份而不是动作身份，所以它是"目标面被用到"的**可信**证据。
    /// </para>
    /// <para>
    /// <b>它与 <see cref="ActionObligation"/> 的判据必须分开求值</b>：前者按次数累加
    /// （<see cref="PlanObligationSlot.Progress"/> 对 <see cref="PlanObligationSlot.RequiredCount"/>），
    /// 后者按生效时刻的窗口落点。压成一条会让"打了一发自我 buff"把次数加一。
    /// </para>
    /// </summary>
    TargetObligation = 9
}
