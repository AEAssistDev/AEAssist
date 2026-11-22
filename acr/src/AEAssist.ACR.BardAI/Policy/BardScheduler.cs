using System.Globalization;

using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Bard;
using BardActionTable = AEAssist.ACR.BardAI.Bard.BardActionTable;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Policy;

/// <summary>排班表在这一帧要求交出的一件动作。</summary>
public readonly record struct ScheduledStep(uint ActionId);

/// <summary>
/// 把 <see cref="SchedulePlan"/> 变成"这一帧该交哪一件"的状态机，一个策略实例一个。
///
/// <para>
/// 它只做两件事：**歌轴**（本首歌剩余量到了切点就交出轴上的下一首）与**爆发窗头**
/// （窗头之后按 GCD 序号交出开关）。两件事都是"到点就交"，不参与收益排序——
/// 三首歌的复唱是 120 秒、开关与纷乱箭的威力是 0，逐拍估值给不出这两个答案。
/// </para>
/// <para>
/// 排班未覆盖的地方一律放行：歌轴空时换歌仍由 <see cref="Valuation.BardSongValue.Delta"/> 裁决，
/// 爆发项为空时零威力动作照旧不交。<see cref="SchedulePlan.Empty"/> 就是"退回旧行为"。
/// </para>
/// <para>
/// 爆发窗的锚点有三处来源，**时间轴优先**：时间轴声明了 `Allowed` 窗时锚点取窗头
/// （<see cref="PlannerState.InBurstWindow"/> 的上升沿）；复活后落网格的重锚取当帧
/// （<see cref="AlignCycleAnchor"/>）；两者都没有时退回**开打第一拍**
/// （<see cref="AnchorAtCombatFirstBeat"/>）+ `(N-1)` 个 GCD 槽，并按 120 秒周期复现。
/// 于是"这一场几点开爆发"永远来自外部数据或这一把的开打瞬间，包自己不带固定相位。
/// </para>
/// </summary>
public sealed class BardScheduler
{
    private const long NeverMs = long.MinValue;

    private SchedulePlan _plan;
    private BardPolicyParameters _parameters;

    // 本帧是否已经观察过；两条车道共用一个值，跟随 `BardResolver.Refresh` 的帧去重。
    private long _observedAtMs = NeverMs;

    // 上一次看到的歌与它的周期起点（轴首曲起唱的那一帧）。
    private int _lastSong = -1;
    private long _cycleAnchorMs = NeverMs;

    // 切歌被复唱按住时的重试截止时刻：期间让爆发窗头先排，不被一首还没转好的歌挡住。
    private long _songBlockedUntilMs = NeverMs;

    // 当前这一段搁置是否已经记过数。一段 = 从第一次被判非法到真的切出去（或歌换了），
    // 中间每次按 `SongCutRetryMs` 重试都落在同一段里，所以只记一次。
    private bool _songBlockActive;

    // 这一首歌的切换是不是已经让过一次（为"先兑现诗心"让的那个织入槽）。
    // 存的是歌（0 = 没在唱，-1 = 本首还没让过）；歌真的换了就复位，于是**每首歌只让一次**，
    // 上界是一首一次、一个织入槽。不参与搁置与计数：让位不是"跳过"，下一次到点必须照常切。
    private int _songCutDeferredSong = -1;

    // 本圈已经花掉的让位预算（毫秒）。一圈 = 从轴首曲起唱到下一圈轴首曲；预算 = 表的歌轴余量。
    // 一首歌一圈最多让一次、一刀 +600 毫秒，三首就是 1 800 毫秒，已经超过出厂余量 1 500——
    // 所以"每首一次"不够，必须再拿这个总账卡住第三刀（见 `CanDeferSongCut`）。
    private long _songDeferralSpentMs;

    // 爆发窗头的锚点与每一件"这一圈交出没有 / 什么时候可以再试"。`NeverMs` = 当前没有可排的窗。
    private long _burstAnchorMs = NeverMs;
    private bool[] _burstFired = [];
    private long[] _burstBlockedUntil = [];
    // 开打第一拍（战斗里第一帧的 GCD 槽起点，毫秒）。`NeverMs` = 还没锚过。
    // 它与 `_burstAnchorMs` 的区别是**生命期**：后者每一圈都要重写，前者整场只写一次，
    // 是"这一把的爆发网格"的唯一原点（见 `BurstAnchorFor`）。
    private long _combatFirstBeatMs = NeverMs;

    // 窗头四件的整体偏移（GCD 槽数）：0 = 排班原样（首件压在窗头当拍），1 = 整体退一个槽。
    // 只在"排班把首件放在窗头当拍、而窗头那一刻织不进去"时取 1，见 `HeadAnchoredBurstIsUnweavable`。
    private int _burstHeadDefer;

    // 时间轴窗内的上一帧状态，用来识别上升沿/下降沿。
    private bool _lastWindowOpen;

    // 本圈窗尾 DoT 项交出去了没有。与 `_burstFired` 同一生命期：换窗/关窗都清零。
    private bool _windowTailFired;

    // 只读计数：搁置过多少次（歌按"段"记一次 = 歌轴停 `SongCutRetryMs` 期间算一次；
    // 爆发项每搁置一次记一次 = 只停那一项）。
    // 消费者是训练器的观测层（`noteSkipped` 读数）；计数不参与任何判定，加不加它决策逐位相同。
    private int _songBlockCount;
    private int _burstStepSkipCount;

    /// <summary>装一张排班表与一份标量。</summary>
    public BardScheduler(SchedulePlan plan, BardPolicyParameters parameters)
    {
        _plan = plan ?? SchedulePlan.Empty;
        _parameters = parameters ?? BardPolicyParameters.Default;
        AllocateBurst();
    }

    /// <summary>支援窗起点的默认值（毫秒）：与观测层的 <c>BardObservation.DefaultPartyBuffStartMs</c> 同值。</summary>
    public const long PartyWindowStartDefaultMs = 5_000;

    /// <summary>
    /// 队伍支援窗的周期（毫秒）。与观测层的 <c>BardObservation.PartyBuffCycleMs</c> 同值——
    /// 两个常量分住两层（排班在 Policy、相位在 Runtime），相等由 `BardSchedulerBurstAnchorTests` 钉住。
    /// </summary>
    public const long PartyBuffCycleMs = 120_000;

