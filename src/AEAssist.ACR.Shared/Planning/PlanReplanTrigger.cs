namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **什么时候该重新规划**（计划 §9.1："重规划由重要事件、控制/义务版本变化和必要的周期刷新触发；
/// 不是每帧无条件重算完整树"）。
///
/// <para>
/// 本类型只回答一个问题：**这一帧要不要重算**。它不做缓存，也不持有方案——
/// 那是 <see cref="PlanReplanCache"/> 的事。分开是因为这两件事的失败方式不同：
/// 触发判错会让"该重算时没重算"（拿着过期方案执行），
/// 缓存判错会让"不该复用时复用了"（键对不上却当对得上）。混在一起时两种错误无法分辨。
/// </para>
/// <para>
/// <b>为什么不能每帧重算。</b> 实测一次决策 p50 3.8–6.2ms（50 节点）到 307ms（3200 节点），
/// 而一帧的预算是毫秒级。每帧重算等于每帧都超预算，那不是"更及时"，是"永远算不完"。
/// </para>
/// </summary>
public readonly record struct PlanReplanDecision(
    // 要不要重算。
    bool ShouldReplan,
    // 为什么要/不要——**两向都要有理由**，否则读数无法核对。
    PlanReplanReason Reason)
{
    /// <summary>该重算。</summary>
    public static PlanReplanDecision Replan(PlanReplanReason reason) => new(true, reason);

    /// <summary>不该重算。</summary>
    public static PlanReplanDecision Keep(PlanReplanReason reason) => new(false, reason);
}

/// <summary>
/// **重规划的理由**。每一档都对应计划 §9.1 点名的触发源，或"没有触发源"。
///
/// <para>
/// 分档而不是一个布尔，是因为"为什么重算"决定了**能省多少**：
/// 版本变化必须立刻算；周期刷新可以摊到空闲帧；而没有触发源时一次都不该算。
/// </para>
/// </summary>
public enum PlanReplanReason : byte
{
    /// <summary>
    /// **没有触发源**：版本四元组与缓存一致，且没到周期刷新点。
    /// 这是最常见的一档，也是"不重算"的唯一正当理由。
    /// </summary>
    VersionsUnchanged = 0,

    /// <summary>**状态变了**（动作生效、被动事件结算等）。</summary>
    StateChanged = 1,

    /// <summary>**约束变了**（新增/替换/紧急覆盖）。</summary>
    ConstraintsChanged = 2,

    /// <summary>**环境变了**（时间轴推进、敌人事实变化、阶段切换）。</summary>
    EnvironmentChanged = 3,

    /// <summary>**模型变了**（机制或价值模型的编码版本变化）。</summary>
    ModelChanged = 4,

    /// <summary>**周期刷新**：版本没变，但距上次规划已超过允许的陈旧上限。</summary>
    PeriodicRefresh = 5,

    /// <summary>**还没有缓存**（第一次规划）。</summary>
    ColdStart = 6,

    /// <summary>
    /// **缓存里的方案已经过期**（剩余步数走不到当前时刻，或首个动作已经不可用）。
    ///
    /// <para>
    /// 这一档与"版本变了"分开：版本没变但方案的内容已经不适用，
    /// 例如方案的首个动作现在不合法、或方案的起点早于当前状态。
    /// 只看版本的实现会漏掉它。
    /// </para>
    /// </summary>
    StalePlan = 7
}

/// <summary>
/// 给 <see cref="PlanReplanReason"/> 用的可读说明与"是不是版本驱动"的判据。
/// </summary>
public static class PlanReplanReasons
{
    /// <summary>
    /// **是不是由版本四元组驱动的**（即"版本变了"这一类）。
    ///
    /// <para>
    /// 与 <see cref="IsRefresh"/> 互斥。分这个是为了让读数能回答
    /// "这一段时间里有多少次重算是真正必要的"——周期刷新是可以调的，
    /// 版本变化不是。
    /// </para>
    /// </summary>
    public static bool IsVersionDriven(this PlanReplanReason reason) =>
        reason is PlanReplanReason.StateChanged
            or PlanReplanReason.ConstraintsChanged
            or PlanReplanReason.EnvironmentChanged
            or PlanReplanReason.ModelChanged
            or PlanReplanReason.ColdStart;

    /// <summary>是不是"版本没变但必须重算"的那一类（陈旧方案、周期刷新）。</summary>
    public static bool IsRefresh(this PlanReplanReason reason) =>
        reason is PlanReplanReason.PeriodicRefresh or PlanReplanReason.StalePlan;

