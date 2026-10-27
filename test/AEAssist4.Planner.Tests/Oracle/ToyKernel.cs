using AEAssist.ACR.Shared.Planning;

namespace AEAssist4.Planner.Tests.Oracle;

/// <summary>
/// 玩具机制：**最小但完整**的 <see cref="IPlanningKernel"/> 实现，用来给 oracle 提供可手算的最优值。
///
/// <para>
/// 机制刻意简单到能在纸上算完，但**搜索域是完整的**：GCD / oGCD / 道具 / 药水 / 等待五类都从
/// <see cref="CandidateActions"/> 出来，oracle 不自己裁剪。这样"oracle 找到最优"这句话
/// 就不是"在缩小的域里最优"。
/// </para>
/// <para>
/// 时间语义（与契约一致，且是手算的前提）：
/// </para>
/// <list type="bullet">
/// <item><description>GCD 动作在 <c>NowMs</c> 生效，然后把时间推进一个 GCD 时长（槽位被吃掉）。</description></item>
/// <item><description>非 GCD 动作在 <c>NowMs</c> 生效，然后把时间推进一个动画锁
/// （<see cref="AnimationLockMs"/>）。这一格是刻意的：若 oGCD 不推进时间，搜索会原地打转，
/// 而"两发 oGCD 各按自己的效果时间推进"恰恰要求时间真的在走。</description></item>
/// <item><description>等待把时间推到给定时刻，收益为 0。</description></item>
/// </list>
/// <para>
/// **生效时刻 = 提交时刻**，这是玩具机制的简化。真实机制的读条/动画锁会让两者分开，
/// 那个差别由 P1 的机制实现承担；P0 只需要保证内核不假设二者相同（接口里有独立的
/// <c>effectiveAtMs</c>）。
/// </para>
/// </summary>
internal sealed class ToyKernel : IPlanningKernel
{
    /// <summary>动画锁时长：非 GCD 动作推进的毫秒数。</summary>
    private const long DefaultAnimationLockMs = 500;

    private readonly ToyActionSpec[] _actions;
    private readonly long _horizonMs;
    private readonly long _animationLockMs;
    private readonly int _obligationActionId;
    private readonly long _obligationDeadlineMs;
    // 义务窗口的起点：玩具内核只有一个"从现在到截止"的窗口，起点固定 0。
    private readonly long _obligationStartMs;
    // 可选约束集：给了就真的生效（IsLegal 与 AdvanceToNextEvent 都读它）。
    private readonly PlanConstraintSet? _constraints;

    /// <summary>构造玩具机制。</summary>
    /// <param name="actions">全部动作规格。</param>
    /// <param name="horizonMs">搜索视界。</param>
    /// <param name="obligationActionId">必须在截止前打出的动作 id；0 表示没有义务。</param>
    /// <param name="obligationDeadlineMs">义务的硬截止时刻。</param>
    /// <param name="animationLockMs">非 GCD 动作推进会时间量。</param>
    /// <param name="constraints">可选约束集；给了就真的生效（<c>IsLegal</c> 与 <c>AdvanceToNextEvent</c> 都读它）。</param>
    public ToyKernel(
        ToyActionSpec[] actions,
        long horizonMs,
        int obligationActionId = 0,
        long obligationDeadlineMs = 0,
        long animationLockMs = DefaultAnimationLockMs,
        PlanConstraintSet? constraints = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        if (actions.Length == 0)
            throw new ArgumentException("A toy kernel needs at least one action.", nameof(actions));
        if (horizonMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(horizonMs), horizonMs, "The horizon must be positive.");
        if (animationLockMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(animationLockMs), animationLockMs, "The animation lock must be positive, otherwise time would not advance.");

        // **每个动作都必须真的推进时间。** 这里的推进量与 Apply 里算 advancedToMs 的那一行必须逐字对应：
        // 某个动作一旦让 Apply 推进 0 毫秒，它就成了一条"状态 → 同一状态"的自环——Apply 还返回 true，
        // 于是倒推会在同一个状态上无限递归（记忆表在递归返回之后才写，认不出在途状态）。
        foreach (var spec in actions)
        {
            var advanceMs = spec.Kind == PlanActionKind.Gcd ? spec.GcdMs : animationLockMs;
            if (advanceMs <= 0)
            {
                throw new ArgumentException(
                    $"Action {spec.ActionId} (kind {spec.Kind}) would advance time by {advanceMs} ms. "
                    + "Every action must move NowMs strictly forward: a zero-advance action is a self-loop in the "
                    + "search graph, so backward induction would recurse on the same state forever.",
                    nameof(actions));
            }
        }

        _actions = actions;
        _horizonMs = horizonMs;
        _obligationActionId = obligationActionId;
        _obligationDeadlineMs = obligationDeadlineMs;
        _obligationStartMs = 0;
        _animationLockMs = animationLockMs;
        _constraints = constraints;
    }