    /// <summary>
    /// 队伍支援窗在本周期内的起点（毫秒）：起手打 N 发 GCD 就是 `N × 2500`，由策略按设置下发。
    ///
    /// <para>
    /// 没有时间轴时，爆发窗头锚在它**前面一个 GCD 槽**（第 N-1 拍）：锚点那一拍就是猛者的落地拍，
    /// 四件团辅因此落在第 N-1、N 两拍上（见 <see cref="SchedulePlan.Default"/> 的 `BurstHead`）。
    /// </para>
    /// </summary>
    public long PartyWindowStartMs { get; set; } = PartyWindowStartDefaultMs;

    /// <summary>歌轴上的曲数（诊断：0 = 歌仍由收益排序决定）。</summary>
    public int SongAxisCount => _plan.SongAxis.Count;

    /// <summary>
    /// 一次"先兑现诗心"的让位会吃掉多少余量（毫秒）：完美音调 7404 的 `AnimationLockMs = 600`。
    ///
    /// <para>
    /// 让位之后切歌**必然**后移一个动画锁：宿主在锁清零前关掉整条 oGCD 车道
    /// （`CombatScheduler.cs` 的 `ogcdQueueOpen`），所以"第二格补切歌"实际就是 +600 毫秒。
    /// 记账按这个常量累加，不按实际观测到的位移（那要等切完才知道，届时代价已经付了）。
    /// </para>
    /// </summary>
    public const long SongCutDeferCostMs = 600;

    /// <summary>
    /// 同一 GCD 内相邻两个织入格之间的预算（毫秒）：= 一个 oGCD 的动画锁。
    ///
    /// <para>
    /// 与 <c>CombatScheduler.CalculateWindow</c> 的 <c>weavesThatFit</c> 同源——它按
    /// <c>(GcdRemainingMs − 动画锁 − 延迟 − 余量) / WeaveLockBudgetMs</c> 数"这一刻还能插几发"，
    /// 而 <c>ExecutionWindow.WeaveLockBudgetMs</c> 的出厂值就是 600。所以"本 GCD 第二格"=
    /// GCD 起点 + 600 ms：第一格落地后动画锁清零，第二格才开。
    /// </para>
    /// </summary>
    public const long WeaveLockBudgetMs = 600;

    /// <summary>当前排班表（诊断与测试读；生产只经构造函数与 <see cref="Replace"/> 改）。</summary>
    public SchedulePlan Plan => _plan;

    /// <summary>
    /// 这张排班表给的歌轴余量（毫秒；见 <see cref="SchedulePlan.SongCycleSlackMs"/>）——也是让位记账的预算上界。
    /// </summary>
    public long SongCycleSlackMs => _plan.SongCycleSlackMs;

    /// <summary>
    /// 本圈（从轴首曲起唱算起）已经花掉的让位预算（毫秒；只读诊断）。
    /// </summary>
    public long SongCutDeferralSpentMs => _songDeferralSpentMs;

    /// <summary>当前两个容差（诊断与测试读）。</summary>
    public BardPolicyParameters Parameters => _parameters;

    /// <summary>
    /// 换一张排班表与那份标量。换表等于换打法：跨帧进度（轴首曲锚点、窗头交了几件、
    /// 搁置截止）全部作废，下一帧按新表重新观察；同一张表重复换是幂等的。
    /// </summary>
    /// <param name="plan">新的排班表；null = <see cref="SchedulePlan.Empty"/>。</param>
    /// <param name="parameters">新的容差；null = <see cref="BardPolicyParameters.Default"/>。</param>
    public void Replace(SchedulePlan plan, BardPolicyParameters parameters)
    {
        _plan = plan ?? SchedulePlan.Empty;
        _parameters = parameters ?? BardPolicyParameters.Default;
        Reset();
        AllocateBurst();
    }

    /// <summary>本圈爆发窗头已经交出几件（诊断）。</summary>
    public int BurstStepIndex => _burstFired.Count(static fired => fired);

    /// <summary>当前爆发窗头的锚点（毫秒；`long.MinValue` = 没有窗）。</summary>
    public long BurstAnchorMs => _burstAnchorMs;

    /// <summary>最近一圈歌轴的起点（毫秒；`long.MinValue` = 还没唱过轴首曲）。</summary>
    public long SongCycleAnchorMs => _cycleAnchorMs;

    /// <summary>
    /// 把歌轴周期锚点**钉到指定时刻**（复活后 WM 落在团辅窗网格上时用），并按这一发重排爆发窗头。
    ///
    /// <para>
    /// 只在"WM 真的起唱"那一帧调用，且只写周期锚点与爆发锚点：既有的换歌重置逻辑
    /// （<see cref="Observe"/> 里"换成轴首曲 → 锚点 = now"）不改，`Replace` / `Reset` 语义不改。
    /// 调用方必须先跑 <see cref="Observe"/>：那一帧它会把锚点重置成落地瞬间，本方法负责盖成
    /// 网格目标时刻（差在 1 GCD 内容差内才盖，否则宁可保复唱节奏、让这一窗不对齐）。
    /// </para>
    /// </summary>
    /// <param name="state">当帧状态（`RestartBurst` 要读它的 `NowMs` 与手牌）。</param>
    /// <param name="anchorMs">要写入的周期锚点（毫秒，与 `state.NowMs` 同一时钟）。</param>
    public void AlignCycleAnchor(in PlannerState state, long anchorMs)
    {
        if (anchorMs == NeverMs)
            return;
        _cycleAnchorMs = anchorMs;
        // 复活后的重锚是**另一条**语义：锚点就是"现在"，不是第一拍网格（`BurstAnchorFor` 的网格只服务
        // 无时间轴的开场），所以这里显式钉到当帧。
        RestartBurstAt(in state, state.NowMs);
    }

