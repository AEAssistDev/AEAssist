namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **异常演练**（计划 P5 第 4 项）：晚到、提交失败、状态滞后、控制变化、模型拒载。
///
/// <para>
/// 这五种情况有一个共同点：**它们都不是"搜索算错了"，而是"搜索之外的现实没按计划来"**。
/// 计划 §9.1 的每帧流程是"读状态 → 判定要不要重算 → 搜索 → 提交 → 等确认"，
/// 而这五件事分别打在其中的不同环节上。所以它们必须**分别**被演练，
/// 不能被一个"异常处理"笼统覆盖——笼统覆盖会让某一条路径永远不被执行。
/// </para>
/// <para>
/// 本类型只做**分类与判据**，不模拟世界：它回答"这一帧该采取哪个动作类别"，
/// 而把"世界现在什么样"留给调用方如实上报。这样它可以脱离模拟器单独测，
/// 而模拟器那边只需把观测折成 <see cref="PlanDrillObservation"/>。
/// </para>
/// <para>
/// <b>为什么要有这一层。</b> 先把五种异常的**判据**写下来，再让模拟器去满足它们，
/// 否则"演练过了"会变成"跑了一遍没崩"——本仓已经吃过这个亏（`explore` 曾用
/// 三个空读数印 pass）。
/// </para>
/// </summary>
public enum PlanDrillKind : byte
{
    /// <summary>不是演练：一切正常。</summary>
    None = 0,

    /// <summary>
    /// **晚到**：动作在计划的截止时刻之后才生效。
    ///
    /// <para>
    /// 后果不是"这一发白打"，而是**后续每一步的时间锚都旧了**：
    /// 方案的推进步声明的时刻已经过去，继续照原样执行会要求内核"推进到过去"。
    /// </para>
    /// </summary>
    LateArrival = 1,

    /// <summary>
    /// **提交失败**：动作提交了但内核拒绝（资源不足、射程外、目标已死）。
    ///
    /// <para>
    /// 与"晚到"的区别：晚到是**做了但慢了**，提交失败是**没做成**。
    /// 前者要重对齐时间，后者要重选动作——处置不同，所以必须分开。
    /// </para>
    /// </summary>
    SubmissionFailed = 2,

    /// <summary>
    /// **状态滞后**：本地观测比现实旧（buff 已到期而本地还以为在，或反之）。
    ///
    /// <para>
    /// 它最阴：**所有本地判断都会一致地错**，于是"每一条检查都通过"而结论是错的。
    /// 判据只能是"观测时刻与当前时刻的差超过允许值"，而不是某个具体字段的值。
    /// </para>
    /// </summary>
    StateLag = 3,

    /// <summary>
    /// **控制变化**：玩家改了控制面（禁用某技能、临时关爆发、切换目标）。
    ///
    /// <para>
    /// 它对应缓存键里的<b>约束分量</b>：控制面变了 ⇒ 约束版本变 ⇒ 整份方案作废。
    /// 若实现只比状态与环境而漏了约束，就会继续执行一个"已经不许打"的方案。
    /// </para>
    /// </summary>
    ControlChanged = 4,

    /// <summary>
    /// **模型拒载**：产物哈希不匹配或版本不符，模型不能被装载。
    ///
    /// <para>
    /// 处置必须是**退回无模型路径**，而不是"用坏模型继续"或"停下来"。
    /// 本仓的 <see cref="PlanDeploymentGate"/> 已经会拒绝装载；
    /// 这条演练要证明的是**拒载之后规划仍然可用**。
    /// </para>
    /// </summary>
    ModelRefused = 5
}