    /// <inheritdoc />
    public PlanConstraintSet? Constraints => _constraints;

    /// <summary>
    /// 可选的"估值读不出来"注入：对返回 <c>true</c> 的末端状态，
    /// <see cref="EstimateTerminalValue"/> 报 <see cref="float.NaN"/>（"算不出"），而不是 0（"确实没有未来"）。
    ///
    /// <para>
    /// 这两种情形在读数上必须可分辨，否则"估值缺失"就只能被当成"估值是零"，
    /// 而零是一个确定的乐观结论。默认 <c>null</c>：既有夹具全部照旧恒得 0，行为一字不变。
    /// </para>
    /// </summary>
    public Func<PlannerState, bool>? TerminalValueUnreadable { get; init; }

    /// <summary>
    /// 可选的**末端估值**（opt-in）：把这个视界末端状态值多少钱手算出来交给机制。
    ///
    /// <para>
    /// 默认 <c>null</c>：视界末端恒得 0（"确实没有未来"），既有夹具的读数一字不变。
    /// 给了它以后，它同时是 <see cref="EstimateTerminalValue"/> 的答案**和**
    /// <see cref="EstimateReturnToGo"/> 倒推的基例——两处必须走同一个式子
    /// （<see cref="TerminalValueOf"/>），否则 <c>TerminalValue</c> 与 <c>ReturnToGo</c>
    /// 会变成两个函数，而契约要求它们是同一个函数作用在不同参数上。
    /// </para>
    /// <para>
    /// 它存在的理由：验收契约 §2.1 第 5 条要求至少一个夹具的 <c>TerminalValue</c> 非零、
    /// 且最优分支只有计入它之后才是最优。恒零的末端让 <c>Score</c> 恒等于
    /// <c>CumulativeReward</c>，于是"最大化 Score"这条逻辑从未被执行过。
    /// </para>
    /// </summary>
    public Func<PlannerState, float>? TerminalValuation { get; init; }

    /// <summary>
    /// 可选的**视界分**（opt-in）：搜索区间没走完时，剩下那一段还值多少。
    ///
    /// <para>
    /// 默认 <c>null</c> → 0：玩具机制的末端总是落在视界上（<see cref="IsTerminal"/> 只认
    /// <c>NowMs &gt;= horizon</c>），区间没有剩余部分。夹具要一次跑齐三个分量时可以注入一个
    /// **手算常数**；它不是机制收益，所以不进倒推（标签只算机制真实结算出来的收益）。
    /// </para>
    /// <para>
    /// 给了它以后必须和"剩下的区间真值多少"对得上：这个数是契约里
    /// "搜索区间剩余部分的收益"，而标签（<see cref="EstimateReturnToGo"/>）算的是同一段未来的
    /// 真实结算值。两者一旦对不上，<c>Score</c> 与末端标签就会互相矛盾而不报错
    /// （见 `HorizonScoreAndTerminalValueBothEnterTheScore` 的算式）。
    /// </para>
    /// </summary>
    public Func<PlannerState, long, float>? HorizonScoreValuation { get; init; }

    /// <summary>
    /// 可选的**搜索窗口提前结束时刻**（opt-in，0 表示"就到视界"）：这一刻起不再往下规划，
    /// 但战斗本身继续走到视界。
    ///
    /// <para>
    /// 它与"战斗结束"是两件不同的事，这正是 <see cref="HorizonScore"/> 存在的场景：
    /// 搜索区间没走完，剩下的 <c>[SearchEndsAtMs, horizon)</c> 在分数里由视界分补上，
    /// 而在标签里由倒推按真实收益算出来。默认 0 → 行为与既有夹具一字不差。
    /// </para>
    /// </summary>
    public long SearchEndsAtMs { get; init; }

    // 本次调用真正的搜索末端时刻：视界与（可选的）提前结束里更早的那个。
    private long SearchEndMs(long horizonMs) =>
        SearchEndsAtMs > 0 && SearchEndsAtMs < horizonMs ? SearchEndsAtMs : horizonMs;