    /// <summary>
    /// 把爆发窗头的锚点钉在**开打第一拍**（战斗里第一帧的那个 GCD 槽起点）。
    ///
    /// <para>
    /// **整场只锚一次**：之后再调用都是 no-op，直到 <see cref="Reset"/>。这条约束是必要的——调用方
    /// 每帧都会问一次，而"第一拍"只有一次；重复锚会让窗头跟着当前帧无限往后跑，四件团辅永远到不了点。
    /// </para>
    /// <para>
    /// 它不抢时间轴的活：声明了爆发窗（<see cref="PlannerState.BurstWindowKnown"/>）时锚点仍取窗头上升沿，
    /// 这里只把第一拍记下来备用。死亡恢复的重锚走 <see cref="AlignCycleAnchor"/>。
    /// </para>
    /// <para>
    /// **为什么锚点是参数而不是 <see cref="PlannerState"/> 的字段**：`PlannerState` 的字段面与大小
    /// 被 `Planning/PlannerStatePurityTests` 逐个钉死（53 个字段名 + `Unsafe.SizeOf` = 7024 B），
    /// 加一个"开打第一拍"进去就是改规划内核的契约；而"第一帧在战斗里"这件事只有解析器看得见
    /// （帧的 `Encounter.InCombat`），调度器只拿到投影后的状态。所以由
    /// <c>BardResolver.Refresh</c> 算好槽起点再喂进来，`PlannerState` 一个字节都不动。
    /// </para>
    /// </summary>
    /// <param name="state">当帧状态。</param>
    /// <param name="firstBeatMs">第一拍的 GCD 槽起点（毫秒，与 `state.NowMs` 同一时钟）。</param>
    public void AnchorAtCombatFirstBeat(in PlannerState state, long firstBeatMs)
    {
        if (_combatFirstBeatMs != NeverMs || firstBeatMs == NeverMs)
            return;

        _combatFirstBeatMs = firstBeatMs;
        if (!state.BurstWindowKnown)
            RestartBurst(in state);
    }

    /// <summary>开打第一拍（毫秒；`long.MinValue` = 还没锚过）。</summary>
    public long CombatFirstBeatMs => _combatFirstBeatMs;

    /// <summary>
    /// 歌被整条搁置过几**段**（只读诊断）。一段 = 从第一次被判非法到真的切出去（或歌换了），
    /// 中间按 <see cref="BardPolicyParameters.SongCutRetryMs"/> 重试多少次都只算一次——否则"每 0.5 秒重试一次"
    /// 会把读数刷成重试次数，`noteSkipped=song` 就不再是"错过了几刀歌"。
    /// </summary>
    public int SongBlockCount => _songBlockCount;

    /// <summary>爆发排班项被搁置过几次（只读诊断；每次只停那一项）。</summary>
    public int BurstStepSkipCount => _burstStepSkipCount;

    /// <summary>清空跨帧状态（换场/重开）。</summary>
    public void Reset()
    {
        _songBlockCount = 0;
        _burstStepSkipCount = 0;
        _observedAtMs = NeverMs;
        _lastSong = -1;
        _cycleAnchorMs = NeverMs;
        _songBlockedUntilMs = NeverMs;
        _songBlockActive = false;
        _songCutDeferredSong = -1;
        _songDeferralSpentMs = 0;
        _lastWindowOpen = false;
        _combatFirstBeatMs = NeverMs;
        ClearBurst();
    }

    /// <summary>
    /// 每帧观察一次：歌换到轴首曲时重置周期锚点；时间轴的爆发窗按上升沿/下降沿重置窗头锚点。
    ///
    /// <para>
    /// 幂等（同一帧重复调用没有副作用），因为两条车道都会走到它。
    /// </para>
    /// </summary>
    public void Observe(in PlannerState state)
    {
        if (_observedAtMs == state.NowMs)
            return;

        _observedAtMs = state.NowMs;
        var now = state.NowMs;

        var song = BardMechanics.SongOf(in state);
        if (song != _lastSong)
        {
            _lastSong = song;

            // 歌真的换了 = 上一段搁置结束（顺利切出去与"等到自己放弃"都走这里）。
            _songBlockActive = false;

            // 新的一首重新拿到"让一次"的机会（让位的上界靠这一条复位撑住）。
            _songCutDeferredSong = -1;

            // 轴首曲起唱 = 新的一圈：周期锚点复位，**让位预算也复位**（上一圈的位移不带到下一圈）。
            if (_plan.SongAxis.Count > 0 && song == SongOfStep(0))
            {
                _cycleAnchorMs = now;
                _songDeferralSpentMs = 0;
                if (!state.BurstWindowKnown)
                    RestartBurst(in state);
            }
        }

        if (!state.BurstWindowKnown)
            return;

        if (state.InBurstWindow != _lastWindowOpen)
        {
            _lastWindowOpen = state.InBurstWindow;
            if (state.InBurstWindow)
                RestartBurst(in state);
            else
                ClearBurst();
        }
    }

    /// <summary>到点了就返回这一帧该强制交出的动作。</summary>
    public bool TryDue(in PlannerState state, out ScheduledStep step)
    {
        step = default;
        return TryDueSong(in state, out step) || TryDueBurst(in state, out step);
    }

    /// <summary>
    /// 窗尾 DoT 刷新项到期就交出（<see cref="SchedulePlan.WindowTailDot"/>）。
    ///
    /// <para>
    /// 与 <see cref="TryDue"/> 分开：那里是 oGCD 排班（歌与窗头开关），这一件是 GCD。
    /// 混进去会让 <c>BardScheduleArbiter.TryForce</c> 把一件 GCD 当成 oGCD 塞进织入点，
    /// 所以它由 GCD 车道在候选域里单独找。
    /// </para>
    /// <para>
    /// 判据全是**当帧事实**：本圈有窗且仍在窗内、猛者剩余掉进窗尾宽度、目标身上任一条 DoT
    /// 的剩余进了机制门、本圈还没交过。安全层的改判不受影响——它在裁剪之前算好，到这一发
    /// 真的快断时会直接改判（<c>BardPruneRules.Note</c> 的既有豁免），本项排它之后。
    /// </para>
    /// </summary>
    /// <param name="state">当帧规划状态。</param>
    /// <param name="step">到期的那一件（未到期时为空）。</param>
    public bool TryDueWindowTail(in PlannerState state, out ScheduledStep step)
    {
        step = default;
        if (_plan.WindowTailDot is not { } item || _windowTailFired)
            return false;

        // 有时间轴时窗是外部数据，窗外不排；无时间轴的场次没有窗可读，锚点本身就是窗头。
        if (state.BurstWindowKnown && !state.InBurstWindow)
            return false;

        if (_burstAnchorMs == NeverMs && !state.BurstWindowKnown)
            return false;

        // 窗尾 = 猛者剩余掉到门槛以内。猛者没挂（0）说明窗其实没开，不排——
        // 这一项买的是"快照锁进猛者那一档"，猛者不在时它没有任何意义。
        var ragingRemainingMs = MaxSelfStatusRemaining(in state, BardStatusIds.RagingStrikes);
        if (ragingRemainingMs <= 0 || ragingRemainingMs > item.TailLeadMs)
            return false;

        if (!AnyDotWithin(in state, item.RefreshWithinMs))
            return false;

        if (!BardActions.TryFindByCanonicalId(item.ActionId, out _))
            return false;

        step = new ScheduledStep(item.ActionId);
        return true;
    }