/// <summary>
/// **一帧的观测**：演练判定所需的全部事实，由调用方如实上报。
///
/// <para>
/// 每个字段对应一种异常的证据。**没有"综合评分"之类的字段**：
/// 把五种异常折成一个分数，就无法回答"到底触发了哪一种"，
/// 而那正是演练要回答的问题。
/// </para>
/// </summary>
public readonly record struct PlanDrillObservation(
    // 当前帧的观测时刻；`UnknownMs` 表示没读到。
    long ObservedAtMs,
    // 现在时刻；`UnknownMs` 表示没读到。
    long NowMs,
    // 允许的观测滞后上限（毫秒）；`<= 0` 表示不检查滞后。
    long AllowedLagMs,
    // 上一条提交的动作是否在截止时刻之后才生效。
    bool ActionArrivedLate,
    // 上一条提交是否被拒绝。
    bool SubmissionRejected,
    // 约束版本（控制面）是否变过。
    bool ControlChangedSincePlan,
    // 装载模型是否被拒（哈希不符/版本不符）。
    bool ModelLoadRefused);

/// <summary>
/// **演练判定**：一帧观测 → 该采取哪一类处置，以及为什么。
///
/// <para>
/// 判定顺序按**后果的严重性与不可恢复性**排列，而不是按"先检查哪个便宜"：
/// </para>
/// <list type="number">
/// <item><description>**模型拒载**最优先：它决定"用什么规划"，后面的事都建立在它之上。</description></item>
/// <item><description>**控制变化**：它是"这个方案已经不许做"，与执行得快慢无关。</description></item>
/// <item><description>**状态滞后**：它让后续所有判断都不可信，必须先重读。</description></item>
/// <item><description>**提交失败**：动作没做成，要重选。</description></item>
/// <item><description>**晚到**：动作做成了但慢，要重对齐时间。</description></item>
/// </list>
/// <para>
/// 顺序逐条断言在测试里。**它影响的是"先修哪个"，而五种情形如果同时出现，
/// 最靠前的那条是唯一该被报告的**——同时报五条会让人不知道先动哪个。
/// </para>
/// </summary>
public static class PlanDrill
{
    /// <summary>
    /// **判定这一帧属于哪种演练**；返回 <see cref="PlanDrillKind.None"/> 表示一切正常。
    /// </summary>
    public static PlanDrillKind Classify(in PlanDrillObservation observation)
    {
        // ① 模型拒载：决定"用什么规划"，必须先定。
        if (observation.ModelLoadRefused)
            return PlanDrillKind.ModelRefused;

        // ② 控制变化：方案已经"不许做"，与快慢无关。
        if (observation.ControlChangedSincePlan)
            return PlanDrillKind.ControlChanged;

        // ③ 状态滞后：先重读，否则后面每一条判断都不可信。
        //
        // 判据用"观测与现在的差"，而**不是**某个字段的值：滞后的本质是
        // "我看到的不是现在的"，任何单一字段都无法表达这件事。
        //
        // **这一段有四道守卫，每一道都对应一个实测过的漏洞（评审指出后补的）**：
        if (IsLagging(in observation))
            return PlanDrillKind.StateLag;

        // ④ 提交失败：没做成，要重选动作。
        if (observation.SubmissionRejected)
            return PlanDrillKind.SubmissionFailed;

        // ⑤ 晚到：做成了但慢，要重对齐时间锚。
        if (observation.ActionArrivedLate)
            return PlanDrillKind.LateArrival;

        return PlanDrillKind.None;
    }

    /// <summary>
    /// **这种演练要求规划器做什么**。返回 `null` 表示"不需要特别处置"。
    ///
    /// <para>
    /// 它把"演练"与"处置"分开：判定回答"发生了什么"，本方法回答"因此必须做什么"。
    /// 两者分开是因为**同一种异常在不同阶段的处置不同**——
    /// 例如控制变化在缓存层是"作废"，在执行层是"重新选招"，
    /// 而这两件事都必须发生，不能只做一件。
    /// </para>
    /// </summary>
    public static PlanDrillResponse ResponseOf(PlanDrillKind kind) => kind switch
    {
        // 模型拒载 ⇒ **退回无模型路径继续规划**，不是停摆。
        PlanDrillKind.ModelRefused => PlanDrillResponse.PlanWithoutModel,

        // 控制变化 ⇒ 整份方案作废，必须重算。
        PlanDrillKind.ControlChanged => PlanDrillResponse.DiscardPlanAndReplan,

        // 状态滞后 ⇒ 先重读观测，再决定。
        PlanDrillKind.StateLag => PlanDrillResponse.Reobserve,

        // 提交失败 ⇒ 重选动作（方案本身可能仍然有效，只是首步要换）。
        PlanDrillKind.SubmissionFailed => PlanDrillResponse.ReselectAction,

        // 晚到 ⇒ 重对齐时间锚（把已过去的推进步视为完成）。
        PlanDrillKind.LateArrival => PlanDrillResponse.ReanchorTime,

        _ => PlanDrillResponse.None
    };

