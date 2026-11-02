namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **抽象转移核**：规划器认识"状态 / 动作 / 事件"的形状，但不认识任何具体机制。
/// 机制以这个接口插进来（P0 提供测试用的最小实现，P1 接真实职业机制）。
///
/// <para>
/// 分工是刻意的：内核不去猜"这个动作现在能不能放"、不假设 GCD 是 2500 ms、不假设"下一个事件是 GCD 就绪"。
/// 这些全是机制知识，只能由实现回答。内核只负责把它们组合成搜索。
/// </para>
/// <para>
/// **所有方法必须是纯函数**：同样的输入必须给同样的输出；不许读时钟、不许用随机数、不许靠可变字段缓存。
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
    /// 把当前状态下所有合法动作写进 <paramref name="destination"/>，返回写入条数。
    /// 写不下时只写前 N 个并返回 N，不越界。
    ///
    /// <para>
    /// 这是搜索域的**唯一**定义处，且必须覆盖完整域：GCD / oGCD / 道具 / 药水 / 等待。
    /// 少写一类，oracle 的"最优"就退化成"在缩小后的域里最优"。
    /// </para>
    /// <para>
    /// <paramref name="truncated"/> 是**必须**实现的报告位：域比 <paramref name="destination"/> 大时置真。
    /// "写满了"与"域正好这么大"在返回条数上不可区分，而 oracle 的"最优已证明"正依赖这个区别——
    /// 不报告截断，就等于让一次缩水的搜索自称穷举。这是本接口唯一不能省的额外输出。
    /// </para>
    /// <para>
    /// <b>写进来的每一条都应当已经过 <see cref="IsLegal"/>。</b> 这是实现侧的义务，不是
    /// 搜索的假设：搜索展开时**仍然**会自己再判一次（`Apply` 比 `IsLegal` 宽松，
    /// 而"能 Apply"不等于"合法"）。内核在这里先滤一遍的意义是别把永远不会合法的动作
    /// 塞满缓冲、把真正的候选挤掉，以及让截断位报得准。
    /// </para>
    /// <para>
    /// 实现者因此不能"先全写进来、让调用方去筛"当作省事的理由——筛掉的那部分会占掉
    /// 缓冲与截断位。需要把"候选域"与"合法性"分成两个判据的（比如本包内核里"归属门"
    /// 那类介于两者之间的规则），必须在这一侧就想清楚写不写进来。
    /// </para>
    /// </summary>
    int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated);

    /// <summary>
    /// 应用一个动作（假定已通过 <see cref="IsLegal"/>）。
    ///
    /// <para>
    /// <paramref name="effectiveAtMs"/> 是这个动作**生效**的时刻——机制约束落在它上面，
    /// 而不是落在提交时刻。它与"提交时刻"往往不同（读条、动画锁、宿主延迟）。
    /// </para>
    /// <para>
    /// 返回 <c>false</c> 表示动作没有产生效果（例如目标此刻消失），调用方应把它当作非法分支丢弃。
    /// </para>
    /// </summary>
    bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs);

    /// <summary>
    /// 从 <paramref name="fromMs"/> 到 <paramref name="toMs"/> 这段时间的收益，
    /// **同时包含**被动累积（DoT/自动攻击）与这个动作自身的效果。
    ///
    /// <para>
    /// 只给一个"这段区间收益"的方法，而不是拆成"动作收益 + 区间收益"两个：
    /// 拆开会让"这一发的伤害算在生效前还是生效后"变成两处定义，而它们必须一致。
    /// </para>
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
    /// 从当前状态出发的下一个有意义事件（推进后状态 + 事件键）。返回 <c>false</c> 表示视界内没有下一个事件。
    ///
    /// <para>
    /// 它不参与奖励计算，只回答"时间该跳到哪"：等待生成器的输入、终止判定、以及参考搜索的推进都用它。
    /// 实现必须按 <see cref="PlanEventOrder"/> 的总序结算同刻事件——两发 oGCD 各按自己的效果时间推进，
    /// 不能被压成同一刻。
    /// </para>
    /// </summary>
    bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs);

    /// <summary>
    /// 视界截断补偿 <c>V(状态, 剩余环境与契约)</c>：从本状态到终点与契约结束的**期望收益**。
    ///
    /// <para>
    /// 它与 <see cref="HorizonScore"/> 的分工：<see cref="HorizonScore"/> 回答"搜索区间剩下的那段值多少"，
    /// 本方法回答"区间**之外**、直到战斗与契约结束还值多少"。两者都是估值，但起点不同，
    /// 相加就是契约里的 <c>Score = CumulativeReward + HorizonScore + TerminalValue</c>。
    /// </para>
    /// <para>
    /// 读不到时返回 <see cref="float.NaN"/>——**不许**用 <c>0</c> 顶替（<c>0</c> 表示"确实没有未来了"）。
    /// </para>
    /// </summary>
    float EstimateTerminalValue(in PlannerState state, long horizonMs);

    /// <summary>
    /// 训练标签 <c>ReturnToGo</c>：从**被标注的状态**出发，到终点与契约结束的**期望收益**。
    ///
    /// <para>
    /// 单位与真实收益相同（**不是**毫秒、**不是**时刻）。这条不是风格问题：标签算术
    /// <c>ReturnToGo(s) − ReturnToGo(s') = r</c> 只有在单位真的是收益时才成立，
    /// 把回本时刻或毫秒填进来会让它算不出来（<c>docs/contracts/planner-v1.md</c> "收益与标签"）。
    /// </para>
    /// <para>
    /// 读不到时返回 <see cref="float.NaN"/>；调用方用 <see cref="PlanRewardBreakdown.HasReturnToGo"/> 判断，
    /// 不得把未知当成 0 参与训练或差距归因。
    /// </para>
    /// </summary>
    float EstimateReturnToGo(in PlannerState state, long horizonMs);

    /// <summary>
    /// 内核当前生效的约束集；没有约束概念的内核返回 <c>null</c>。
    ///
    /// <para>
    /// 存在的唯一理由是让**约束版本真的进到状态里**：规划入口（<see cref="PlanOracle.Solve"/>）
    /// 用它把 <see cref="PlanStateVersions.ConstraintVersion"/> 织进起点状态，
    /// 于是"约束换了"这件事会自动让缓存失效。契约要求这个联结是代码而不是约定，
    /// 而"约定"的实现方式就是提供一个没人调用、于是永远不会生效的 helper。
    /// </para>
    /// <para>
    /// 返回 <c>null</c> 表示"这个内核没有约束集"，不是"约束都放开了"。
    /// </para>
    /// </summary>
    PlanConstraintSet? Constraints => null;

    /// <summary>
    /// **动作 id → 动作种类的查询器**；没有这张表的内核返回 <c>null</c>。
    ///
    /// <para>
    /// 存在的唯一理由是让 <see cref="PlanConstraintSet.DetectConflicts"/> 能比较
    /// "类别禁令"与"动作义务/动作禁令"的重叠：两者主体数值永不相等
    /// （一个是 <see cref="PlanActionKind"/>，一个是动作 id），只比数值必然漏检。
    /// </para>
    /// <para>
    /// 为什么由内核**自报**而不是让每个调用点自己拼：冲突检测是规划入口
    /// （<see cref="PlanOracle.Solve"/>）内部的一步，调用方没有机会插进去。
    /// 契约要求"相互矛盾的要求不得静默放宽"，而"约定调用方记得传 resolver"正是
    /// 一个没人会履行的约定——与 <see cref="ModelHash"/> 同一个理由。
    /// </para>
    /// <para>
    /// 返回 <c>null</c> 表示这个内核不持有动作表，于是类别重叠不参与检测（**不是**"没有冲突"）。
    /// </para>
    /// </summary>
    PlanActionKindResolver? ActionKinds => null;

    /// <summary>
    /// 当前状态下的**风险预算**（已知伤害之后的存活余量，按声明的不确定性包络算）。
    ///
    /// <para>
    /// 默认返回 <see cref="PlanRiskBudget.Unknown"/>，意思是"这个内核给不出生存投影"，
    /// 于是 <see cref="PlanInfeasibilityReasoning"/> 里那条基于风险预算的
    /// `SurvivalImpossible` 分支**不参与判定**（未知不等于安全，但也构不成证据）。
    /// </para>
    /// <para>
    /// 为什么由内核自报：算它需要"即将到来的伤害"与"可获得的治疗"两份投影，
    /// 而这两份都是职业/场景知识。规划入口（<see cref="PlanOracle.Solve"/>）拿不到，
    /// 所以只能由内核给——与 <see cref="ActionKinds"/>、<see cref="ModelHash"/> 同一个理由。
    /// </para>
    /// <para>
    /// **返回 <see cref="PlanRiskBudget.Unknown"/> 是诚实的默认值，不是保守估计**：
    /// 它让"我判不了生存"与"我看得出会死"分开，而不是把前者读成后者。
    /// </para>
    /// </summary>
    PlanRiskBudget RiskBudget(in PlannerState state) => PlanRiskBudget.Unknown;

    /// <summary>
    /// 这个动作**会不会挂上**那个状态（按状态 id 判）。
    ///
    /// <para>
    /// 存在的唯一理由：<see cref="PlanConstraintKind.EffectObligation"/> 的主体是**状态 id**，
    /// 而"哪个动作能挂哪个状态"是职业事实。规划层（`PlanSupportReachability`）不认识任何职业，
    /// 所以它只能问内核——而内核持有动作事实表（诗人的 `BardActionSpec.AppliedStatuses`）。
    /// </para>
    /// <para>
    /// 默认返回 <c>false</c>（"这个内核不声明状态覆盖"）。那是**保守**方向：
    /// 它会让带效果义务的方案在没实现这张表的内核上看起来"覆盖不到"，
    /// 而反方向（默认 true）会让检查凭空报"够用"——后者是假 Reachable，更危险。
    /// </para>
    /// </summary>
    bool AppliesStatus(in PlanAction action, int statusId) => false;
    /// <summary>
    /// **环境的标识哈希**：时间轴、敌人事实、阶段这些"不在状态内容里、但一换就得重算"的东西。
    ///
    /// <para>
    /// 返回 <c>0</c> 表示"这个内核不声明环境版本"——**跳过分量填充**，而不是记成 1。
    /// 与 <see cref="ModelHash"/> 同一口径：0 是"没有"，不是"哈希恰好是 0"。
    /// </para>
    /// <para>
    /// <b>为什么需要它。</b> 缓存键按契约要求含四个分量，而 `EnvironmentVersion` 此前
    /// **没有任何生产写入点**（`grep WithNextEnvironment` 只有定义处），于是这一位恒为 0，
    /// `PlanReplanReason.EnvironmentChanged` 那一档**不可达**——四元组实际只有 2/4 是活的。
    /// </para>
    /// <para>
    /// 与 <see cref="Constraints"/>、<see cref="ModelHash"/> 完全同一个模式：**由内核自报、
    /// 由 <see cref="PlanOracle.Solve"/> 织入**。让每个调用点自己调 `WithNextEnvironment` 是"约定"，
    /// 而按本文件既有理由，约定式实现等于一个永远没人调用的 helper。
    /// </para>
    /// <para>
    /// **不要把 `NowMs` 折进去**：那是当前时刻，属于进度不属于环境；折进去会让每帧环境都"变了"，
    /// 缓存于是永不命中——比不实现更糟。
    /// </para>
    /// </summary>
    ulong EnvironmentHash => 0UL;

    /// <summary>
    /// **这一帧看到的环境哈希**：与 <see cref="EnvironmentHash"/> 同义，但能看到状态。
    ///
    /// <para>
    /// <b>为什么要多一个带状态的重载。</b> <see cref="EnvironmentHash"/> 是无状态属性，
    /// 拿不到 <see cref="PlannerState"/>，于是它只能折内核**构造期**的常量
    /// （视界、动画锁）。而"环境"按契约指的是"时间轴、敌人事实、阶段"——
    /// 这三样全都住在状态里。结果是无状态那份哈希在同一个内核的生命周期里**从不改变**，
    /// 时间轴被改写、敌人出现或消失、战斗终点被修正，它都一动不动：
    /// `PlanReplanReason.EnvironmentChanged` 于是只在"换了一个内核"时可达。
    /// </para>
    /// <para>
    /// <b>默认实现转发到无状态那份</b>，所以既有实现者（玩具内核、测试替身、
    /// 自检内核）不改也能编译，语义也与之前完全一致——它们本来就不声明环境。
    /// 只有真的能看到环境事实的内核才需要覆写。
    /// </para>
    /// <para>
    /// **仍然不要把 `NowMs` 折进去**，理由与无状态那份相同：那是进度不是环境。
    /// 折进去会让每帧环境都"变了"，缓存永不命中——比不实现更糟。
    /// </para>
    /// </summary>
    /// <param name="state">要哈希的那个状态；实现可以只读它，不许改它。</param>
    ulong EnvironmentHashAt(in PlannerState state) => EnvironmentHash;

    /// 内核当前机制模型的哈希；<c>0</c> 表示这个内核没有模型（玩具机制）。
    ///
    /// <para>
    /// 存在的理由与 <see cref="Constraints"/> 完全一样，只是对象换成第四个版本分量：
    /// 契约要求"模型换了 → 缓存不能复用"，而"约定"式的实现方式是让每个调用点自己记得
    /// 去调 <see cref="PlanStateVersions.WithModelHash"/>——那个 helper 于是永远没人调用。
    /// 这里由内核**自报**哈希，规划入口自动把它织进起点状态，调用方没有机会忘记。
    /// </para>
    /// <para>
    /// 返回 <c>0</c> 表示"没有模型"，不是"模型哈希恰好是 0"：折进
    /// <see cref="PlanStateVersions.ModelVersion"/> 时 0 会被跳过，不会把 1 冒充成模型版本。
    /// </para>
    /// </summary>
    ulong ModelHash => 0UL;

    /// <summary>
    /// <see cref="Apply"/> 的**按场景枚举**重载：机会节点由 <paramref name="source"/> 裁决，
    /// 而不是走 `floor(n·p)` 那条单轨迹。
    ///
    /// <para>
    /// <b>为什么是重载而不是给 <see cref="Apply"/> 加参数。</b>加参数会让 4 个实现者与 150 多处
    /// 调用点全部要回答"我现在是哪一档"，而正确答案其实由"有没有场景"决定。
    /// 默认实现**忽略来源、转发到无场景那条**，于是纯机制内核（玩具、脚本、测试替身）
    /// 一行都不用改，语义也逐位不变——它们本来就不掷骰。
    /// </para>
    /// <para>
    /// <b><paramref name="source"/> 为 <c>null</c> 必须与不传完全等价</b>：那表示"这次搜索没有声明场景"，
    /// 于是退回求积。<c>null</c> 不是"随机坏了"。
    /// </para>
    /// </summary>
    /// <param name="state">入口状态。</param>
    /// <param name="action">要应用的动作（假定已通过 <see cref="IsLegal"/>）。</param>
    /// <param name="source">场景来源；<c>null</c> 表示按求积。</param>
    /// <param name="nextState">下一状态。</param>
    /// <param name="effectiveAtMs">生效时刻。</param>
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
    /// <see cref="AdvanceToNextEvent"/> 的**按场景枚举**重载：推进途中跨过的机会节点
    /// 由 <paramref name="source"/> 裁决。默认实现忽略来源、转发。
    /// </summary>
    /// <param name="state">入口状态。</param>
    /// <param name="horizonMs">视界。</param>
    /// <param name="source">场景来源；<c>null</c> 表示按求积。</param>
    /// <param name="nextState">推进后的状态。</param>
    /// <param name="atMs">下一个事件。</param>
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
    /// <see cref="AdvanceTo(in PlannerState, long, in PlanRandomOutcome, IPlanEventSink?)"/> 的
    /// **按场景枚举**重载：推进途中跨过的机会节点由 <paramref name="source"/> 裁决。
    ///
    /// <para>
    /// 默认实现转发到无场景那条（<c>null</c> 与不传等价）。真正实现场景语义的机制自己覆写：
    /// 今天只有 <c>BardPlanningKernel</c>，因为只有它会跨过诗心/鹰眼这类判定边界。
    /// </para>
    /// </summary>
    /// <param name="state">入口状态。</param>
    /// <param name="toMs">推进到哪一刻（必须严格晚于 <c>state.NowMs</c>）。</param>
    /// <param name="source">场景来源；<c>null</c> 表示按求积。</param>
    /// <param name="events">可选的事件接收端；<c>null</c> 表示不收集。</param>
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
    /// **动作转移的唯一入口**：应用一个动作，拿到"下一状态 + 生效时刻 + 区间收益 + 待裁决随机"。
    ///
    /// <para>
    /// 它与 <see cref="Apply"/> 的关系是"结算规则只有一份"：默认实现就是既有三件套的
    /// 正确组合（<see cref="Apply"/> + <see cref="RewardOfTransition"/>），
    /// 于是调用方不必各自记得"动作之后要按 (before.NowMs, effectiveAtMs) 算收益"。
    /// 这条纪律不是风格问题：漏掉这一步的分支会让"打动作"看起来与"什么都不做"同价，
    /// 而 <c>CumulativeReward</c> 仍然自洽。
    /// </para>
    /// <para>
    /// <b><paramref name="outcome"/> 是显式随机裁决</b>（§4.3）：纯机制不掷骰，
    /// 需要随机时通过返回值里的 <see cref="PlanTransitionResult.RandomRequest"/> 说"我需要一个什么分布"，
    /// 由世界裁决后作为下一次调用的输入。**这里的默认实现永远不需要它**——它转调的
    /// <see cref="Apply"/> / <see cref="AdvanceToNextEvent"/> 不登记随机判定，所以
    /// <c>PlanRandomRequest.None</c> 是它唯一可能的返回值。真正会要裁决的是
    /// <c>BardPlanningKernel</c>，它另有一份显式实现（<see cref="PlanTransitionResult.Pending"/>）。
    /// </para>
    /// <para>
    /// 不成立时返回 <see cref="PlanTransitionResult.Invalid"/>（<see cref="PlanTransitionResult.NextState"/>
    /// 等于入口状态），<b>不抛异常</b>：搜索里非法分支是常态，用异常控流会毁掉热路径。
    /// </para>
    /// </summary>
    /// <param name="state">入口状态。</param>
    /// <param name="action">要应用的动作（假定已通过 <see cref="IsLegal"/>）。</param>
    /// <param name="outcome">世界已裁决的随机结果；没有就是 <see cref="PlanRandomOutcome.None"/>。</param>
    /// <param name="events">可选的事件接收端；<c>null</c> 表示不收集。</param>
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
    /// **时间推进的唯一入口**：把状态推进到 <paramref name="toMs"/>，中途的每个事件边界都按
    /// <see cref="PlanEventOrder"/> 结算，并累积这一段里"什么都不按也会拿到"的收益。
    ///
    /// <para>
    /// 默认实现逐段走 <see cref="AdvanceToNextEvent"/>，每段用
    /// <c>RewardOfTransition(before, default, after, before.NowMs, after.NowMs)</c> 计价——
    /// 这与 <see cref="Apply"/> 的动作分支用**同一个** <see cref="RewardOfTransition"/>，
    /// 于是"时间推进与动作都计 reward"（§9 R1.1 的退出证据）不是两处实现凑巧一致，
    /// 而是同一条算式。
    /// </para>
    /// <para>
    /// <b>为什么必须逐段而不是一次跳到底。</b>一次跳到底会把"区间里发生了 3 次到期 + 2 跳 DoT"
    /// 压成一个数：被动收益仍然对得上，但顺序全丢了——而顺序正是"同刻刷新续上/到期作废"
    /// 这类判据的唯一依据（<c>PlanEventOrder</c>）。
    /// </para>
    /// <para>
    /// 不成立时返回 <see cref="PlanTransitionResult.Invalid"/>：目标时刻不在未来、或中途读不到收益（<c>NaN</c>）。
    /// 与 <see cref="ApplyAction"/> 一样，这份默认实现不登记随机判定，所以永远不会返回
    /// <see cref="PlanTransitionResult.Pending"/>。
    /// </para>
    /// </summary>
    /// <param name="state">入口状态。</param>
    /// <param name="toMs">推进到哪一刻（必须严格晚于 <c>state.NowMs</c>）。</param>
    /// <param name="outcome">世界已裁决的随机结果；没有就是 <see cref="PlanRandomOutcome.None"/>。</param>
    /// <param name="events">可选的事件接收端；<c>null</c> 表示不收集。</param>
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