    /// <summary>这一件交出成功（调用方已确认落地）。</summary>
    public void NoteSubmitted(in ScheduledStep step)
    {
        if (_plan.WindowTailDot is { } tail && tail.ActionId == step.ActionId)
        {
            _windowTailFired = true;
            return;
        }

        var index = IndexOfStep(step.ActionId);
        if (index >= 0)
        {
            _burstFired[index] = true;
            return;
        }

        // 歌落地 = 这一段搁置成功结束，下一次被判非法要重新记一段。
        _songBlockActive = false;
    }

    /// <summary>
    /// 这一件到期却不合法（复唱没转好、起手 plan 刚在同一拍交过）：搁置再试，期间让同一圈里后面的项照常排出去。
    ///
    /// <para>
    /// 爆发项搁置 <see cref="BardPolicyParameters.BurstStepSkipGraceMs"/>：搁置而不是跳过，
    /// 因为跳过会整圈丢掉这一件（实测每圈少两件开关），而"复唱还差两秒"只是晚一点交。
    /// </para>
    /// <para>
    /// 歌搁置 <see cref="BardPolicyParameters.SongCutRetryMs"/>：它买的是同一个切点"等到复唱就绪"，
    /// 不是"这一件先跳过"，所以两个数分开。歌轴被按住时挡掉的是整条歌轴，一次几百毫秒的错过
    /// 会被放大成相位漂移（`acr/docs/ai-acr/strategy-discovery.md` 根因 2）。`0` 等于取消这条搁置
    /// （每帧重问），已实测否证：free 与 selection 不变，phase 的搁置段数涨到 5、越过地板 2。
    /// </para>
    /// </summary>
    public void NoteSkipped(in ScheduledStep step, in PlannerState state, long retryAfterMs = 0)
    {
        var index = IndexOfStep(step.ActionId);
        if (index < 0)
        {
            // 一段只记一次：重试是同一段里的重复询问，不是又错过了一刀。
            // 注意这里**不能**按"复唱还差多久"来豁免计数：`songLapse == 0` 只说明歌没断档，
            // 而搁置是另一件事（切点被挤到非法、等了一整段）。两个读数分开看，地板同时读它们。
            if (!_songBlockActive)
            {
                _songBlockActive = true;
                _songBlockCount++;
            }

            _songBlockedUntilMs = state.NowMs + _parameters.SongCutRetryMs;
            return;
        }

        // 每被搁置一次记一次（含 grace 内的重试）：这是跨版本可比的尺子，别换成"每圈错过几件"。
        _burstStepSkipCount++;

        _burstBlockedUntil[index] = state.NowMs + BurstRetryMs(retryAfterMs);
        if (Environment.GetEnvironmentVariable("BARD_TRACE_BURST_BLOCK") is not null)
        {
            Console.Error.WriteLine(
                "[burst-block] now=" + state.NowMs.ToString(CultureInfo.InvariantCulture)
                + " index=" + index.ToString(CultureInfo.InvariantCulture)
                + " until=" + _burstBlockedUntil[index].ToString(CultureInfo.InvariantCulture)
                + " retry=" + retryAfterMs.ToString(CultureInfo.InvariantCulture));
        }
    }

    // 搁置多久再看：调用方能算出"复唱还差多久"时按那个数走（夹在**一个 GCD 槽**与整段搁置之间），
    // 算不出就用整段。夹下界的理由：一被拒就每帧重问会把 `noteSkipped` 刷成帧数，读数就没意义了；
    // 夹上界的理由：复唱差 5 秒以上时"整段搁置"仍然比每帧重问便宜。
    private long BurstRetryMs(long retryAfterMs)
    {
        var grace = _parameters.BurstStepSkipGraceMs;
        if (retryAfterMs <= 0)
            return grace;

        return Math.Clamp(retryAfterMs, GeneratedFacts.GcdSlotMs, grace);
    }

    /// <summary>
    /// 这一首的切歌是不是已经为"先兑现诗心"让过一次（每首歌最多一次）。
    ///
    /// <para>
    /// 让位的**上界**由这里撑住：标记按"歌"存，`Observe` 看到歌真的换了就复位。所以同一首歌
    /// 第二次到点必须照常切，歌轴最多被推后一个织入槽——否则"每次都先打一发 PP"会把切歌
    /// 无限往后推，直到歌自己断档。
    /// </para>
    /// </summary>
    /// <param name="state">当帧规划状态（读当前在唱的那首）。</param>
    public bool SongCutDeferred(in PlannerState state) =>
        _songCutDeferredSong >= 0 && _songCutDeferredSong == BardMechanics.SongOf(in state);

    /// <summary>
    /// 这一刀还让得起吗：本圈已花的让位预算 + 这一次的代价 ≤ 表给的歌轴余量。
    ///
    /// <para>
    /// `SongCutDeferred` 只保证"一首歌一圈让一次"，那是**次数**上界；这条是**毫秒**上界。
    /// 两者缺一不可：出厂余量 1 500、一刀 600，三首各让一次就是 1 800，第三次必须被拒，
    /// 否则切点会被推到复唱就绪之前（`no charge left in the recast group` 又回来了）。
    /// 余量 0 的表（旧排班、手写表）一律不让——没有余量就没有位移空间。
    /// </para>
    /// </summary>
    /// <param name="costMs">这一次让位的代价（毫秒；生产恒为 <see cref="SongCutDeferCostMs"/>）。</param>
    public bool CanDeferSongCut(long costMs) => _songDeferralSpentMs + costMs <= SongCycleSlackMs;

    /// <summary>
    /// 记一笔"这一首的切歌让了一格给诗心"。只记状态，不记搁置也不加计数：
    /// 让位不是"跳过这一刀"，下一次到点照常切（见 <see cref="SongCutDeferred"/> 的上界），
    /// 但它要**吃掉预算**（见 <see cref="CanDeferSongCut"/>）。
    /// </summary>
    /// <param name="state">当帧规划状态（记当前在唱的那首）。</param>
    public void NoteSongCutDeferred(in PlannerState state)
    {
        _songCutDeferredSong = BardMechanics.SongOf(in state);
        _songDeferralSpentMs += SongCutDeferCostMs;
    }

