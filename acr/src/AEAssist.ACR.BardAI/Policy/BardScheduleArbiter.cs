using System.Globalization;
using AEAssist4.CombatRoutine.Ai.Planning;
using BardJobFacts = AEAssist4.JobPack.Bard.BardJobFacts;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Policy;

/// <summary>
/// 把"排班到点了"变成"这一帧交出哪一件"的**唯一**翻译层：查事实表 → 查目录 → 判合法 → 给出织入时点。
///
/// <para>
/// 生产执行面（<see cref="Runtime.BardResolver"/>）与评估宿主（训练器的 `RoutineHost`）共用它。
/// 两条路径对"到点了交不交"必须得到同一个答案，所以判据只写在这里：
/// 事实表里没有这个动作、目录里没有这个规范 id、内核判不合法（复唱没转好、被约束禁掉）——
/// 三种情况都返回 false，并由调用方通知调度器跳过。
/// </para>
/// </summary>
public static class BardScheduleArbiter
{
    /// <summary>
    /// 让位给完美音调所需的**最少剩余织入格**：两格——第一格交完美音调（动画锁 600 毫秒，宿主在锁期间关掉
    /// oGCD 车道），第二格交歌切，同一 GCD 内两发都落地，歌轴时刻不变。
    /// </summary>
    private const int MinWeaveSlotsToYield = 2;

    /// <summary>
    /// 排班到点的动作：可行就给出目录项与织入时点，否则 false（调度器会按 <see cref="BardScheduler.NoteSkipped"/> 处理）。
    /// </summary>
    public static bool TryForce(
        BardScheduler scheduler,
        BardPlanningKernel kernel,
        in PlannerState state,
        out BardAction catalog,
        out WeaveTiming weave,
        out ScheduledStep step)
    {
        catalog = default;
        weave = WeaveTiming.Asap;

        if (!scheduler.TryDue(in state, out step))
            return false;

        var spec = BardActionTable.Find((int)step.ActionId);
        if (spec is null || spec.Kind != PlanActionKind.Ogcd)
        {
            scheduler.NoteSkipped(in step, in state);
            return false;
        }

        // 事实表的 `CanonicalId = 0` 表示"与 ActionId 相同"（没有等级替换形态），
        // 目录侧只按规范 id 反查，所以这里必须先补齐。
        var canonicalId = spec.CanonicalId > 0 ? spec.CanonicalId : spec.ActionId;
        if (!BardActions.TryFindByCanonicalId((uint)canonicalId, out catalog))
        {
            scheduler.NoteSkipped(in step, in state);
            return false;
        }

        var action = PlanAction.Of(canonicalId, PlanActionKind.Ogcd, PlanTarget.Self);
        if (!kernel.IsLegal(in state, action, out var reason))
        {
            TraceSkip(in step, in state, reason);
            // 复唱还差几百毫秒时别整段搁置 5 秒：那一整段会把四件团辅从第 N-1 拍推到下一拍
            //（第二轮爆发窗就撞上"猛者复唱差 600 ms"）。算不出剩余就按原样搁置。
            scheduler.NoteSkipped(in step, in state, RecastWaitMs(in state, in spec));
            return false;
        }

        // **切歌之前先兑现诗心。** 换歌会把 `Repertoire` 清零，而完美音调是它唯一的出口；
        // 排班强交不走估值，所以"诗心 ≥ 1 恰好赶上切歌"的那一帧会把整层白扔掉
        // （实机日志：42.93s 判定 rep 0→1、43.43s 交出 GCD、44.10s 强交 mages-ballad、44.17s rep=0）。
        //
        // 让位的判据全是**当帧事实**（不是估值、不是新参数）：这一发是换歌、诗心还在、
        // 完美音调此刻打得出去、且本 GCD 只剩这一格。让位只让一格——
        // `BardScheduler.SongCutDeferred` 按歌复位，同一首歌第二次到点必须照常切。
        //
        // 这一刀是**用完美音调替换掉"这一帧本该交出的歌"**，不是"问了却什么都不交"：
        // 调用方的 `NoteSubmitted` 拿到的就是真交出去的那一发（审计里如实记着 `pitch-perfect`），
        // 而歌轴那边没有任何跨帧状态被写成"已交"，下一帧到点照常问。
        if (BardSongCycle.TryTargetSong(in spec, out _) && ShouldYieldSongCutToPitchPerfect(scheduler, kernel, in state))
        {
            scheduler.NoteSongCutDeferred(in state);
            catalog = BardAction.PitchPerfect;
            step = new ScheduledStep(BardActions.Of(BardAction.PitchPerfect).CanonicalId);
            return true;
        }

        // 织入时机一律取 `Asap`：排班项只在宿主已经把织入窗打开时才被问到，
        // 而"本 GCD 后半段"这种相对时机要宿主自己攒着等，宿主不收（会把提交判成窗口不可用）。
        // 两件排在同一拍时，第一件占掉本拍的第一个插槽，第二件在下一帧再被问到，自然落进第二个插槽。
        return true;
    }

