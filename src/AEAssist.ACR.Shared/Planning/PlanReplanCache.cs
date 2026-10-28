namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一次决策的缓存条目**：方案 + 产出它的版本 + 产出时刻。
///
/// <para>
/// 三者必须一起存。只存方案就无从判断"还能不能用"；
/// 只存版本就无从判断"内容还适不适用"（版本没变但首个动作已经不合法）。
/// </para>
/// </summary>
public readonly record struct PlanCacheEntry(
    // 产出这条方案时的版本四元组。
    PlanStateVersions Versions,
    // 方案本身（空表示"什么都不做直到视界"——那是合法方案，见 PlanResult 的说明）。
    PlanStep[] Steps,
    // 产出它的时刻。
    long BuiltAtMs,
    // 它覆盖到哪个视界。
    long HorizonMs,
    // 它的分数（`NaN` = 没算出来）。
    float Score)
{
    /// <summary>
    /// **这条方案在 <paramref name="nowMs"/> 与当前内核下是否还能用。**
    ///
    /// <para>
    /// 判据只有两条，都必要：
    /// </para>
    /// <list type="number">
    /// <item><description>**没越过视界**：`nowMs < HorizonMs`。越过了就没什么可执行的了。</description></item>
    /// <item><description>**首个动作仍然合法**：内核说它现在还能放。目标死了、资源没了、
    /// 连击断了都会让这条不成立，而**版本四元组可能完全没变**。</description></item>
    /// </list>
    /// <para>
    /// 不检查"整条轨迹都还合法"：那需要重放一遍，那本身就是一次规划的开销。
    /// 首个动作是唯一马上要执行的东西，检查它就够了——后面的每帧都会重新经过这里。
    /// </para>
    /// </summary>
    public readonly bool IsUsableAt(IPlanningKernel kernel, in PlannerState current)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        if (current.NowMs >= HorizonMs)
            return false;

        // 空方案（"什么都不做"）永远可用，只要还没到视界。
        if (Steps.Length == 0)
            return true;

        var first = Steps[0];
        if (first.IsAdvance)
        {
            // 推进步的目标时刻必须还在未来。
            return first.AdvancedToMs > current.NowMs;
        }

        // **必须问真实状态**，不能凭空造一个起点：合法性依赖当前资源、连击、目标存活，
        // 那些都在 `current` 里，造一个空状态去问会得到与实际无关的答案。
        return kernel.IsLegal(current, first.Action, out _);
    }
}

/// <summary>
/// **重规划缓存**：把"要不要重算"与"上次算出了什么"放在一起。
///
/// <para>
/// 计划 §9.1 要求"重规划由重要事件、控制/义务版本变化和必要的周期刷新触发；
/// 不是每帧无条件重算完整树"。本类型实现后半句：**判定为不重算时，交出上一份方案**。
/// </para>
/// <para>
/// 它与 <see cref="PlanReplanTrigger"/> 的分工：判定逻辑全在触发器里，
/// 本类型只负责"存"与"在判定说不重算时给出旧的"。这样触发器可以脱离缓存单独测，
/// 而缓存的测试只需覆盖"存进去的能不能原样拿出来"。
/// </para>
/// </summary>
public sealed class PlanReplanCache
{
    private PlanCacheEntry? _entry;

    /// <summary>缓存里有没有东西（不代表它仍可用）。</summary>
    public bool HasEntry => _entry is not null;

    /// <summary>当前缓存的条目；没有则为 <c>null</c>。</summary>
    public PlanCacheEntry? Entry => _entry;

    /// <summary>
    /// **先问触发器，再决定要不要背这份开销。**
    ///
    /// <para>
    /// 注意顺序：判定在**调用方算方案之前**发生，所以"不重算"是真的省下了那次搜索，
    /// 而不是"算完了再丢掉"。后者是这一类缓存最常见的假实现。
    /// </para>
    /// </summary>
    /// <param name="kernel">内核（用于判断首个动作是否仍合法）。</param>
    /// <param name="current">当前版本。</param>
    /// <param name="currentState">当前状态（合法性必须问真实状态）。</param>
    /// <param name="staleAfterMs">陈旧上限；`&lt;= 0` 关闭周期刷新。</param>
    public PlanReplanDecision ShouldReplan(
        IPlanningKernel kernel,
        in PlanStateVersions current,
        in PlannerState currentState,
        long staleAfterMs)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var usable = _entry is { } existing && existing.IsUsableAt(kernel, currentState);
        var previousVersions = _entry is { } prior ? prior.Versions : (PlanStateVersions?)null;
        var since = _entry is { } last ? currentState.NowMs - last.BuiltAtMs : 0;

        return PlanReplanTrigger.Evaluate(
            previousVersions, current, usable, since, staleAfterMs);
    }

    /// <summary>存入一条（或覆盖）方案。</summary>
    public void Store(PlanCacheEntry entry) => _entry = entry;

    /// <summary>清空。</summary>
    public void Clear() => _entry = null;

    /// <summary>
    /// **取出可复用的方案**；没有可用方案时返回 <c>false</c>。
    ///
    /// <para>
    /// 它在 <see cref="ShouldReplan"/> 说不重算之后才该被调用。这里**再查一次可用性**
    /// 不是冗余：两次调用之间状态可能已经变了，而"我以为它还能用"正是这类缓存最危险的假设。
    /// </para>
    /// </summary>
    public bool TryTakeUsable(IPlanningKernel kernel, in PlannerState currentState, out PlanCacheEntry entry)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        if (_entry is { } candidate && candidate.IsUsableAt(kernel, currentState))
        {
            entry = candidate;
            return true;
        }

        entry = default;
        return false;
    }
}
