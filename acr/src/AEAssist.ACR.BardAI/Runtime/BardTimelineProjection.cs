using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 把宿主发布的 <see cref="BardTimeline"/> 投影成规划状态里的 <see cref="PlanTimelineEvent"/> 表。
///
/// <para>
/// <b>为什么需要这一层。</b> 规划内核<strong>对"接下来会发生什么"一无所知</strong>：没有这一层
/// 它只知道当前帧，于是"20 000 ms 后升空
/// 8 000 ms"这条声明在推演里完全不存在——爆发照样压在窗里，而所有读数都正常。
/// </para>
/// <para>
/// 本类型只做一件事：把"将来会发生"变成状态里的**事实**。它不决定这些事实怎么影响决策
/// （那是 `BardPlanningKernel.IsLegal` 与 `BardEventSchedule` 的活），也不猜时间轴没说的东西。
/// </para>
/// <para>
/// <b>时基。</b> 时间轴的 <c>t=0</c> 是战斗开始（`TimelineSchedule` 的口径），而
/// <see cref="PlannerState.NowMs"/> 是帧采样时刻。两者不能直接相减。这里统一用
/// <c>offset = facts.NowMs - facts.TimelineElapsedMs</c>（帧时刻减去时间轴时基）把窗口的
/// 战斗毫秒换算成规划状态毫秒。缺 <see cref="BardState.TimelineElapsedMs"/> 时
/// <strong>整段不投影</strong>：拿一个猜的偏移去写"将来"比不写更糟——它会把一条本来对的
/// 窗口挪到错误的位置上，而读数上看不出差别。
/// </para>
/// </summary>
public static class BardTimelineProjection
{
    /// <summary>
    /// 投影结果。
    ///
    /// <para>
    /// <see cref="Written"/> / <see cref="Dropped"/> 是给报告用的：截断必须可数，
    /// 静默丢弃远期事件会让"为什么没躲"永远查不出来。
    /// </para>
    /// </summary>
    public readonly record struct Result(
        int Written,
        int Dropped,
        long NextMilestoneMs,
        bool HasMilestone);

    /// <summary>
    /// 把时间轴写进 <paramref name="state"/> 的 <see cref="PlannerState.TimelineEvents"/>。
    ///
    /// <para>
    /// <b>只投影严格在未来的事件。</b> 已经过去的窗口不写：状态里的表描述的是"接下来会发生什么"，
    /// 写进过去的事件只会占满容量（32 格），把真正有用的远期事件挤掉。
    /// 正在生效的窗口例外——它虽然"已经开始"，但"还要持续多久"仍是将来，所以只要
    /// <c>EndMs &gt; now</c> 就写，起点夹到 <c>now</c>。
    /// </para>
    /// <para>
    /// <b>容量截断按时间最近优先。</b> 32 格装满时丢掉最远的那条，并在
    /// <see cref="Result.Dropped"/> 里计数。反过来（丢掉最近的）会让"下一步就要发生的事"
    /// 从表里消失，而那正是最该影响决策的一批。
    /// </para>
    /// </summary>
    /// <param name="state">要写入的状态（按引用，容量与计数都在里面）。</param>
    /// <param name="timeline">宿主发布的时间轴；<see cref="BardTimeline.Empty"/> 时什么都不写。</param>
    /// <param name="facts">本帧事实，只读 <see cref="BardState.NowMs"/> 与 <see cref="BardState.TimelineElapsedMs"/>。</param>
    public static Result Project(ref PlannerState state, BardTimeline timeline, in BardState facts)
    {
        // 没有时间轴：一格都不写。这是"不接线时逐位不变"的入口——
        // 退化判据就靠这一条成立。
        if (!timeline.HasFacts)
            return default;

        // 时间轴时基到规划时基的偏移。缺这条事实就整段不投影：猜一个偏移会把窗口挪错位置，
        // 而挪错的窗口比没有窗口更难查（读数上它"确实被识别了"）。
        if (facts.TimelineElapsedMs is not { } timelineElapsedMs)
            return default;

        var offset = facts.NowMs - timelineElapsedMs;
        var nowMs = state.NowMs;

        var written = 0;
        var dropped = 0;
        var nextMilestoneMs = PlannerClock.UnknownMs;

        // 窗口按时间升序进表。输入顺序不保证有序（`TimelineSchedule` 只要求升序不重叠，
        // 但适配层过滤掉 `None` 之后仍是原顺序），而这里要保持"写入顺序 = 时间顺序"，
        // 因为消费者（`BardEventSchedule`）依赖下标做来源序号排序。
        AppendWindows(ref state, timeline, offset, nowMs, ref written, ref dropped, ref nextMilestoneMs);

        // 战斗终点是**估计**：来源 `Inferred`、置信度 `Estimated`，不是观测到的击杀时刻。
        // 它同时写两处，分工不同：
        //   * 事件表里的 `CombatEnd` 给"下一步的边界"（`BardEventSchedule` 把它折成 `CombatTerminal`）；
        //   * 标量 `CombatEndMs` 给估值与终局判定（`BardRewardModel.TerminalValue`、
        //     `PlannerState.HorizonOf`、`IsTerminal`）——只写事件表的话，这几个读者看到的终点仍是未知。
        // 两者同刻同类，`BardEventSchedule` 的累加器只留一条，不会重复触发。
        //
        // **只在严格未来写**，与事件同一条门。声明已经过去时（重放/实战比轴长）说明这个估计没应验，
        // 此刻唯一诚实的编码仍是未知：写一个过去的终点会让整段历史都变成"已终局"。
        if (timeline.FightEndMs is { } fightEndMs)
        {
            var atMs = fightEndMs + offset;
            if (atMs > nowMs)
            {
                state.CombatEndMs = atMs;
                Offer(ref state, PlanTimelineEventKind.CombatEnd, atMs, long.MinValue, PlanTargetId.None,
                    PlanFactStamp.Estimated, ref written, ref dropped);
            }
        }

        state.TimelineEventCount = written;
        return new Result(written, dropped, nextMilestoneMs, PlannerClock.IsKnown(nextMilestoneMs));
    }