    /// <summary>造一个起点状态：时间 0、GCD 就绪、无在途、无状态。</summary>
    public PlannerState CreateStart()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdRemainingMs = 0;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.Mp = 10_000;
        state.CombatEndMs = _horizonMs;
        state.SelfStatusCount = 0;
        state.RecastGroupCount = 0;
        state.InFlightCount = 0;
        state.TimelineEventCount = 0;
        state.Versions = PlanStateVersions.Initial;

        // **登记义务本身。** 起点必须把这条义务写进表，否则 `IndexOfObligation` 恒返回 -1，
        // `Apply` 里那个 `if (obligation >= 0) Satisfy` 永远不成立，而 `ObligationMissed`
        // 把"表里没有"读成"错过"——带合法义务动作的夹具会**永远不可行**。
        //
        // 这一行是 P2-WP2 评审 D1 的修复：改写位图→表时漏了登记，301 条测试全绿没发现，
        // 因为三处用到义务的夹具**全部**同时设了 `NeverLegal = true`，
        // 旧位图唯一真正起作用的那个分支覆盖率为零。
        if (_obligationActionId != 0)
        {
            state.TryAddObligation(
                PlanConstraintKind.ActionObligation,
                _obligationActionId,
                _obligationStartMs,
                _obligationDeadlineMs,
                PlanFactStamp.Applied);
        }
        return state;
    }

    /// <inheritdoc />
    public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
    {
        // 约束集**先**判：硬禁令是外部意图，机制层没有资格放行它。
        // 这一步不能省——省了以后约束就只是在别处被"参考"了一下，实际搜索并不知道它存在。
        if (_constraints is { } constraints &&
            constraints.IsProhibited(state.NowMs, action.ActionId, action.Kind, action.Target.Enemy))
        {
            reason = "prohibited by a hard constraint";
            return false;
        }

        if (action.IsWait)
        {
            if (action.WaitUntilMs <= state.NowMs)
            {
                reason = "wait must move forward in time";
                return false;
            }

            if (action.WaitUntilMs > _horizonMs)
            {
                reason = "wait must not pass the horizon";
                return false;
            }

            // **等待的合法性按整段区间判定，不只按出发时刻。**
            // 上面那次点查询只回答"此刻能不能做"，而等待占的是 `(NowMs, WaitUntilMs]` 整段：
            // 一条足够长的等待可以在锁窗口**开始之前**发起、整段跨过 `ActionLock`，
            // 于是"连等待都不许"被绕开，而任何一条断言都还是绿的。
            // 端点按半开：等到锁开始那一刻（`WaitUntilMs == StartMs`）是合法的——
            // 那一刻什么都不做，锁还没有被碰；等到锁中间或跨过锁末尾都不合法。
            if (_constraints is { } overConstraints &&
                overConstraints.IsProhibitedOver(state.NowMs, action.WaitUntilMs, action.ActionId, action.Kind, action.Target.Enemy))
            {
                reason = "wait spans a hard action lock";
                return false;
            }

            reason = null;
            return true;
        }

        var spec = FindSpec(action);
        if (spec is null)
        {
            reason = "unknown action";
            return false;
        }

        if (spec.NeverLegal)
        {
            reason = "action is never legal in this toy mechanic";
            return false;
        }

        if (spec.Kind == PlanActionKind.Gcd && state.GcdRemainingMs > 0)
        {
            reason = "gcd is not ready";
            return false;
        }

        if (spec.CooldownMs > 0)
        {
            var slot = state.IndexOfRecastGroup(spec.ActionId);
            if (slot >= 0 && state.RecastGroups[slot].NextChargeAtMs > state.NowMs)
            {
                reason = "cooldown is not ready";
                return false;
            }
        }

        reason = null;
        return true;
    }

    /// <inheritdoc />
    public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
    {
        truncated = false;

        // 义务已经过期却没完成：这一刻起没有任何合法延续，返回 0 让搜索把它记成死路。
        if (ObligationMissed(state))
            return 0;

        var count = 0;

        foreach (var spec in _actions)
        {
            if (count >= destination.Length)
            {
                truncated = true;
                return count;
            }
            var action = PlanAction.Of(spec.ActionId, spec.Kind, spec.Target);
            // 候选里就滤掉明显非法的：oracle 仍会对每个候选再问一次 IsLegal，
            // 这里做的是"别把永远不会合法的动作塞满缓冲"。
            if (!IsLegal(state, action, out _))
                continue;
            destination[count++] = action;
        }

        // 等待候选：只围绕有意义事件生成（下一次 GCD 就绪、下一次复唱恢复、增益窗口开启、视界）。
        Span<PlanWaitInstant> instants = stackalloc PlanWaitInstant[PlanCapacity.MeaningfulInstants];
        var instantCount = 0;
        if (state.GcdRemainingMs > 0)
            instants[instantCount++] = PlanWaitInstant.At(state.NowMs + state.GcdRemainingMs, PlanWaitReason.NextReadiness);
        for (var index = 0; index < state.RecastGroupCount && instantCount < instants.Length; index++)
        {
            var slot = state.RecastGroups[index];
            if (slot.NextChargeAtMs > state.NowMs)
                instants[instantCount++] = PlanWaitInstant.At(slot.NextChargeAtMs, PlanWaitReason.NextReadiness);
        }

        // 增益窗口的开启是**机制边界**，必须作为等待候选送进来：
        // 没有它，"等窗口再打"这个正确选择根本不在搜索域里，oracle 的"最优"就是假的最优。
        foreach (var spec in _actions)
        {
            if (instantCount >= instants.Length)
                break;
            if (spec.WindowMultiplier == 1f || spec.WindowEndMs <= spec.WindowStartMs)
                continue;
            if (spec.WindowStartMs > state.NowMs && spec.WindowStartMs < _horizonMs)
                instants[instantCount++] = PlanWaitInstant.At(spec.WindowStartMs, PlanWaitReason.TransitionBoundary);
        }

        Span<PlanAction> waits = stackalloc PlanAction[PlanCapacity.WaitCandidates];
        Span<PlanWaitReason> waitReasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];
        var waitCandidates = PlanWaitGenerator.Generate(state.NowMs, _horizonMs, instants[..instantCount], waits, waitReasons);
        // 等待生成器自己的截断也要上报：否则"等待被丢掉"与"本来就没有等待"同形。
        truncated |= waitCandidates.Truncated;
        for (var index = 0; index < waitCandidates.Count; index++)
        {
            if (count >= destination.Length)
            {
                truncated = true;
                break;
            }

            destination[count++] = waits[index];
        }

        return count;
    }

    /// <inheritdoc />
    public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
    {
        nextState = state;
        effectiveAtMs = state.NowMs;

        if (action.IsWait)
        {
            nextState.AdvanceTo(action.WaitUntilMs);
            return true;
        }

        var spec = FindSpec(action);
        if (spec is null)
            return false;

        var advancedToMs = spec.Kind == PlanActionKind.Gcd ? state.NowMs + spec.GcdMs : state.NowMs + _animationLockMs;

        // GCD 的就绪时刻要**先按绝对时刻算好**再推进：GCD 动作从生效时刻起转一整圈，
        // 非 GCD 动作不占用 GCD（就绪时刻沿用旧的）。写完再减去推进量得到剩余。
        // 这一步写错的表现是"GCD 越长、可打的动作越少"——看起来像机制，其实是算术错。
        var gcdReadyAtMs = spec.Kind == PlanActionKind.Gcd
            ? state.NowMs + spec.GcdMs
            : state.NowMs + Math.Max(state.GcdRemainingMs, 0);

        // 先结算动作效果（在 NowMs 这一刻），再推进时间。
        if (spec.CooldownMs > 0)
        {
            var slot = state.IndexOfRecastGroup(spec.ActionId);
            if (slot < 0)
            {
                if (nextState.RecastGroupCount >= PlanCapacity.RecastGroups)
                    return false;
                slot = nextState.RecastGroupCount++;
                nextState.RecastGroups[slot] = new PlanRecastSlot
                {
                    GroupKey = spec.ActionId,
                    Charges = 1,
                    MaxCharges = 1,
                    PerChargeMs = spec.CooldownMs,
                    NextChargeAtMs = PlannerClock.UnknownMs,
                    Stamp = PlanFactStamp.Observed
                };
            }

            var entry = nextState.RecastGroups[slot];
            entry.NextChargeAtMs = advancedToMs + spec.CooldownMs;
            nextState.RecastGroups[slot] = entry;
        }

        // 义务记账：动作 id 对上就置位。
        // 义务记账：动作 id 对上就满足。P2-WP2 起义务在状态里是一条**表项**（种类/主体/窗口/状态），
        // 不再是单个 `ulong` 位——位图表达不了"什么时候截止"，而截止时刻正是
        // `ObligationDeadline` 事件与对应等待的输入。
        if (_obligationActionId != 0 && action.ActionId == _obligationActionId)
        {
            // **按窗口挑**，不是"挑第一条同主体的"。
            //
            // 同一个动作可以在多个窗口各欠一次（`[0,2000)` 与 `[3000,4000)`）。挑第一条会让
            // "在 t=3000 打出这一发"去满足 `[0,2000)` 那条——而它已经过期、`[3000,4000)` 那条没动。
            // 那正是 WP3 评审抓到的缺陷：义务身份补了终点之后，`IndexOfObligationBySubject`
            // 从"唯一正确的简化"变成了"会挑错的简化"。
            for (var index = 0; index < nextState.ObligationCount; index++)
            {
                var candidate = nextState.Obligations[index];
                if (candidate.Kind != PlanConstraintKind.ActionObligation
                    || candidate.Subject != _obligationActionId
                    || candidate.IsSatisfied
                    || !candidate.IsOpenAt(state.NowMs))
                {
                    continue;
                }

                nextState.Obligations[index].Satisfy(PlanFactStamp.Applied);
                break;
            }
        }
        nextState.AdvanceTo(advancedToMs);
        // 剩余量按"绝对就绪时刻 − 现在"现算；非 GCD 动作不改变就绪时刻。
        nextState.GcdRemainingMs = Math.Max(0, gcdReadyAtMs - advancedToMs);
        nextState.GcdDurationMs = spec.Kind == PlanActionKind.Gcd ? spec.GcdMs : state.GcdDurationMs;
        return true;
    }

    /// <inheritdoc />
    public float RewardOfTransition(
        in PlannerState before,
        in PlanAction action,
        in PlannerState after,
        long fromMs,
        long toMs)
    {
        if (action.IsWait)
            return 0f;
        var spec = FindSpec(action);
        // 收益按**生效时刻**取：这正是"机制约束/收益落在 EffectiveAtMs"的那条口径。
        return spec is null ? 0f : spec.RewardAt(toMs);
    }

    /// <inheritdoc />
    public float HorizonScore(in PlannerState state, long horizonMs) =>
        HorizonScoreValuation?.Invoke(state, horizonMs) ?? 0f;

    /// <inheritdoc />
    public bool IsTerminal(in PlannerState state, long horizonMs)
    {
        // 到了搜索末端、且义务没有悬空（悬空的不算"完成搜索"，它会在 CandidateActions 里变成死路）。
        if (ObligationMissed(state))
            return false;
        return state.NowMs >= SearchEndMs(horizonMs);
    }

    /// <inheritdoc />
    public bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs)
    {
        // 下一个事件 = GCD 就绪 / 复唱恢复 / 视界 三者中最早的那个。
        var nextMs = Math.Min(horizonMs, state.NextGcdAtMs);
        var kind = PlanEventKind.GcdReady;
        for (var index = 0; index < state.RecastGroupCount; index++)
        {
            var slot = state.RecastGroups[index];
            if (!PlannerClock.IsKnown(slot.NextChargeAtMs) || slot.NextChargeAtMs <= state.NowMs)
                continue;
            if (slot.NextChargeAtMs >= nextMs)
                continue;
            nextMs = slot.NextChargeAtMs;
            kind = PlanEventKind.ChargeRestored;
        }

        if (_constraints is { } lockedConstraints &&
            lockedConstraints.TryGetActionLockEnd(state.NowMs, out var lockEndMs) &&
            PlannerClock.IsKnown(lockEndMs))
        {
            // **行动锁的逃逸路径**：`ActionLock` 窗口内连等待都禁，所以"等待"这个动作走不出去，
            // 唯一出路是把时间推进到窗口末尾。这一步必须由本方法提供，否则窗口内就是死锁。
            //
            // 解禁时刻在这一刻**之后**就必须采用它：锁窗口内 GCD 往往已经就绪，此时 nextMs 会等于 now
            // （零推进），于是"只挑比 nextMs 更早的事件"这条判据永远不触发——那正好是死锁的形状。
            if (lockEndMs > state.NowMs)
            {
                nextMs = Math.Min(lockEndMs, horizonMs);
                kind = PlanEventKind.WaitBoundary;
            }
        }

        if (nextMs >= horizonMs)
        {
            nextMs = horizonMs;
            kind = PlanEventKind.WaitBoundary;
        }

        nextState = state;
        nextState.AdvanceTo(nextMs);
        atMs = PlanEventOrder.Key(nextMs, kind, 0);
        return true;
    }

    /// <inheritdoc />
    /// <remarks>
    /// 玩具内核默认没有"视界之外"的价值：视界到了就是结束，所以末端估值恒为 0。
    /// **0 在这里是"确实没有未来"，不是"没算出来"**——后者必须写 <c>NaN</c>，
    /// 由 <see cref="TerminalValueUnreadable"/> 注入（默认不注入，于是既有夹具一字不变）。
    /// 给了 <see cref="TerminalValuation"/> 就用它：那是一个**手算的**末端价格，
    /// 也是倒推的基例（同一个函数，见 <see cref="TerminalValueOf"/>）。
    /// </remarks>
    public float EstimateTerminalValue(in PlannerState state, long horizonMs) =>
        TerminalValueUnreadable?.Invoke(state) == true ? float.NaN : TerminalValueOf(state);

    // 末端价格：**唯一**的实现处。EstimateTerminalValue 与倒推的基例都走它，
    // 于是"TerminalValue 是 ReturnToGo 作用在视界末端状态上"这句话在代码里只有一种写法：
    // 两处各写一个式子，迟早会分叉成两个函数，而分叉之后没有任何断言看得见。
    private float TerminalValueOf(in PlannerState state) => TerminalValuation?.Invoke(state) ?? 0f;

    /// <inheritdoc />
    /// <remarks>
    /// 训练标签 = 从这一刻起沿**最优续解**还能拿到的收益。它必须是真值，不是替代量：
    /// 契约（<c>planner-v1.md</c> "收益与标签"）明令禁止用"还能打几下 × 单发威力"这类闭式式子顶替，
    /// 因为那种式子会把**增益窗口倍率整段漏掉**，于是系统性低估临近窗口的状态，
    /// 而 Bellman 检验恰好会在那些状态上失败（起点可能因为巧合通过）。
    ///
    /// <para>
    /// 所以这里就**真算**：对机制做一次带记忆的倒推，取
    /// <c>max over a in 合法域 [ r(s,a) + ReturnToGo(s') ]</c>，到视界为 0。
    /// 玩具机制的状态很小（几个动作、几十秒），一次倒推的代价可以接受；
    /// 超出保护预算时返回 <see cref="float.NaN"/>——**算不出就说算不出**，不许拿近似值冒充。
    /// </para>
    /// </remarks>
    public float EstimateReturnToGo(in PlannerState state, long horizonMs)
    {
        if (!PlannerClock.IsKnown(horizonMs))
            return float.NaN;

        _valueMemo.Clear();
        _valueBudget = MaxValueNodes;
        _valueStorage ??= new ValueStorage(MaxValueDepth + 1);
        _valueStorage.States[0] = state;
        return ValueOf(horizonMs, _valueStorage);
    }

    // 显式栈的每一张表都按"深度上限 + 1"格分配（多出来的一格给"后继"落位）。
    // 按需分配而不是在字段上就地初始化：这个类必须能"什么都不做"地构造出来，
    // 而每份 PlannerState 约 4.5 KB，一份 65 格的表就是 300 KB，不是每个夹具都需要。
    private sealed class ValueStorage(int depthSlots)
    {
        public readonly PlannerState[] States = new PlannerState[depthSlots];
        public readonly PlanAction[] Actions = new PlanAction[depthSlots];
        public readonly long[] EffectiveAt = new long[depthSlots];
        public readonly float[] Best = new float[depthSlots];
        public readonly int[] Index = new int[depthSlots];
        public readonly int[] Count = new int[depthSlots];
        public readonly bool[] Truncated = new bool[depthSlots];
        public readonly bool[] Entered = new bool[depthSlots];
        public readonly PlanAction[] Candidates = new PlanAction[MaxValueDepth * PlanCapacity.CandidateActions];
    }

    /// <summary>
    /// 倒推整个价值函数：<c>V(s) = max over a in 合法域 [ r(s,a) + V(s') ]</c>，视界处为 0。
    ///
    /// <para>
    /// 死路（义务已错过、或一个合法动作都没有）得 <see cref="float.NegativeInfinity"/>：
    /// 它表示"从这里走不出可行方案"，参与 <c>max</c> 时会自动被淘汰；
    /// 若所有后继都是死路，这个状态本身就是死路，标签也是 <c>-∞</c>。
    /// </para>
    /// <para>
    /// 两条保护（深度耗尽、零推进自环）一律让**整次倒推**返回 <see cref="float.NaN"/>（"算不出"），
    /// **不**用 <c>-∞</c>：那说的是"这次没算出真值"，不是"这个状态没有未来"。
    /// 后者的区别对训练是有意义的——<c>-∞</c> 是一个确定的结论，<c>NaN</c> 不是。
    /// 因为 <c>NaN</c> 也是一个"这个值不可信"的信号，它必须冒泡到顶：
    /// 任何祖先都无权把一个算不出的分支当成"没走过"。
    /// </para>
    /// <para>
    /// **这里用显式栈而不是递归**：每份 <see cref="PlannerState"/> 约 4.5 KB，
    /// 递归帧里放下标量 + 一份状态就会吃掉十几 KB 栈，默认 1 MB 栈只够几十层——
    /// 而 750 ms 锁 × 30 秒这种契约声明量级的夹具本身就要 40 层。层数一旦由数据决定，
    /// 栈深就成了"输入多深就崩多深"；栈溢出在 .NET 里直接杀进程、<c>try/catch</c> 抓不到。
    /// 所以层数只能由 <see cref="MaxValueDepth"/> 决定，栈帧大小必须与层数无关。
    /// </para>
    /// </summary>
    private float ValueOf(long horizonMs, ValueStorage storage)
    {
        var depth = 0;
        storage.Entered[0] = false;

        while (true)
        {
            ref var state = ref storage.States[depth];

            if (!storage.Entered[depth])
            {
                storage.Entered[depth] = true;
                storage.Best[depth] = float.NegativeInfinity;
                storage.Index[depth] = 0;
                storage.Truncated[depth] = false;

                // 视界已到：没有未来了。这是**唯一**得末端价格的终止情形——
                // 默认末端价格是 0（"确实没有未来"），给了 TerminalValuation 就取它。
                // 它必须走 TerminalValueOf：倒推的基例和 EstimateTerminalValue 是同一个式子，
                // 否则 Search 用 TerminalValue 做截断补偿、训练用 ReturnToGo 做标签时，
                // 两者会悄悄变成两个函数，而 Bellman 检验一条都抓不到。
                if (state.NowMs >= horizonMs)
                {
                    if (!Ascend(storage, ref depth, TerminalValueOf(state), out var zeroResult))
                        continue;
                    return zeroResult;
                }

                if (ObligationMissed(state))
                {
                    if (!Ascend(storage, ref depth, float.NegativeInfinity, out var deadResult))
                        continue;
                    return deadResult;
                }

                // 深度保护：**独立于节点预算**。节点预算限制"总共算多少"，这个限制"一条链有多深"；
                // 栈空间只和后者有关，所以只数节点是防不住栈溢出的。
                if (depth >= MaxValueDepth)
                    return float.NaN;

                if (--_valueBudget < 0)
                    return float.NaN;

                if (TryMemo(state, out var memoValue))
                {
                    if (!Ascend(storage, ref depth, memoValue, out var memoResult))
                        continue;
                    return memoResult;
                }

                // 候选表按深度切片，**每层不新增分配**（早先是每层一条 stackalloc PlanAction[64]：
                // 64 × 48 字节 × 层数，750 ms 锁 × 30 秒的 40 层就足以撞穿调用栈）。
                // 切片互不重叠，所以子层覆写不了父层的待迭代项。
                storage.Count[depth] = CandidateActions(state, CandidateSlice(storage, depth), out var domainTruncated);
                storage.Truncated[depth] = domainTruncated;
            }

            // 在本层的候选里找下一个走得通的后继：找到就下潜，走完就收尾。
            var descended = false;
            while (storage.Index[depth] < storage.Count[depth])
            {
                var action = CandidateSlice(storage, depth)[storage.Index[depth]++];
                if (!IsLegal(state, action, out _))
                    continue;

                // 后继直接写进下一层的槽位，**不在栈上再放一份状态**。
                if (!Apply(state, action, out storage.States[depth + 1], out var effectiveAtMs))
                    continue;

                storage.Actions[depth] = action;
                storage.EffectiveAt[depth] = effectiveAtMs;

                // 自环检测：后继与链上某个祖先同一时刻、同一状态，说明动作集合里有一条零推进的边。
                // 记忆表认不出它（记录在递归返回之后才写），所以必须另比一次在链状态。
                // 这一层即使有了构造函数的零推进检查也要留：未来的真实机制同样可能给出零推进转移。
                if (OnValueChain(storage, depth + 1))
                    return float.NaN;

                depth++;
                storage.Entered[depth] = false;
                descended = true;
                break;
            }

            if (descended)
                continue;

            // 候选走完：本层的价值定了。域被截断时**算不出**真值——
            // 宁可报 NaN，也不许拿"在缩小后的域里最优"冒充标签。
            if (storage.Truncated[depth])
                return float.NaN;

            var value = storage.Best[depth];
            _valueMemo.Add(new ValueMemoEntry(state, value));
            if (!Ascend(storage, ref depth, value, out var result))
                continue;
            return result;
        }
    }

    // 把一个已完成的值交回上一层：第 0 层就是答案，否则并进父层的最佳值并把游标退回父层。
    // 返回 true 表示整次倒推结束（<paramref name="result"/> 是答案）。
    private bool Ascend(ValueStorage storage, ref int depth, float value, out float result)
    {
        result = value;
        if (depth == 0)
            return true;

        var parent = depth - 1;
        // 死路不算候选：与原来的 `if (IsNegativeInfinity(successor)) continue;` 同义。
        if (!float.IsNegativeInfinity(value))
        {
            // 这一步的收益按**生效时刻**取，与机制的口径一致（奖励落在 EffectiveAtMs）。
            ref var parentState = ref storage.States[parent];
            ref var childState = ref storage.States[depth];
            var candidate = RewardOfTransition(parentState, storage.Actions[parent], childState, parentState.NowMs, storage.EffectiveAt[parent]) + value;
            if (candidate > storage.Best[parent])
                storage.Best[parent] = candidate;
        }

        depth = parent;
        return false;
    }

    // 记忆命中：同一个状态只倒推一次，键用整份状态值相等（外加时刻）。
    private bool TryMemo(in PlannerState state, out float value)
    {
        for (var index = 0; index < _valueMemo.Count; index++)
        {
            if (_valueMemo[index].State.NowMs == state.NowMs && _valueMemo[index].State.ValueEquals(state))
            {
                value = _valueMemo[index].Value;
                return true;
            }
        }

        value = 0f;
        return false;
    }

    // 倒推用的显式栈；按需分配（见 ValueStorage 的注释）。
    private ValueStorage? _valueStorage;

    // 第 depth 层的候选切片：容量恒为 PlanCapacity.CandidateActions，深度层互不重叠。
    private static Span<PlanAction> CandidateSlice(ValueStorage storage, int depth) =>
        storage.Candidates.AsSpan(depth * PlanCapacity.CandidateActions, PlanCapacity.CandidateActions);

    // 槽位 candidate 上的状态是否与链上某个祖先完全相同。
    // 必须连 NowMs 一起比：ValueEquals 刻意不看时刻（"同一个可行动状态"不该因时刻不同而分裂），
    // 而"零推进"恰恰只有时刻一起比才认得出来。
    private static bool OnValueChain(ValueStorage storage, int candidate)
    {
        for (var index = 0; index < candidate; index++)
        {
            if (storage.States[index].NowMs == storage.States[candidate].NowMs
                && storage.States[index].ValueEquals(storage.States[candidate]))
            {
                return true;
            }
        }

        return false;
    }

    private readonly List<ValueMemoEntry> _valueMemo = [];
    private int _valueBudget;

    // 倒推保护预算：玩具状态小，正常远用不到；超了说明机制退化，宁可报"算不出"。
    private const int MaxValueNodes = 100_000;

    // 倒推的**深度**上限：与 MaxValueNodes 分开。预算管"总共展开多少节点"，
    // 深度管"一条链有多长"；一个 100000 的节点预算可以被一条 60 层的链轻松穿过，
    // 于是先撞上的总是别的东西——只数节点防不住深层退化。
    //
    // 128 层远大于任何玩具夹具：500 ms 锁 × 30 秒是 60 层、750 ms 锁 × 30 秒是 40 层，
    // 而验收契约声明的小问题规模上限就是 30 秒。撞上它说明机制退化成"每步只推进一点点"，
    // 此时报"算不出"（NaN），而不是给出一个在缩短后的链上算出的假值。
    private const int MaxValueDepth = 128;

    private readonly record struct ValueMemoEntry(PlannerState State, float Value);

    // 义务存在、截止已过、且没完成。
    // 义务存在、截止已过、且没完成。
    // 读的是**表项的状态**而不是位图：`Missed` 与"还没到期"必须分开（前者是证据，后者是还有机会）。
    private bool ObligationMissed(in PlannerState state)
    {
        if (_obligationActionId == 0 || state.NowMs < _obligationDeadlineMs)
            return false;

        var obligation = state.IndexOfObligationBySubject(
            PlanConstraintKind.ActionObligation, _obligationActionId);
        return obligation < 0 || !state.Obligations[obligation].IsSatisfied;
    }
    // 按 (动作 id, 目标) 找规格：同一动作打不同目标可以是两个不同的规格，
    // 只按 id 找会把"打 A 的加成"错算到"打 B"上。
    private ToyActionSpec? FindSpec(in PlanAction action)
    {
        foreach (var spec in _actions)
        {
            if (spec.ActionId == action.ActionId && spec.Target.Equals(action.Target))
                return spec;
        }

        return null;
    }
}