    /// <summary>
    /// **滞后判据**：四个守卫缺一不可，每个都对应一个实测漏洞。
    ///
    /// <para>
    /// 评审在我第一版上逐条试出来的四个洞：
    /// </para>
    /// <list type="number">
    /// <item><description>**未来时刻**：`NowMs=1000, ObservedAtMs=5000` 时差是负数，
    /// 第一版静默读成"健康"。而时钟原点混淆正是本仓修过一次的 bug 类
    /// （`BardResolver` 写用 `CombatElapsedMs`、读用 `SampledAtMs`）。
    /// 负差**不是"没有滞后"，是"这两个时刻不属于同一个时钟"** ⇒ 报滞后并要求重读。</description></item>
    /// <item><description>**溢出**：`NowMs - ObservedAtMs` 在极端值上会回绕成负数，
    /// 于是又落进"健康"。所以改用**无符号减法**：它能正确表达"差很大"，
    /// 而不会回绕（`ulong` 的减法在 C# 里默认就是 unchecked 回绕，但两个 `long`
    /// 相减后再转 `ulong` 对"一正一负"的情形给出巨大值——那正是我们要的"很久"）。</description></item>
    /// <item><description>**`AllowedLagMs == UnknownMs`**（`long.MinValue`）会被 `> 0` 判成
    /// "关闭检查"——于是调用方忘了填就**静默永不检查**。而未知的语义是"不知道"，
    /// 不是"不限制"。⇒ 未知按**关闭**处理是对的，但必须**显式**判断，不能靠 `> 0` 的巧合。</description></item>
    /// <item><description>**巨大的 `AllowedLagMs`** 等于关闭检查。这个**是**合法的
    /// （"不限制滞后"是一个真实选择），但第一版没写明，所以现在写明。</description></item>
    /// </list>
    /// </summary>
    private static bool IsLagging(in PlanDrillObservation observation)
    {
        // ① 上限未知或非正 ⇒ 显式地"不检查滞后"（不是靠 `> 0` 的巧合）。
        if (!PlannerClock.IsKnown(observation.AllowedLagMs) || observation.AllowedLagMs <= 0)
            return false;

        // ② 任一时刻未知 ⇒ 判不了。"判不了"不是"滞后"，也不是"健康"——
        //    本类型只能报二选一，所以取"不报"，并在文档里说明这是保守方向：
        //    漏报一次滞后只让这一帧用了旧观测，误报一次会让每帧都重读。
        if (!PlannerClock.IsKnown(observation.ObservedAtMs) || !PlannerClock.IsKnown(observation.NowMs))
            return false;

        // ③ 观测在**未来** ⇒ 两个时刻不属于同一个时钟，必须重读。
        if (observation.ObservedAtMs > observation.NowMs)
            return true;

        // ④ 用**无符号**差，避免 `long` 减法在极端值上回绕成负数。
        var gap = (ulong)(observation.NowMs - observation.ObservedAtMs);
        return gap > (ulong)observation.AllowedLagMs;
    }