    /// <summary>
    /// 把时间轴窗口表转成事件。
    ///
    /// <para>
    /// 三档标志对应两种事件：<see cref="TimelineWindowFlags.Untargetable"/> 写成
    /// <see cref="PlanTimelineEventKind.UntargetableWindow"/>，
    /// <see cref="TimelineWindowFlags.ActionLocked"/> 写成 <see cref="PlanTimelineEventKind.ActionLockWindow"/>。
    /// <see cref="TimelineWindowFlags.Invulnerable"/> **暂不投影**：它影响的是"这一发有没有伤害"，
    /// 而收益模型里没有无敌这个量；写成不可选中会把"能打但打不出伤害"错判成"打不到"，
    /// 那会让搜索在免疫窗口里连 DoT 都不肯续，方向是错的。这是本投影的已知缺口。
    /// </para>
    /// <para>
    /// 一个窗口同时带两个标志时**写两条事件**：它们在状态里是两个不同的判据
    /// （不可选中否决敌对动作、锁行动否决一切含等待），合成一条会让其中一侧丢失语义。
    /// </para>
    /// </summary>
    private static void AppendWindows(
        ref PlannerState state,
        BardTimeline timeline,
        long offset,
        long nowMs,
        ref int written,
        ref int dropped,
        ref long nextMilestoneMs)
    {
        var windows = timeline.Windows;
        for (var index = 0; index < windows.Count; index++)
        {
            var window = windows[index];
            var start = window.StartMs + offset;
            var end = window.EndMs + offset;

            // 已经整段过去：不写。
            if (end <= nowMs)
                continue;

            // 正在生效：起点夹到 now，保留"还要持续多久"。起点若留在过去，
            // 消费者按 `atMs >= start && atMs < end` 判会照样命中（等价），
            // 但推进路径会在一个过去的时刻上 `Offer`，而 `Offer` 只认严格未来——
            // 于是"窗口还在生效"这件事在推进路径上完全消失。夹到 now 是对齐两边口径。
            if (start < nowMs)
                start = nowMs;

            // 退化窗口（夹完之后起点不早于终点）：它不含任何时刻，不写。
            if (end <= start)
                continue;

            var subject = PlanTargetId.None;
            if ((window.Window & TimelineWindowFlags.Untargetable) != 0)
            {
                Offer(ref state, PlanTimelineEventKind.UntargetableWindow, start, end, subject,
                    PlanFactStamp.Observed, ref written, ref dropped);
                NoteMilestone(start, ref nextMilestoneMs);
                NoteMilestone(end, ref nextMilestoneMs);
            }

            if ((window.Window & TimelineWindowFlags.ActionLocked) != 0)
            {
                Offer(ref state, PlanTimelineEventKind.ActionLockWindow, start, end, subject,
                    PlanFactStamp.Observed, ref written, ref dropped);
                NoteMilestone(start, ref nextMilestoneMs);
                NoteMilestone(end, ref nextMilestoneMs);
            }
        }
    }

    /// <summary>
    /// 写入一条事件，满则按"保持时间有序、丢掉最远的一条"处理。
    ///
    /// <para>
    /// 插入而不是追加：表必须保持 <see cref="PlannerState.TimelineEvents"/> 的时间升序，
    /// 因为 <see cref="PlannerState.NextDeclaredMilestoneAfter"/> 与
    /// <see cref="PlannerState.IsInsideDeclaredUntargetableWindow"/> 都按线性扫描实现，
    /// 而它们不假设有序——但有序能让"截断丢最远"这条策略的实现变简单（末尾即最远）。
    /// </para>
    /// </summary>
    private static void Offer(
        ref PlannerState state,
        PlanTimelineEventKind kind,
        long atMs,
        long endMs,
        PlanTargetId subject,
        PlanFactStamp stamp,
        ref int written,
        ref int dropped)
    {
        var capacity = AEAssist4.CombatRoutine.Ai.Planning.PlanCapacity.TimelineEvents;

        // 找到第一个"比它晚"的位置。相同时刻保留原有先后（稳定插入）。
        var at = written;
        while (at > 0 && state.TimelineEvents[at - 1].AtMs > atMs)
            at--;

        if (written == capacity)
        {
            // 满了：只有当这条比末尾那条更早时才值得挤进去。
            dropped++;
            if (atMs >= state.TimelineEvents[capacity - 1].AtMs)
                return;
            written--;
            at = Math.Min(at, written);
        }

        for (var move = written; move > at; move--)
            state.TimelineEvents[move] = state.TimelineEvents[move - 1];

        state.TimelineEvents[at] = new PlanTimelineEvent
        {
            Kind = kind,
            AtMs = atMs,
            EndMs = endMs,
            Subject = subject,
            Stamp = stamp
        };

        written++;
    }

    /// <summary>记下最近的一个里程碑时刻（只用于报告，不参与判定）。</summary>
    private static void NoteMilestone(long atMs, ref long earliest)
    {
        if (!PlannerClock.IsKnown(earliest) || atMs < earliest)
            earliest = atMs;
    }
}