    /// <summary>
    /// 这一发的复唱还差多久（毫秒）：`0` = 有充能或读不到复唱组（"不是复唱挡的"）。
    ///
    /// <para>
    /// **大数不是等待。** 世界在"这一发正在转"时报的是整段复唱时长而不是剩余（2026-11-22 实测：
    /// 猛者只差 0.6 秒，状态里却是 120 000），照它搁置就等于让一整段 5 秒白等；所以超过两个 GCD 槽的
    /// 读数一律折算成"下一个槽再看"，只有真正临近的剩余（≤ 5 秒）才按读数走。
    /// </para>
    /// </summary>
    private static long RecastWaitMs(in PlannerState state, in BardActionSpec spec)
    {
        var index = state.IndexOfRecastGroup(BardActionTable.GroupKeyOf(spec));
        if (index < 0)
            return 0;

        var slot = state.RecastGroups[index];
        if (slot.Charges > 0)
            return 0;

        var wait = slot.NextChargeAtMs - state.NowMs;
        return wait is > 0 and <= PlausibleRecastWaitMs ? wait : BardJobFacts.GcdSlotMs;
    }

    /// <summary>能当"剩余复唱"读的上界：两个 GCD 槽。超过它的读数只说明"还没好"。</summary>
    private const long PlausibleRecastWaitMs = 2 * BardJobFacts.GcdSlotMs;

    /// <summary>
    /// 排班项被搁置时的一行诊断（env `BARD_TRACE_NOTE_SKIPPED` 打开才打）。
    ///
    /// <para>
    /// 存在理由：搁置是**静默**的——读数只有 `noteSkipped` 一个计数，看不出是"复唱没好"还是
    /// "动画锁还占着"。排班落点一旦调窗头，这两种原因会混在一起（2026-11-22 第二轮爆发窗
    /// 就撞在 GCD 起手上：内核报"动画锁还在跑"，而读数只多了一个 1）。
    /// </para>
    /// </summary>
    private static void TraceSkip(in ScheduledStep step, in PlannerState state, string? reason)
    {
        if (Environment.GetEnvironmentVariable("BARD_TRACE_NOTE_SKIPPED") is null)
            return;

        Console.Error.WriteLine(
            "[note-skipped] now=" + state.NowMs.ToString(CultureInfo.InvariantCulture)
            + " action=" + step.ActionId.ToString(CultureInfo.InvariantCulture)
            + " reason=" + reason);
    }

    /// <summary>
    /// 这一刀换歌该不该先让给完美音调（诗心 ≥ 1 且真的打得出去时才让）。
    ///
    /// <para>
    /// 五道判据，任何一道不成立就**照常切歌**（不许卡住歌轴）：
    /// </para>
    /// <list type="number">
    /// <item><description>本首还没让过（每首一次，见 <see cref="BardScheduler.SongCutDeferred"/>）。</description></item>
    /// <item><description>本圈还付得起这一刀的位移：已花 + <see cref="BardScheduler.SongCutDeferCostMs"/>
    /// ≤ 表的歌轴余量（<see cref="BardScheduler.CanDeferSongCut"/>）。"每首一次"只是次数上界；
    /// 三首各让一次 = 1 800 毫秒 &gt; 出厂余量 1 500，第三刀必须在这里被拒，
    /// 否则切点会被推到复唱就绪之前（`no charge left in the recast group`）。</description></item>
    /// <item><description>本 GCD **至少两格**（<see cref="MinWeaveSlotsToYield"/>）：第一格交完美音调、第二格交歌切，
    /// 同一 GCD 内两发都落地，歌轴一格都不后移。只剩一格时不让——那一格交给切歌（切歌是硬时限，
    /// 诗心下一拍还能再唱）；没有容量读数（夹具、教师、离线标签）时也不介入。
    /// 两格让位实测曾是净亏（free −28 / lindwurm −242 加权威力、lindwurm 多两次歌轴跳过），
    /// 那个代价的根因是歌轴**没有余量**：推迟一格的位移会累积到下一个周期、最后撞复唱组
    /// （`no charge left in the recast group`）。`BardSongCycle.DefaultCycleSlackMs` 把这条位移
    /// 买进余量之后，两格让位不再欠债（见 tasks.md P2.3）。</description></item>
    /// <item><description>有一个**此刻可打**的目标：诗心是伤害，目标不可选中时兑现等于白交，
    /// 那种情况下换歌优先（歌不能等）。</description></item>
    /// <item><description>歌比本 GCD 还长：让位只把切歌推到本 GCD 之后的第一格，歌这边还剩得比那一格晚，
    /// 于是**推迟绝不会跨过复唱边界**（`songLapse` 不会因此出现）。</description></item>
    /// </list>
    /// <para>
    /// 最后才是"诗心这一发此刻合法吗"——交给内核判（放浪神期间、诗心 ≥ 1、复唱与动画锁、
    /// 以及玩家禁掉这一发时的硬禁令）。这里不另写一份前提。
    /// </para>
    /// </summary>
    private static bool ShouldYieldSongCutToPitchPerfect(
        BardScheduler scheduler,
        BardPlanningKernel kernel,
        in PlannerState state)
    {
        if (scheduler.SongCutDeferred(in state))
            return false;

        // 毫秒上界：本圈剩下的余量还够付这一刀的 600 毫秒吗（余量 0 的表一律不让）。
        if (!scheduler.CanDeferSongCut(BardScheduler.SongCutDeferCostMs))
            return false;

        if (!state.WeaveCapacityKnown || state.WeaveSlotsAvailable < MinWeaveSlotsToYield)
            return false;

        if (state.EnemyCount <= 0 || !state.Enemies[0].IsActionable)
            return false;

        if (state.TryGetGauge(PlanGaugeField.SongRemainingMs, out var remainingMs)
            && remainingMs <= state.GcdRemainingMs)
        {
            return false;
        }

        var pitchPerfect = PlanAction.Of(
            (int)BardActions.Of(BardAction.PitchPerfect).CanonicalId, PlanActionKind.Ogcd, PlanTarget.Self);
        return kernel.IsLegal(in state, pitchPerfect, out _);
    }
}