    /// <summary>
    /// 排班覆盖时，换歌**只能由排班强制交出**：正在唱轴上的歌时，候选域里的一切换歌动作都剔掉。
    ///
    /// <para>
    /// 这就是把"什么时候切"从逐拍估值里拿走的那一刀：`BardSongValue.Delta` 只比"旧歌剩余几跳 vs 新歌满几跳"，
    /// 那个差值恒为正，于是没有这张表时它会在 3 秒内把三首全按掉，然后 80 秒无歌。
    /// </para>
    /// </summary>
    /// <param name="state">当帧规划状态。</param>
    /// <param name="catalog">被问的那一条目录动作。</param>
    public bool BlocksSongSwitch(in PlannerState state, BardAction catalog) =>
        BlocksSongSwitch((BardSong)BardMechanics.SongOf(in state), catalog);

    /// <summary>
    /// 同上，但歌作为**事实**直接传进来：裁剪在约束重建之前就要求出答案，那一刻还没有当帧的
    /// <see cref="PlannerState"/>（投影在重建之后），而观测层已经给出了当帧在场的那首。
    /// </summary>
    /// <param name="song">此刻正在唱的歌。</param>
    /// <param name="catalog">被问的那一条目录动作。</param>
    public bool BlocksSongSwitch(BardSong song, BardAction catalog)
    {
        if (!BlocksSongSwitches(song))
            return false;

        // 目录项的规范 id 与事实表的动作 id 同值（100 级形态；不做替换解析），所以这里直接查事实表。
        var spec = BardActionTable.Find((int)BardActions.Of(catalog).CanonicalId);
        return spec is not null && BardSongCycle.TryTargetSong(in spec, out _);
    }

    /// <summary>
    /// 排班覆盖中吗（**状态级**判据，与"是哪一件换歌动作"无关）：轴非空，且此刻正在唱轴上的歌。
    ///
    /// <para>
    /// 这个形状让裁定的**主体**从"逐候选判"变成"逐帧判一次、由ledger按动作 id 展开"：
    /// 拆出来之后，<see cref="BlocksSongSwitch(BardSong, BardAction)"/> 仍然是逐动作版本的唯一实现，
    /// 状态级判据只此一处。
    /// </para>
    /// </summary>
    /// <param name="song">此刻正在唱的歌。</param>
    public bool BlocksSongSwitches(BardSong song) =>
        _plan.SongAxis.Count > 0 && IndexOf((int)song) >= 0;

    /// <summary>
    /// 排班覆盖时被剔出候选域的换歌动作（写进 <paramref name="destination"/>，返回条数）。
    ///
    /// <para>
    /// 逐条走 <see cref="BlocksSongSwitch(BardSong, BardAction)"/>，所以"哪些动作算换歌"这个知识仍然只有一处
    /// （<c>BardSongCycle.TryTargetSong</c> 认定歌动作）。顺序即目录顺序。
    /// </para>
    /// </summary>
    /// <param name="song">此刻正在唱的歌。</param>
    /// <param name="destination">写入目标；长度不足时只写前若干条。</param>
    /// <returns>写入的条数（不覆盖时为 0）。</returns>
    public int CollectBlockedSongSwitches(BardSong song, Span<BardAction> destination)
    {
        if (!BlocksSongSwitches(song))
            return 0;

        var written = 0;
        for (var index = 0; index < BardActions.Count && written < destination.Length; index++)
        {
            var catalog = (BardAction)index;
            if (BlocksSongSwitch(song, catalog))
                destination[written++] = catalog;
        }

        return written;
    }

    /// <summary>
    /// 绝峰箭暂缓时被剔出候选域的动作（0 或 1 条）。
    ///
    /// <para>
    /// 判据是**两条时间事实**：猛者还开着且剩余不少于门槛（窗还没关，等一下更划算），
    /// 或者猛者冷却短于门槛（下一发绝峰箭的爆裂箭正好能压进新窗）。两条都不成立就立刻兑现——
    /// 这条规则只描述"什么时候值得等"，不描述"该打什么"，所以它落在排班面而不是候选域或价格里。
    /// </para>
    /// <para>
    /// 窗头当拍织不进去时，等待会把兑现点推过可用尾部：排班项可以为这种情况给出更窄的备用门槛，
    /// 逐项回落（没给备用值的门槛保持原值）。
    /// </para>
    /// </summary>
    /// <param name="ragingRemainingMs">猛者剩余毫秒；0 = 没开。</param>
    /// <param name="ragingCooldownMs">猛者冷却剩余毫秒；0 = 已就绪。</param>
    /// <param name="destination">写入目标；长度不足时只写前若干条。</param>
    /// <returns>写入的条数（不暂缓时为 0）。</returns>
    public int CollectHeldApex(long ragingRemainingMs, long ragingCooldownMs, Span<BardAction> destination)
    {
        if (_plan.ApexHold is not { } rule || destination.IsEmpty)
            return 0;

        // 窗头当拍织不进去时，宽出来的暂缓会把兑现点推过可用尾部：有备用门槛就用备用门槛
        // （逐项回落，未给备用值的门槛保持原样）。
        var remainingThreshold = rule.RagingRemainingAtLeastMs;
        var cooldownThreshold = rule.RagingCooldownBelowMs;
        if (_burstHeadDefer == 1)
        {
            remainingThreshold = rule.RagingRemainingAtLeastMsWhenHeadUnweavable ?? remainingThreshold;
            cooldownThreshold = rule.RagingCooldownBelowMsWhenHeadUnweavable ?? cooldownThreshold;
        }

        if (ragingRemainingMs < remainingThreshold && ragingCooldownMs >= cooldownThreshold)
            return 0;

        if (!BardActions.TryFindByCanonicalId(rule.ActionId, out var action))
            return 0;

        destination[0] = action;
        return 1;
    }

