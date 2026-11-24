namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// **抽象转移核**：规划器认识"状态 / 动作 / 事件"的形状，但不认识任何具体机制；机制以这个接口插进来。
/// 内核不去猜"这个动作现在能不能放"、不假设 GCD 是 2500 ms、不假设"下一个事件是 GCD 就绪"，
/// 只负责把实现给的答案组合成搜索。
///
/// <para>
/// **所有方法必须是纯函数**：同样的输入给同样的输出，不许读时钟、不许用随机数、不许靠可变字段缓存。
/// 这不是风格要求——oracle 的"可证最优"依赖它，一旦有隐藏状态，最优性证明就失效了。
/// </para>
/// </summary>
public interface IPlanningKernel
{
    /// <summary>
    /// 这个动作在当前状态下是否合法。原因写到 <paramref name="reason"/>（诊断用），搜索只看真假。
    /// </summary>
    bool IsLegal(in PlannerState state, in PlanAction action, out string? reason);

    /// <summary>
    /// 把当前状态下所有合法动作写进 <paramref name="destination"/>，返回写入条数；写不下时只写前 N 个。
    /// 这是搜索域的**唯一**定义处，且必须覆盖完整域：GCD / oGCD / 道具 / 药水 / 等待。
    /// 少写一类，oracle 的"最优"就退化成"在缩小后的域里最优"。
    ///
    /// <para>
    /// <paramref name="truncated"/> 是**必须**实现的报告位：域比缓冲大时置真。"写满了"与"域正好这么大"
    /// 在返回条数上不可区分，而"最优已证明"正依赖这个区别——不报告截断，就等于让一次缩水的搜索自称穷举。
    /// 写进来的每一条都应当已经过 <see cref="IsLegal"/>：搜索展开时**仍然**会自己再判一次
    /// （`Apply` 比 `IsLegal` 宽松），先滤一遍是为了别把永远不会合法的动作塞满缓冲、把真正的候选挤掉，
    /// 以及让截断位报得准。所以"先全写进来、让调用方去筛"不是省事的理由。
    /// </para>
    /// </summary>
    int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated);

    /// <summary>
    /// 应用一个动作（假定已通过 <see cref="IsLegal"/>）。<paramref name="effectiveAtMs"/> 是这个动作
    /// **生效**的时刻——机制约束落在它上面，而不是落在提交时刻（两者往往不同：读条、动画锁、宿主延迟）。
    /// 返回 <c>false</c> 表示动作没有产生效果（例如目标此刻消失），调用方应把它当作非法分支丢弃。
    /// </summary>
    bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs);

    /// <summary>
    /// 从 <paramref name="fromMs"/> 到 <paramref name="toMs"/> 这段时间的收益，**同时包含**被动累积
    /// （DoT/自动攻击）与这个动作自身的效果。只给一个"这段区间收益"的方法，而不是拆成"动作收益 +
    /// 区间收益"两个：拆开会让"这一发的伤害算在生效前还是生效后"变成两处定义，而它们必须一致。
    /// </summary>
    float RewardOfTransition(
        in PlannerState before,
        in PlanAction action,
        in PlannerState after,
        long fromMs,
        long toMs);

    /// <summary>视界末端的估值（截断补偿）：不是"多打几下"的收益，而是"之后还能怎样"的估计。</summary>
    float HorizonScore(in PlannerState state, long horizonMs);

    /// <summary>是否已到终止条件（战斗结束、视界到、死亡、无法继续）。返回 <c>true</c> 时不再展开。</summary>
    bool IsTerminal(in PlannerState state, long horizonMs);

    /// <summary>
    /// 从当前状态出发的下一个有意义事件（推进后状态 + 事件键）；<c>false</c> 表示视界内没有下一个事件。
    /// 它不参与奖励计算，只回答"时间该跳到哪"：等待生成器的输入、终止判定、参考搜索的推进都用它。
    /// 实现必须按 <see cref="PlanEventOrder"/> 的总序结算同刻事件——两发 oGCD 各按自己的效果时间推进，
    /// 不能被压成同一刻。
    /// </summary>
    bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs);

    /// <summary>
    /// 视界截断补偿 <c>V(状态, 剩余环境与契约)</c>：从本状态到终点与契约结束的**期望收益**。
    /// 与 <see cref="HorizonScore"/> 的分工：后者回答"搜索区间剩下的那段值多少"，本方法回答"区间**之外**、
    /// 直到战斗与契约结束还值多少"，相加就是 <c>Score = CumulativeReward + HorizonScore + TerminalValue</c>。
    /// 读不到时返回 <see cref="float.NaN"/>——**不许**用 <c>0</c> 顶替（<c>0</c> 表示"确实没有未来了"）。
    /// </summary>
    float EstimateTerminalValue(in PlannerState state, long horizonMs);

    /// <summary>
    /// 训练标签 <c>ReturnToGo</c>：从**被标注的状态**出发到终点与契约结束的期望收益。
    /// 单位与真实收益相同（**不是**毫秒、**不是**时刻）：标签算术 <c>ReturnToGo(s) − ReturnToGo(s') = r</c>
    /// 只有在单位真的是收益时才成立。读不到时返回 <see cref="float.NaN"/>；调用方不得把未知当成 0
    /// 参与训练或差距归因。
    /// </summary>
    float EstimateReturnToGo(in PlannerState state, long horizonMs);

    /// <summary>
    /// 内核当前生效的约束集；<c>null</c> 表示"没有约束集"，不是"约束都放开了"。
    /// 存在的唯一理由是让约束版本真的进到状态里：规划入口构造起点时用它织进
    /// <see cref="PlanStateVersions.ConstraintVersion"/>，"约束换了"才会自动让缓存失效。
    /// </summary>
    PlanConstraintSet? Constraints => null;

    /// <summary>
    /// 动作 id → 动作种类；<c>null</c> 表示不持有动作表，类别重叠便不参与检测（**不是**"没有冲突"）。
    /// <see cref="PlanConstraintSet.DetectConflicts"/> 需要它：类别禁令的主体是 <see cref="PlanActionKind"/>，
    /// 动作义务/禁令的主体是动作 id，数值域不同，只比数值必然漏检。冲突检测在规划入口内部，调用方插不进去。
    /// </summary>
    PlanActionKindResolver? ActionKinds => null;

    /// <summary>
    /// 当前状态下的风险预算（已知伤害之后的存活余量，按声明的不确定性包络算）。
    /// 默认 <see cref="PlanRiskBudget.Unknown"/> 表示给不出生存投影，不可行判决里的生存分支随之不参与判定——
    /// 未知不等于安全，但也构不成证据。算它要"即将到来的伤害"与"可获得的治疗"，规划入口拿不到，只能由内核给。
    /// </summary>
    PlanRiskBudget RiskBudget(in PlannerState state) => PlanRiskBudget.Unknown;

    /// <summary>
    /// 这个动作会不会挂上那个状态（按状态 id 判）。效果义务的主体是状态 id，而"哪个动作能挂哪个状态"是职业事实，
    /// 规划层只能问持有事实表的内核。默认 <c>false</c> 是保守方向：它让带效果义务的方案看起来覆盖不到，
    /// 而默认 true 会凭空报 Reachable——那是更危险的假结论。
    /// </summary>
    bool AppliesStatus(in PlanAction action, int statusId) => false;

    /// <summary>
    /// 环境标识哈希：时间轴、敌人事实、阶段这类"不在状态内容里、但一换就得重算"的东西。
    /// <c>0</c> 表示"不声明环境版本"——跳过分量填充，不是"哈希恰好是 0"；该分量恒为 0 时
    /// <c>PlanReplanReason.EnvironmentChanged</c> 那一档不可达。
    /// </summary>
    ulong EnvironmentHash => 0UL;

    /// <summary>
    /// 这一帧看到的环境哈希：与 <see cref="EnvironmentHash"/> 同义但能看到状态。
    /// 无状态那份只能折构造期常量，而环境住在状态里，默认转发即可，玩具内核不必覆写。
    /// **不要把 <c>NowMs</c> 折进去**：那是进度不是环境，折进去会让每帧环境都"变了"，缓存永不命中。
    /// </summary>
    ulong EnvironmentHashAt(in PlannerState state) => EnvironmentHash;

    /// <summary>
    /// 内核当前机制模型的哈希；<c>0</c> 表示没有模型（玩具机制），折进
    /// <see cref="PlanStateVersions.ModelVersion"/> 时会被跳过，不是"模型哈希恰好是 0"。
    /// 理由与 <see cref="Constraints"/> 相同：契约要求"模型换了 → 缓存不能复用"，靠每个调用点自觉是不可靠的约定。
    /// </summary>
    ulong ModelHash => 0UL;

    /// <summary>
    /// <see cref="Apply"/> 的按场景枚举重载：机会节点由 <paramref name="source"/> 裁决，而不是走 <c>floor(n·p)</c> 单轨迹。
    /// 做成重载而非给 <see cref="Apply"/> 加参数，是因为"我现在是哪一档"由"有没有场景"决定，不该让每个调用点回答。
    /// 默认实现忽略来源转发，纯机制内核一行不用改；<c>null</c> 必须与不传完全等价（退回求积），不是"随机坏了"。
    /// </summary>
    bool Apply(
        in PlannerState state,
        in PlanAction action,
        IPlanRandomSource? source,
        out PlannerState nextState,
        out long effectiveAtMs)
    {
        _ = source;
        return Apply(state, action, out nextState, out effectiveAtMs);
    }

    /// <summary>
    /// <see cref="AdvanceToNextEvent"/> 的按场景枚举重载：推进途中跨过的机会节点由 <paramref name="source"/> 裁决；
    /// 默认实现忽略来源、转发。
    /// </summary>
    bool AdvanceToNextEvent(
        in PlannerState state,
        long horizonMs,
        IPlanRandomSource? source,
        out PlannerState nextState,
        out PlanEventKey atMs)
    {
        _ = source;
        return AdvanceToNextEvent(state, horizonMs, out nextState, out atMs);
    }

    /// <summary>
    /// <see cref="AdvanceTo(in PlannerState, long, in PlanRandomOutcome, IPlanEventSink?)"/> 的按场景枚举重载；
    /// 默认转发到无场景那条（<c>null</c> 与不传等价）。只有会跨过判定边界的机制才需要覆写。
    /// </summary>
    PlanTransitionResult AdvanceTo(
        in PlannerState state,
        long toMs,
        IPlanRandomSource? source,
        IPlanEventSink? events)
    {
        _ = source;
        return AdvanceTo(state, toMs, PlanRandomOutcome.None, events);
    }

    /// <summary>
    /// 动作转移的唯一入口：下一状态 + 生效时刻 + 区间收益 + 待裁决随机。默认实现就是
    /// <see cref="Apply"/> 加 <see cref="RewardOfTransition"/> 的组合，调用方不必各自记得按
    /// <c>(before.NowMs, effectiveAtMs)</c> 算收益——漏掉这一步的分支会让"打动作"看起来与"什么都不做"同价。
    ///
    /// <para>
    /// <paramref name="outcome"/> 是显式随机裁决：纯机制不掷骰，需要随机时用返回里的
    /// <see cref="PlanTransitionResult.RandomRequest"/> 说明要什么分布，由世界裁决后作为下一次调用的输入。
    /// 默认实现转调的两条路都不登记随机判定，所以 <c>PlanRandomRequest.None</c> 是唯一可能的返回值。
    /// 不成立时返回 <see cref="PlanTransitionResult.Invalid"/>，**不抛**：搜索里非法分支是常态，异常控流会毁掉热路径。
    /// </para>
    /// </summary>
    PlanTransitionResult ApplyAction(
        in PlannerState state,
        in PlanAction action,
        in PlanRandomOutcome outcome,
        IPlanEventSink? events)
    {
        _ = outcome;
        if (!Apply(state, action, out var nextState, out var effectiveAtMs))
        {
            return PlanTransitionResult.Invalid(state, "action produced no effect");
        }

        var reward = RewardOfTransition(state, action, nextState, state.NowMs, effectiveAtMs);
        return new PlanTransitionResult(nextState, effectiveAtMs, reward, PlanRandomRequest.None);
    }

    /// <summary>
    /// 时间推进的唯一入口：推进到 <paramref name="toMs"/>，中途每个事件边界都按 <see cref="PlanEventOrder"/> 结算，
    /// 并累积这一段"什么都不按也会拿到"的收益。默认实现逐段走 <see cref="AdvanceToNextEvent"/>，每段用
    /// <c>RewardOfTransition(before, default, after, before.NowMs, after.NowMs)</c> 计价——与动作分支同一条算式。
    ///
    /// <para>
    /// **必须逐段而不是一次跳到底**：一次跳到底会把"区间里 3 次到期 + 2 跳 DoT"压成一个数，被动收益对得上但顺序全丢，
    /// 而顺序正是"同刻刷新续上/到期作废"这类判据的唯一依据。目标时刻不在未来、或中途读不到收益（<c>NaN</c>）时返回
    /// <see cref="PlanTransitionResult.Invalid"/>；这份默认实现同样不登记随机判定，永远不会返回
    /// <see cref="PlanTransitionResult.Pending"/>。
    /// </para>
    /// </summary>
    PlanTransitionResult AdvanceTo(
        in PlannerState state,
        long toMs,
        in PlanRandomOutcome outcome,
        IPlanEventSink? events)
    {
        _ = outcome;
        _ = events;

        if (!PlannerClock.IsKnown(toMs))
        {
            return PlanTransitionResult.Invalid(state, "advance target time is unknown");
        }

        if (toMs <= state.NowMs)
        {
            return PlanTransitionResult.Invalid(state, "advance must move strictly forward");
        }

        var current = state;
        var reward = 0f;
        while (current.NowMs < toMs)
        {
            if (!AdvanceToNextEvent(current, toMs, out var next, out _))
            {
                // 视界内没有下一个事件：直接落到目标时刻，收益仍按同一算式结算。
                var tail = current;
                tail.AdvanceTo(toMs);
                reward = AddReward(reward, RewardOfTransition(current, default, tail, current.NowMs, toMs));
                current = tail;
                break;
            }

            if (next.NowMs <= current.NowMs)
            {
                return PlanTransitionResult.Invalid(current, "event schedule did not move forward");
            }

            reward = AddReward(reward, RewardOfTransition(current, default, next, current.NowMs, next.NowMs));
            current = next;
        }

        return float.IsNaN(reward)
            ? PlanTransitionResult.Invalid(state, "advance reward is unreadable")
            : new PlanTransitionResult(current, toMs, reward, PlanRandomRequest.None);
    }

    /// <summary>两段收益相加；任一段读不到就是读不到（<c>NaN</c> 不是 0）。</summary>
    private static float AddReward(float left, float right) =>
        float.IsNaN(left) || float.IsNaN(right) ? float.NaN : left + right;
}