    /// <summary>一行可读描述（不含中文，进读数）。</summary>
    public static string Describe(this PlanReplanReason reason) => reason switch
    {
        PlanReplanReason.VersionsUnchanged => "versions-unchanged",
        PlanReplanReason.StateChanged => "state-changed",
        PlanReplanReason.ConstraintsChanged => "constraints-changed",
        PlanReplanReason.EnvironmentChanged => "environment-changed",
        PlanReplanReason.ModelChanged => "model-changed",
        PlanReplanReason.PeriodicRefresh => "periodic-refresh",
        PlanReplanReason.ColdStart => "cold-start",
        PlanReplanReason.StalePlan => "stale-plan",
        _ => "unknown"
    };
}

/// <summary>
/// **重规划触发的判定**：给定"上次规划时的版本"与"现在握着的版本"，回答要不要重算。
///
/// <para>
/// 判定顺序是刻意的，**从最具体到最宽泛**：
/// </para>
/// <list type="number">
/// <item><description>没有缓存 ⇒ <see cref="PlanReplanReason.ColdStart"/>（第一次，必须算）；</description></item>
/// <item><description>方案已不适用 ⇒ <see cref="PlanReplanReason.StalePlan"/>（这是**内容**判断，优先于版本）；</description></item>
/// <item><description>四个版本分量逐个比对 ⇒ 报出**具体哪一个**变了；</description></item>
/// <item><description>都没变但超过陈旧上限 ⇒ <see cref="PlanReplanReason.PeriodicRefresh"/>；</description></item>
/// <item><description>否则 ⇒ <see cref="PlanReplanReason.VersionsUnchanged"/>。</description></item>
/// </list>
/// <para>
/// <b>为什么"陈旧方案"排在版本之前。</b> 一个方案的版本可能完全没变，但它的首个动作
/// 现在已经不合法（例如目标死了），或者它的起点早于当前时刻。只看版本会复用它，
/// 而那是"用一份已经不适用的方案"——比"多算一次"贵得多。
/// </para>
/// </summary>
public static class PlanReplanTrigger
{
    /// <summary>
    /// 判定这一帧要不要重算。
    /// </summary>
    /// <param name="previous">上次规划时的版本；<c>null</c> 表示还没有缓存。</param>
    /// <param name="current">当前握着的版本。</param>
    /// <param name="hasUsablePlan">缓存里是否有一个**内容上仍然适用**的方案。</param>
    /// <param name="millisecondsSinceLastPlan">距上次规划过了多少毫秒。</param>
    /// <param name="staleAfterMs">允许陈旧多久后强制刷新（<c>&lt;= 0</c> 表示不启用周期刷新）。</param>
    public static PlanReplanDecision Evaluate(
        PlanStateVersions? previous,
        in PlanStateVersions current,
        bool hasUsablePlan,
        long millisecondsSinceLastPlan,
        long staleAfterMs)
    {
        // ① 没有缓存 ⇒ 冷启动。
        if (previous is not { } last)
            return PlanReplanDecision.Replan(PlanReplanReason.ColdStart);

        // ② 方案内容已经不适用 ⇒ 不管版本，必须重算。
        if (!hasUsablePlan)
            return PlanReplanDecision.Replan(PlanReplanReason.StalePlan);

        // ③ 逐个分量比对：报出**具体哪一个**变了，而不是笼统的"变了"。
        //    顺序按"变化最可能影响策略"的程度排列；这一层只影响读数可读性，不影响"要不要算"。
        if (last.ModelVersion != current.ModelVersion)
            return PlanReplanDecision.Replan(PlanReplanReason.ModelChanged);
        if (last.ConstraintVersion != current.ConstraintVersion)
            return PlanReplanDecision.Replan(PlanReplanReason.ConstraintsChanged);
        if (last.EnvironmentVersion != current.EnvironmentVersion)
            return PlanReplanDecision.Replan(PlanReplanReason.EnvironmentChanged);
        if (last.StateVersion != current.StateVersion)
            return PlanReplanDecision.Replan(PlanReplanReason.StateChanged);

        // ④ 版本一致，但已经陈旧太久 ⇒ 周期刷新。
        if (staleAfterMs > 0 && millisecondsSinceLastPlan >= staleAfterMs)
            return PlanReplanDecision.Replan(PlanReplanReason.PeriodicRefresh);

        // ⑤ 版本一致且未陈旧 ⇒ **不重算**。
        return PlanReplanDecision.Keep(PlanReplanReason.VersionsUnchanged);
    }
}