    /// <summary>
    /// 窗头还没交齐时被剔出候选域的动作（0 ~ <see cref="SchedulePlan.BurstHeadHold"/> 条）。
    ///
    /// <para>
    /// 判据只有一条**排班事实**：这一圈有窗（锚点非空）且窗头还有没交出的件。窗头四件分拍落地，
    /// 在它们交齐之前把 DoT 续期那一发打出去，快照会记成没吃到团辅的基准；扣到交齐再续才对。
    /// 所以这条规则描述的是"什么时候值得等"，与 <see cref="CollectHeldApex"/> 同一性质，落在排班面。
    /// </para>
    /// </summary>
    /// <param name="destination">写入目标；长度不足时只写前若干条。</param>
    /// <returns>写入的条数（窗头已交齐或没有窗时为 0）。</returns>
    public int CollectHeldBurstHead(Span<BardAction> destination)
    {
        if (destination.IsEmpty || _plan.BurstHeadHold.Count == 0)
            return 0;

        if (_burstAnchorMs == NeverMs || BurstStepIndex >= _plan.BurstHead.Count)
            return 0;

        var written = 0;
        foreach (var step in _plan.BurstHeadHold)
        {
            if (written == destination.Length)
                break;

            if (BardActions.TryFindByCanonicalId(step.ActionId, out var action))
                destination[written++] = action;
        }

        return written;
    }

    /// <summary>
    /// PP 持层 gate：诗心**还差一层到档位**、而下一次诗心判定落在这一发 GCD 之内时，扣住 PP。
    ///
    /// <para>
    /// 事实：PP 的威力按层数是 100 / 220 / 360（1 / 2 / 3 层），每层诗心另值 5 点灵魂之声；
    /// 诗心每 3 000 毫秒判定一次、80% 概率 +1 层，上限 3（Mage's Ballad 4）。2 层时立刻交出
    /// 等于放弃"再等一次判定就 3 层"的 140 威力差，而这一次判定往往就落在同一个 GCD 里。
    /// </para>
    /// <para>
    /// 判据只有两条时间事实，都写在 <see cref="BardPolicyParameters"/> 里：差一层
    /// （<see cref="BardPolicyParameters.PpMinStacksToHold"/>）与判定的等待余量
    /// （<see cref="BardPolicyParameters.PpProcGuardMs"/>）。到顶必交（<c>stacks &gt;= 目标</c>），
    /// 1 层随缘（再攒一层的期望不值一个 GCD 的延迟）。它落在裁剪面（软禁令），与
    /// <see cref="CollectHeldApex"/>、<see cref="CollectHeldBurstHead"/> 同一条通道，
    /// 因此安全层要的那一发照旧会豁免（<c>BardPruneRules.Note</c>），不新增旁路。
    /// </para>
    /// </summary>
    /// <param name="facts">当帧事实：诗心层数、歌剩余、GCD 剩余。</param>
    /// <param name="destination">写入目标；长度不足时不写。</param>
    /// <returns>写入的条数（不扣时为 0）。</returns>
    public int CollectHeldPitchPerfect(in PitchPerfectHoldFacts facts, Span<BardAction> destination)
    {
        if (destination.IsEmpty || !HoldsPitchPerfect(in facts))
            return 0;

        destination[0] = BardAction.PitchPerfect;
        return 1;
    }

    /// <summary>PP 该不该扣住（判据的唯一实现；<see cref="CollectHeldPitchPerfect"/> 与测试共用）。</summary>
    /// <param name="facts">当帧事实：诗心层数、歌剩余、GCD 剩余。</param>
    public bool HoldsPitchPerfect(in PitchPerfectHoldFacts facts)
    {
        var target = _parameters.PpMinStacksToHold;

        // 关（0/1 层目标）、没得交（0 层）、已经到顶（`PpMinStacksToHold` 及以上）都不扣。
        if (target <= 1 || facts.Stacks <= 0 || facts.Stacks >= target)
            return false;

        // 只在"差一层到档位"时扣：`PpMinStacksToHold = 3` 就是 2 层那一次。
        if (facts.Stacks != target - 1)
            return false;

        // 读不到歌剩余就不猜（`SongRemainingMs` 是观测值，负数只可能是未知）。
        if (facts.SongRemainingMs <= 0)
            return false;

        // 下一次诗心判定 = 歌剩余对判定间隔取余（与 `PlanGaugeField.GlobalProcTicks` 同一口径：
        // 判定按歌的 3 秒网格走、跨歌累计）。余量为 0 = 此刻正在判定点上。
        var nextProcInMs = facts.SongRemainingMs % BardGaugeFacts.SongProcIntervalMs;

        // GCD 剩余 = 这一发 PP 真正落地的等待；问的是"等得到下一次判定吗"。
        return nextProcInMs <= facts.GcdRemainingMs + _parameters.PpProcGuardMs;
    }

    // 歌分支：正在唱轴上的歌，且本首剩余量到了"提前量 + 织入余量"，就交出下一首（环形）。
    private bool TryDueSong(in PlannerState state, out ScheduledStep step)
    {
        step = default;
        if (_plan.SongAxis.Count == 0)
            return false;

        var index = IndexOf(BardMechanics.SongOf(in state));
        if (index < 0)
            return false;

        if (state.NowMs < _songBlockedUntilMs)
            return false;

        if (!state.TryGetGauge(PlanGaugeField.SongRemainingMs, out var remainingMs))
            return false;

        if (remainingMs > _plan.SongAxis[index].CutLeadMs + _parameters.SongCutWeaveLeadMs)
            return false;

        var next = _plan.SongAxis[(index + 1) % _plan.SongAxis.Count];

        // 复唱没就绪就不叫"到期"。切点按歌剩余算，而下一首的充能比它晚 1-2 秒是**常态**
        // （一首歌被切得比它自己的复唱略早）；照旧交出去只会被拒一次、记一次 `noteSkipped.song`，
        // 于是这个读数变成"每个周期一条"的相位噪声而不是失误数——歌该在哪一拍切完全没变。
        if (!HasCharge(in state, next.ActionId))
            return false;

        step = new ScheduledStep(next.ActionId);
        return true;
    }

    // 这一发在自己的复唱组里还有充能吗。查不到动作或查不到组就当"有"：调度器不猜职业表。
    private static bool HasCharge(in PlannerState state, uint actionId)
    {
        if (BardActionTable.Find((int)actionId) is not { } spec)
            return true;

        var group = state.IndexOfRecastGroup(BardActionTable.GroupKeyOf(spec));
        return group < 0 || state.RecastGroups[group].Charges > 0;
    }

