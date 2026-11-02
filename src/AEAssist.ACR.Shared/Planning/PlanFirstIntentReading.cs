namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 唯一 owner 这一帧**说了什么**：一个动作、或者一次等待，**或者"它没有方案"**。
///
/// <para>
/// 这三件事必须分开（计划 §5 固定语义："等待、无方案、非法目标、过期分别可数；
/// 不得将 Wait 静默翻译成调用旧 <c>Select</c>"）。分开之前，桥只有一个 <c>bool</c>：
/// 于是"方案说等"和"方案不存在"在 lane 眼里是同一种 <c>false</c>，两条 lane 只能各自
/// 去问束搜索——那正是"等着的格被顺手交了一发"的形状。
/// </para>
/// <para>
/// 分成枚举之后，这条链上再没有"猜"的位置：lane 读到 <see cref="PlanIntentKind.Wait"/>
/// 就返回不决策并记下原因；读到 <see cref="PlanIntentKind.None"/> 也返回不决策，
/// 但记的是另一档——两档的读数含义完全不同，"没有方案"是搜索失败，"说等"是方案的判断。
/// </para>
/// </summary>
public enum PlanIntentKind : byte
{
    /// <summary>方案源里没有可用的方案（缓存空、已越视界、方案已走完）。</summary>
    None = 0,

    /// <summary>有一个该由某条 lane 交出去的动作，时刻见 <see cref="PlanFirstIntentToken"/>。</summary>
    Action = 1,

    /// <summary>方案在说"这一拍先不动"，或动作还没到可提交窗口。**不是**"没有方案"。</summary>
    Wait = 2
}

/// <summary>
/// 为什么在等。每一档对应一个不同的处置方向，合成一档就看不出该修什么。
/// </summary>
public enum PlanWaitCause : byte
{
    /// <summary>不是等待（动作或没有方案）。</summary>
    None = 0,

    /// <summary>方案首步就是一等的 <see cref="PlanActionKind.Wait"/>：方案判断此刻不该出手。</summary>
    PlanWaitStep = 1,

    /// <summary>
    /// **还没到可提交窗口**：动作点在将来，而宿主那扇提前排队的窗口还没开。
    ///
    /// <para>
    /// 这一档是"提前一拍排队"的落点（计划 §5.1）：真实宿主的 GCD 队列窗口是 500 ms，
    /// 方案的动作点在 2 500 ms，于是 0..2 000 ms 这几帧都在这一档里等，
    /// 2 000 ms 起进入可提交窗口。**它不是空转**——等到窗口开才交，交出去的那一发
    /// 会在 2 500 ms 上落地。
    /// </para>
    /// </summary>
    QueueWindowNotOpen = 2,

    /// <summary>方案点名的动作此刻不合法（资源不够、目标不可选、动画锁未清零…）。</summary>
    Illegal = 3,

    /// <summary>方案点名了一个包不认识的动作，或一个不存在的目标身份。</summary>
    UnknownAction = 4,

    /// <summary>方案说得出动作，但它不属于任何一条 lane（物品、药水）。</summary>
    NoLane = 5
}

/// <summary>
/// <see cref="BardPlannerBridge.ReadFirstIntent"/> 的返回值：**owner 这一帧的意见**。
///
/// <para>
/// 它取代了原来那个 <c>bool</c>。旧的 <c>bool</c> 只能回答"有没有动作"，把"说等"与
/// "没方案"压成同一个 <c>false</c>——两条 lane 于是只能在两种情况下都去问束搜索。
/// 计划 §5 点名禁止的正是这一条："不得将 Wait 静默翻译成调用旧 <c>Select</c>"。
/// </para>
/// </summary>
public readonly record struct PlanFirstIntentReading(
    // 这一帧的意见属于哪一档。
    PlanIntentKind Kind,
    // 动作意图；只有 `Action` 档有意义（其余档是 `None`）。
    PlanFirstIntentToken Token,
    // 等待的原因；只有 `Wait` 档有意义。
    PlanWaitCause WaitCause,
    // **下一帧该重新看的时刻**：等待时序列出来的最早可提交点，其余档等于 `nowMs`。
    long NextReviewMs)
{
    /// <summary>没有可用方案。</summary>
    public static PlanFirstIntentReading None(long nowMs) =>
        new(PlanIntentKind.None, PlanFirstIntentToken.None, PlanWaitCause.None, nowMs);

    /// <summary>有一个该交出去的动作。</summary>
    public static PlanFirstIntentReading Action(in PlanFirstIntentToken token, long nowMs) =>
        new(PlanIntentKind.Action, token, PlanWaitCause.None, nowMs);

    /// <summary>方案说等（或还没到窗口）。</summary>
    public static PlanFirstIntentReading Wait(PlanWaitCause cause, long nextReviewMs) =>
        new(PlanIntentKind.Wait, PlanFirstIntentToken.None, cause, nextReviewMs);

    /// <summary>这一帧有没有动作要交。</summary>
    public bool HasAction => Kind == PlanIntentKind.Action && Token.IsUsed;

    /// <summary>这一帧是不是"方案说了话，只是不是动作"。</summary>
    public bool IsWait => Kind == PlanIntentKind.Wait;
}