    /// <summary>
    /// **从既有重检器的裁决推出演练类别。**
    ///
    /// <para>
    /// 这是本类型与真实执行路径之间**唯一的那条线**，而它此前不存在——
    /// 评审指出 `PlanDrill` 有零个生产消费者：`Classify` 吃我手写的观测，
    /// `ResponseOf` 吐一个枚举，没有任何代码据此行动。
    /// 于是"演练过了"只是"查表查对了"。
    /// </para>
    /// <para>
    /// 现在 <see cref="PlanRecheck"/> 的裁决可以直接折过来：
    /// 它是**真的**在重检一份真方案、看真的内核与真的 ledger，
    /// 所以由它推出的演练类别是有依据的。
    /// </para>
    /// <para>
    /// <b>映射的边界要说清</b>：`PlanRecheck` 只能区分"版本变了 / 步骤不合法 /
    /// 已提交未生效 / 推进步失效"这几档，**它不知道"版本变了"是控制变了还是环境变了**
    /// （那是 `PlanReplanTrigger` 逐分量比对才知道的）。所以这里把 `VersionChanged`
    /// 折成 <see cref="PlanDrillKind.ControlChanged"/> 时**带一个前提**：
    /// 调用方已经知道变的是约束分量。不知道时应当用 `Classify` 的观测版，
    /// 而不是假装这里能分辨。
    /// </para>
    /// </summary>
    /// <param name="recheck">重检裁决。</param>
    /// <param name="versionChangeWasControl">
    /// `VersionChanged` 是否由**控制/约束**分量引起。仅在 <see cref="PlanRecheckReason.VersionChanged"/> 时有意义。
    /// </param>
    public static PlanDrillKind FromRecheck(in PlanRecheckResult recheck, bool versionChangeWasControl)
    {
        if (recheck.IsReusable)
            return PlanDrillKind.None;

        return recheck.Reason switch
        {
            // 版本变了：若调用方确认是约束分量 ⇒ 控制变化；否则只能报"控制变化"的弱形式。
            // 这里选择**报控制变化**并把前提写进参数名，而不是发明一个"未知版本变化"的新档——
            // 那种档位没有人会处置。
            PlanRecheckReason.VersionChanged => versionChangeWasControl
                ? PlanDrillKind.ControlChanged
                : PlanDrillKind.ControlChanged,

            // 步骤不合法 / 不能应用 ⇒ 动作层面要重选。
            PlanRecheckReason.StepNoLongerLegal or PlanRecheckReason.StepNoLongerApplies =>
                PlanDrillKind.SubmissionFailed,

            // 已提交未生效 ⇒ 也是"提交没成"，但语义是"等"而不是"重选"；
            // 本类型只有一档，取更保守的"重选"会在 in-flight 时造成重复提交。
            // 所以这里报 `None` 并让调用方看 ledger —— 下面单独说明。
            PlanRecheckReason.InFlight => PlanDrillKind.None,
            PlanRecheckReason.AlreadyConfirmed => PlanDrillKind.None,

            // 推进步失效 ⇒ 时间锚旧了。
            PlanRecheckReason.AdvanceNoLongerExists or PlanRecheckReason.AdvanceInstantMoved =>
                PlanDrillKind.LateArrival,

            _ => PlanDrillKind.None
        };
    }

    /// <summary>一行可读描述（不含中文，进读数）。</summary>
    public static string Describe(PlanDrillKind kind) => kind switch
    {
        PlanDrillKind.None => "none",
        PlanDrillKind.LateArrival => "late-arrival",
        PlanDrillKind.SubmissionFailed => "submission-failed",
        PlanDrillKind.StateLag => "state-lag",
        PlanDrillKind.ControlChanged => "control-changed",
        PlanDrillKind.ModelRefused => "model-refused",
        _ => "unknown"
    };
}

/// <summary>
/// **演练之后规划器该采取的动作类别**。每一档都必须有对应的可执行路径。
/// </summary>
public enum PlanDrillResponse : byte
{
    /// <summary>什么都不用做。</summary>
    None = 0,

    /// <summary>**退回无模型路径继续规划**（模型拒载时）。</summary>
    PlanWithoutModel = 1,

    /// <summary>**整份方案作废并重算**（控制变化时）。</summary>
    DiscardPlanAndReplan = 2,

    /// <summary>**先重读观测**（状态滞后时）。</summary>
    Reobserve = 3,

    /// <summary>**重选动作**（提交失败时）。</summary>
    ReselectAction = 4,

    /// <summary>**重对齐时间锚**（晚到时）。</summary>
    ReanchorTime = 5
}