    // 爆发分支：窗头之后第 GcdOffset 个 GCD 的第 WeaveSlot 格到了、本圈还没交过、也没被搁置，就交出这一件。
    // 窗内动作是一个**集合**（攻略对这几件的先后无所谓），所以这里不排游标：每一件各看各的到期时刻。
    // 唯一的例外是"光辉不能抢在猛者之前"——它的后续 GCD（返场余音）要落进猛者窗口，见下。
    private bool TryDueBurst(in PlannerState state, out ScheduledStep step)
    {
        step = default;
        if (_burstAnchorMs == NeverMs || _burstFired.Length == 0)
            return false;

        if (state.BurstWindowKnown && !state.InBurstWindow)
            return false;

        // 表序仍是第一判据（同偏移的两件按列表下标先猛者后战斗之声），只在**同一个 GCD 内**
        // 把到期更早的织入格提到前面：`WeaveSlot` 1 的那件必须等槽位到（DueAt 已含 600 ms），
        // 而 0 的那件若被搁置/被保序 gate 挡住，1 的也不会抢在它前面交。
        var chosen = -1;
        for (var index = 0; index < _plan.BurstHead.Count; index++)
        {
            if (_burstFired[index] || state.NowMs < _burstBlockedUntil[index])
                continue;

            var item = _plan.BurstHead[index];
            if (state.NowMs < DueAt(item))
                continue;

            // 本圈保序：猛者（101）还没交出时，光辉（25785）到期也不交出。否则光辉先落地，
            // 它的返场余音会早猛者 0.6 秒，整发 700 掉出窗（lindwurm 第 3/4 圈实测）。
            // 只在时间轴声明了窗时生效：无轴场的锚点是歌轴周期起点，窗头常常开在猛者复唱之前，
            // 这时保序会把光辉压到十几秒后，反而丢自己的窗（实测 150 秒假人 own-buff 38.1%→32.7%）。
            if (state.BurstWindowKnown && IsRadiantFinaleGatedByRagingStrikes(item.ActionId))
                continue;

            if (chosen < 0 || IsEarlierWeaveSlot(item, _plan.BurstHead[chosen]))
                chosen = index;
        }

        if (chosen < 0)
            return false;

        step = new ScheduledStep(_plan.BurstHead[chosen].ActionId);
        return true;
    }

    // 同一 GCD 内按织入格定先后：有效 GCD 索引不同就保持表序（那是"哪一拍"的问题，不是"哪一格"），
    // 相同才比 WeaveSlot（小者先）。两件的有效索引都含本圈整体退让，所以退让之后仍然只比同一拍。
    private bool IsEarlierWeaveSlot(in BurstHeadStep candidate, in BurstHeadStep incumbent) =>
        EffectiveOffsetOf(candidate) == EffectiveOffsetOf(incumbent)
        && candidate.WeaveSlot < incumbent.WeaveSlot;

    // 本圈保序：猛者还没交出时，光辉不抢先。
    // 这里只保这一条链，不推广成"所有后档位等前档位"：同一份 KPI 下，宽口径还会把纷乱箭
    // 一并推迟 2.1 秒，390 秒场次多掉 418 伤害（实测，见 artifacts/analysis/align-fix.md）。
    private bool IsRadiantFinaleGatedByRagingStrikes(uint actionId)
    {
        if (actionId != BardActions.Of(BardAction.RadiantFinale).CanonicalId)
            return false;

        var ragingIndex = IndexOfStep(BardActions.Of(BardAction.RagingStrikes).CanonicalId);
        return ragingIndex >= 0 && !_burstFired[ragingIndex];
    }

    // 到期时刻 = 窗头 + (排班偏移 + 本圈整体退让) 个 GCD 槽 + (该 GCD 内的织入格 × 织入预算)。
    // 退让只在"有时间轴窗、且窗头当拍容量报零"时发生；无时间轴与读不到容量的路径照排班原偏移走。
    // 窗头当拍织不进去时，排班项可以给出一个**退让前**的备用槽位：它与退让叠加后落在同一拍，
    // 不会像 +2 槽那样被再推成 +3 槽而溢出窗尾。
    // 织入格是相对**这个 GCD 的起点**算的：槽位 0 就是起点那一刻（与字段出现之前逐位相同），
    // 槽位 1 = 再等一发动画锁（`WeaveLockBudgetMs` = 600 ms），所以两件团辅能用满一拍的 two weave。
    private long DueAt(in BurstHeadStep item) =>
        _burstAnchorMs
        + (EffectiveOffsetOf(item) * GeneratedFacts.GcdSlotMs)
        + (Math.Max(0, item.WeaveSlot) * WeaveLockBudgetMs);

    // 本圈这一件落在第几个 GCD：排班槽位（必要时换成备用槽位）+ 本圈整体退让。
    private int EffectiveOffsetOf(in BurstHeadStep item) => OffsetOf(item) + _burstHeadDefer;

    // 本圈该用排班项的哪个槽位：窗头不可织入且有备用槽位时用备用槽位，否则用原槽位。
    private int OffsetOf(in BurstHeadStep item) =>
        _burstHeadDefer == 1 && item.GcdOffsetWhenHeadUnweavable is { } unweavable
            ? unweavable
            : item.GcdOffset;

    // 排班表里这一件是第几项（按动作 id 找第一项；爆发包里的动作不重复）。
    private int IndexOfStep(uint actionId)
    {
        for (var index = 0; index < _plan.BurstHead.Count; index++)
        {
            if (_plan.BurstHead[index].ActionId == actionId)
                return index;
        }

        return -1;
    }

    // 当前在唱的是轴上第几首（不在轴上返回 -1）。
    private int IndexOf(int song)
    {
        if (song == 0)
            return -1;

        for (var index = 0; index < _plan.SongAxis.Count; index++)
        {
            if (SongOfStep(index) == song)
                return index;
        }

        return -1;
    }

    // 轴上一项对应哪首歌。表里存的是**动作 id**（要按哪个键），
    // 而量谱的 `ActiveSong` 是 `BardSong` 枚举（1..3）——两者的对应关系由事实表给出，不在这里另写一张表。
    private int SongOfStep(int index)
    {
        var spec = BardActionTable.Find((int)_plan.SongAxis[index].ActionId);
        return spec is not null && BardSongCycle.TryTargetSong(in spec, out var song) ? (int)song : 0;
    }

    private void RestartBurst(in PlannerState state) => RestartBurstAt(in state, BurstAnchorFor(in state));

