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
    /// **游标：下一条尚未执行的步的下标。**
    ///
    /// <para>
    /// 没有它，"这条方案还能不能用"只能靠"首个动作是否合法"来猜，而那是**错的**：
    /// 首步执行完之后它仍然留在数组里，于是下一帧会去检查一个已经放过的动作。
    /// 评审实测的反例正是这样来的——一条在 `now=0` 建、视界 12000 的方案，
    /// 在 `now=1500` 时曾被判"可用"，而它的 `steps[1]` 是 `advance->600`、**早已过去**；
    /// 同一条方案被 `PlanIndependentReplay` 拒绝。缓存交出去的方案自己的校验器不认。
    /// </para>
    /// <para>
    /// 游标让"已执行"与"待执行"成为两件可区分的事，
    /// 可行性检查因此只需看**游标处**那一步。
    /// </para>
    /// </summary>
    public int StepIndex { get; init; }

    /// <summary>
    /// **这条方案来自一次"证完了"的搜索吗。**
    ///
    /// <para>
    /// <c>true</c> = 产出它的那次搜索**穷尽了前沿**（<c>PlanSearchStopReason.Exhausted</c>），
    /// 也就是在那个视界与深度下再没有更好的方案；<c>false</c> = 在时间预算或深度上限处
    /// 交回了"目前最好"。
    /// </para>
    /// <para>
    /// <b>为什么默认值是 <c>false</c>。</b> 默认值必须取"不安全的那一侧不能自动成立"的方向：
    /// 什么都没声明绝不能被读成"证完了"。手搓一条方案、或某个调用方漏填，都应得到"这是暂定方案"，
    /// 而不是悄悄获得一个最优性声明。
    /// </para>
    /// <para>
    /// <b>为什么它必须进缓存条目。</b> 在此之前
    /// <c>PlanDeadline.Result.StopReason</c> 与 <c>PlanDeadline.Result.IsIncumbent</c>
    /// 在缓存与执行回路里**零读者**——搜索知道自己交回的是暂定方案，交出来的那一刻这件事就丢了，
    /// 于是执行方只能把"缓存里有条目"读成"我们已经知道最优方案"。这两个断言在真实预算下
    /// 不是一回事：实测视界 1800 ms 的搜索要展开 217717 个节点才可能穷尽，远超一帧预算。
    /// </para>
    /// <para>
    /// <b>今天的调用方（第 84 轮更新，先前这里写的是"零调用方"）。</b>
    /// <c>src/</c> 里有一个：<c>BardPlannerBridge.RunPlannerLoop</c>，它先调
    /// <c>PlanDeadlineSearch.Run</c>，再 <c>loop.Adopt(new PlanCacheEntry(...) { IsConclusive = plan.IsComplete })</c>。
    /// 所以"生产路径上的每一条方案都是暂定方案"**已经不是假设**：那条路径上确实在产出方案，
    /// 而它只对**穷尽前沿**的那一种填 <c>true</c>。
    /// 但要同时读清两件事，否则这个事实会被读大：
    /// ① 那条路径**只有注入时钟时才存在**（<c>BardPlannerBridge</c> 的 <c>clock</c> 为 <c>null</c>
    /// 时回路整个不构造），而生产入口今天不传时钟（理由见 <c>BardPolicyOptions.Clock</c>），
    /// 所以它是**存在但未接入任何决策**的方案源；
    /// ② 即便如此，"缓存里有条目 ⇒ 证完了"这个推论仍然是假的，只是它的**当前后果**是
    /// "一条没有消费者的路径上的暂定方案"而不是"正在被执行的暂定方案"。
    /// 它今天能成立的部分没变：任何一个调用方都无法从这个类型里读出"证完了"，除非它自己说出来。
    /// </para>
    /// <para>
    /// 只带一个布尔、不带上整个 <c>PlanSearchStopReason</c>：回路要回答的问题是
    /// "能不能把它当结论"，那是一个是非题；"为什么没证完"是诊断，属于产出方案的那一侧
    /// （它手里就有完整结果），不该塞进这张跨帧存活的表里——那样还会把
    /// <c>NodeBudget</c> 与 <c>Depth</c> 这两个**从未被任何实现产出过**的取值引到生产结构里。
    /// </para>
    /// </summary>
    public bool IsConclusive { get; init; }

    /// <summary>还剩多少步没执行。</summary>
    public readonly int RemainingCount => Math.Max(0, Steps.Length - StepIndex);

    /// <summary>游标处那一步；没有剩余步时为 <c>null</c>。</summary>
    public readonly PlanStep? NextStep => StepIndex >= 0 && StepIndex < Steps.Length ? Steps[StepIndex] : null;

    /// <summary>把游标推进一格（执行完一步之后调用）。</summary>
    public readonly PlanCacheEntry AdvanceCursor() => this with { StepIndex = StepIndex + 1 };

    /// <summary>
    /// **跳过所有已经落在过去的推进步**，让游标对准下一个真正可执行的步。
    ///
    /// <para>
    /// 为什么需要它：时间可能被**别的东西**推进过（前一条方案的推进已经生效，而那条方案被替换了）。
    /// 此时动作序列仍然有效，但时间锚点旧了——不跳过的话，执行方会拿到一个"推进到过去某刻"的步，
    /// 而内核正确地拒绝它（评审实测的正是这个形状）。
    /// </para>
    /// <para>返回 `null` 表示没有可执行的剩余步（动作都做完了，或只剩推进步）。</para>
    /// </summary>
    public readonly PlanCacheEntry? AlignTo(long nowMs)
    {
        var index = StepIndex;
        while (index < Steps.Length)
        {
            var step = Steps[index];
            if (step.IsAdvance && step.AdvancedToMs <= nowMs)
            {
                index++;
                continue;
            }

            break;
        }

        if (index >= Steps.Length)
            return null;

        return this with { StepIndex = index };
    }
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

        // 空方案（"什么都不做"）只在**还没到视界**时可用；
        // 上面的检查已经保证这一点，所以这里可以直接返回 true。
        if (Steps.Length == 0)
            return true;

        // **必须先对齐游标，再看那一步。**
        //
        // 这是一处实测过的坑：游标可能停在几个已经落在过去的推进步上（时间被别的东西推进过，
        // 而这条方案是在更早的锚点上建的）。对着**原始**游标判"下一步还能不能用"，
        // 会拿到一个 `advance->过去` 的步、得出"方案不可用"，于是把一条本来还能执行的方案整个丢掉、
        // 白重算一次搜索——读数上只表现为"缓存从不命中"。
        //
        // 顺带覆盖了"游标之后没有剩余步"：`AlignTo` 在那时返回 `null`。
        var aligned = AlignTo(current.NowMs);
        if (aligned is not { } entry)
            return false;

        var pending = entry.Steps[entry.StepIndex];

        // **只检查对齐后游标处那一步**：它才是"马上要执行"的那一个。
        // 之前的步已经执行过，再检查它们会得出与实际无关的结论（那正是没有游标时的错误）。
        if (pending.IsAdvance)
            return pending.AdvancedToMs > current.NowMs;

        // 游标处那个动作必须在**真实当前状态**下合法：合法性依赖资源、连击、目标存活，
        // 那些都在 `current` 里，造一个空状态去问会得到与实际无关的答案。
        return kernel.IsLegal(current, pending.Action, out _);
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