    /// <summary>
    /// 这一圈窗头锚在哪一拍。
    ///
    /// <para>
    /// **时间轴优先**：声明了爆发窗就用窗头当拍（上升沿那一刻的 `state.NowMs`）。没有时间轴时锚在
    /// "开打第一拍 + (N-1) 个 GCD 槽"——第 N-1 拍是猛者的落地拍——再按 120 秒周期**从第一拍起算**。
    /// 从第一拍而不是从当前帧起算，是因为歌轴一圈实际是 120.9 秒：跟着切歌帧走的话每圈都会漂，
    /// 第三圈的四件团辅就会离队友窗越来越远。
    /// </para>
    /// </summary>
    private long BurstAnchorFor(in PlannerState state)
    {
        if (state.BurstWindowKnown || _combatFirstBeatMs == NeverMs)
            return state.NowMs;

        var leadMs = Math.Max(0, PartyWindowStartMs - GeneratedFacts.GcdSlotMs);
        var cycles = Math.Max(0, (state.NowMs - _combatFirstBeatMs) / PartyBuffCycleMs);
        return _combatFirstBeatMs + leadMs + (cycles * PartyBuffCycleMs);
    }

    private void RestartBurstAt(in PlannerState state, long anchorMs)
    {
        _burstAnchorMs = anchorMs;
        _burstHeadDefer = HeadAnchoredBurstIsUnweavable(in state) ? 1 : 0;
        _windowTailFired = false;
        Array.Clear(_burstFired);
        Array.Clear(_burstBlockedUntil);
    }

    // 自己身上某条状态的剩余毫秒（取最长的那一条；没挂或读不到到期时刻返回 0）。
    // 口径与 `BardExpectedGain.MaxDotRemaining` 相同：只认"在场且到期时刻已知"的格子。
    private static long MaxSelfStatusRemaining(in PlannerState state, uint statusId)
    {
        var best = 0L;
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsUsed || slot.StatusId != statusId || !slot.HasKnownExpiry)
                continue;

            var remaining = slot.ExpiresAtMs - state.NowMs;
            if (remaining > best)
                best = remaining;
        }

        return best;
    }

    // 目标身上任一条 DoT 的剩余是否进了门槛（与 DoT 定价同一扫描口径）。
    private static bool AnyDotWithin(in PlannerState state, long withinMs)
    {
        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            for (var slot = 0; slot < PlanCapacity.EnemyStatusesPerEnemy; slot++)
            {
                var status = state.Enemies[enemy].Statuses[slot];
                if (!status.IsUsed || !status.HasKnownExpiry)
                    continue;

                if (status.StatusId != BardStatusIds.CausticBite && status.StatusId != BardStatusIds.Stormbite)
                    continue;

                if (status.ExpiresAtMs - state.NowMs <= withinMs)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 排班把首件压在**窗头当拍**、而窗头那一刻**织不进去**时必须整体退一个 GCD 槽。
    ///
    /// <para>
    /// 两个条件各是一条事实，合起来才成立：
    /// </para>
    /// <para>
    /// **① 排班把首件放在窗头当拍**（<c>BurstHead[0].GcdOffset == 0</c>，表按偏移升序）：只有这种排班
    /// 才声称"第一件就在窗头落地"。首件本来就在 +1 及以后的排班没有这个主张，再往后推只会白丢覆盖，
    /// 所以这条规则只对首件在窗头当拍的排班生效。退让发生时，排班项可以用
    /// <see cref="BurstHeadStep.GcdOffsetWhenHeadUnweavable"/> 给出退让前就该用的槽位，
    /// 让叠加后的落点与可织入窗口一致（见 <see cref="OffsetOf"/>）。
    /// </para>
    /// <para>
    /// **② 窗头这一拍织不进去**：先得有窗（<see cref="PlannerState.BurstWindowKnown"/>，无时间轴时
    /// 锚点只是歌轴周期的起点，不是窗头），再看宿主的织入容量读数**报出了零**
    /// （<see cref="PlannerState.WeaveCapacityKnown"/> 为真且
    /// <see cref="PlannerState.WeaveSlotsAvailable"/> 为零）。
    /// 窗头落在 GCD 的第二个织入点上时（lindwurm 1 210 ms = GCD 起点 + 1 200），此刻至少有一格，
    /// 第一件当场落地（实测首件滞后 0 ms）；窗头落在 GCD 尾部时（m2s 2 000 ms，该 GCD 只剩 500 ms，
    /// `fit = 0`），压在窗头的那一件**根本交不出去**，只能等下一个织入点，
    /// 于是"前移一槽"并不改变首件相对窗头的滞后（实测两边都是 1 100 ms），收益归零；
    /// 更糟的是整块 20 000 ms 的 buff 窗被一起提前，窗尾不再覆盖到（m2s 第一窗 base 猛者窗
    /// `[5 610,25 610)` 压住轴窗结束，cand `[3 110,23 110)` 尾巴空出 2 500 ms）。
    /// m1s 的窗头是 1 400 ms（`fit = 1`，还织得进去），不触发这条规则。
    /// </para>
    /// <para>
    /// 读不到容量（时间轴缺席、夹具、离线标签）按"不拦"处理：那正是
    /// <see cref="PlannerState.WeaveCapacityKnown"/> 的既有极性（没有读数 ≠ 一格都没有），
    /// 排班照原样执行，不因为一个缺失的读数把整组动作换到另一个偏移上。
    /// </para>
    /// </summary>
    private bool HeadAnchoredBurstIsUnweavable(in PlannerState state) =>
        _plan.BurstHead.Count > 0
        && _plan.BurstHead[0].GcdOffset == 0
        && state.BurstWindowKnown
        && state.WeaveCapacityKnown
        && state.WeaveSlotsAvailable <= 0;

    private void ClearBurst()
    {
        _burstAnchorMs = NeverMs;
        _burstHeadDefer = 0;
        _windowTailFired = false;
        Array.Clear(_burstFired);
        Array.Clear(_burstBlockedUntil);
    }

    private void AllocateBurst()
    {
        _burstFired = new bool[_plan.BurstHead.Count];
        _burstBlockedUntil = new long[_plan.BurstHead.Count];
        Array.Fill(_burstBlockedUntil, NeverMs);
        _burstAnchorMs = NeverMs;
        _burstHeadDefer = 0;
    }
}
