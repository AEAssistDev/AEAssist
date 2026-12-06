using System.Globalization;

using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Bard;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Policy;

/// <summary>排班表在这一帧要求交出的一件动作。</summary>
public readonly record struct ScheduledStep(uint ActionId);

/// <summary>
/// 把 <see cref="SchedulePlan"/> 变成「这一帧该交哪一件」的状态机，一个策略实例一个。
/// 它只做两件事：**歌轴**（过了一圈锚点 + 本首偏移的绝对网格目标就交出轴上的下一首，天然硬 120 秒）
/// 与**爆发窗头**（窗头之后按 GCD 序号交出开关）。两件事都是「到点就交」，不参与收益排序——
/// 三首歌的复唱是 120 秒、开关与纷乱箭的威力是 0，逐拍估值给不出这两个答案。排班未覆盖的地方一律放行：
/// 歌轴空时换歌仍由 <see cref="Valuation.BardSongValue.Delta"/> 裁决，爆发项为空时零威力动作照旧不交。
/// 爆发窗锚点有三处来源，**时间轴优先**：声明了 `Allowed` 窗时锚点取窗头（<see cref="PlannerState.InBurstWindow"/>
/// 的上升沿）；复活后落网格的重锚取当帧（<see cref="AlignCycleAnchor"/>）；两者都没有时退回**开打第一拍**
/// （<see cref="AnchorAtCombatFirstBeat"/>）+ `(N-1)` 个 GCD 槽并按 120 秒周期复现——
/// 于是「这一场几点开爆发」永远来自外部数据或这一把的开打瞬间，包自己不带固定相位。
/// </summary>
public sealed class BardScheduler
{
    // 爆发搁置诊断开关：启动时读取一次环境变量，避免热路径反复读取进程环境块。
    private static readonly bool TraceBurstBlockEnabled =
        Environment.GetEnvironmentVariable("BARD_TRACE_BURST_BLOCK") is not null;

    private const long NeverMs = long.MinValue;

    private SchedulePlan _plan;
    private BardPolicyParameters _parameters;

    // 本帧是否已经观察过；两条车道共用一个值，跟随 `BardResolver.Refresh` 的帧去重。
    private long _observedAtMs = NeverMs;

    // 上一次看到的歌（换歌边沿靠它识别）。
    private int _lastSong = -1;

    // 切歌被复唱按住时的重试截止时刻：期间让爆发窗头先排，不被一首还没转好的歌挡住。
    private long _songBlockedUntilMs = NeverMs;

    // 当前这一段搁置是否已经记过数。一段 = 从第一次被判非法到真的切出去（或歌换了），
    // 中间的按 `SongCutRetryMs` 重试都落在同一段里，所以只记一次。
    private bool _songBlockActive;

    // 这一首歌的切换是不是已经让过一次（为「先兑现诗心」让的那个织入槽）。存的是歌（0 = 没在唱，
    // -1 = 本首还没让过）；歌真的换了就复位，于是每首歌只让一次。不参与搁置与计数：让位不是「跳过」。
    private int _songCutDeferredSong = -1;

    // 本圈已经花掉的让位预算（毫秒）。一圈 = 从轴首曲起唱到下一圈轴首曲；预算 = 表的歌轴余量。
    // 一首一圈最多让一次、一刀 +600 毫秒，三首就是 1 800 毫秒，已经超过出厂余量 1 500——
    // 所以「每首一次」不够，必须再拿这个总账卡住第三刀（见 `CanDeferSongCut`）。
    private long _songDeferralSpentMs;

    // 歌轴周期的**绝对**起点（毫秒，轴首曲起唱的时刻）。`NeverMs` = 还没起唱。
    // 切歌判据是「现在过了这一首的网格目标没有」而不是「这一首还剩多少」：按剩余量切，每次都会晚到下一个
    // 织入格，一圈累计 +1 秒以上，几圈之后放浪神就会落到猛者之后。网格目标按整圈推进（+120 秒），
    // 于是晚到的织入格只让这一段短一点，不会带到下一圈。
    private long _songGridAnchorMs = NeverMs;

    // 本帧要去切的网格目标时刻（`NoteSubmitted` 用它推进 `_songGridAnchorMs`）。
    // 落点写成目标而不是实际落地时刻，是「延迟不积累」的那一半保证。
    private long _songCutTargetMs = NeverMs;

    // 爆发窗头的锚点与每一件「这一圈交出没有 / 什么时候可以再试」。`NeverMs` = 当前没有可排的窗。
    private long _burstAnchorMs = NeverMs;
    private bool[] _burstFired = [];
    private long[] _burstBlockedUntil = [];
    // 开打第一拍（战斗里第一帧的 GCD 槽起点，毫秒）。`NeverMs` = 还没锚过。它与 `_burstAnchorMs` 的区别是
    // **生命期**：后者每一圈都要重写，前者整场只写一次，是「这一把的爆发网格」的唯一原点。
    private long _combatFirstBeatMs = NeverMs;

    // 窗头四件的整体偏移（GCD 槽数）：0 = 排班原样，1 = 整体退一个槽。只在「排班把首件放在窗头当拍、
    // 而窗头那一刻织不进去」时取 1，见 `HeadAnchoredBurstIsUnweavable`。
    private int _burstHeadDefer;

    // 时间轴窗内的上一帧状态，用来识别上升沿/下降沿。
    private bool _lastWindowOpen;

    // 本圈窗尾 DoT 项交出去了没有。与 `_burstFired` 同一生命期：换窗/关窗都清零。
    private bool _windowTailFired;

    // 只读计数：歌按「段」记一次（歌轴停 `SongCutRetryMs` 期间算一次），爆发项每搁置一次记一次。
    // 消费者是训练器的观测层；计数不参与任何判定，加不加它决策逐位相同。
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
    /// 两个常量分住两层（排班在 Policy、相位在 Runtime），数值必须相等。
    /// </summary>
    public const long PartyBuffCycleMs = 120_000;

    /// <summary>
    /// 队伍支援窗在本周期内的起点（毫秒）：起手打 N 发 GCD 就是 `N × 2500`，由策略按设置下发。
    /// 没有时间轴时，爆发窗头锚在它**前面一个 GCD 槽**（第 N-1 拍）：锚点那一拍就是猛者的落地拍，
    /// 四件团辅因此落在第 N-1、N 两拍上（见 <see cref="SchedulePlan.Default"/> 的 `BurstHead`）。
    /// </summary>
    public long PartyWindowStartMs { get; set; } = PartyWindowStartDefaultMs;

    /// <summary>
    /// 一次「先兑现诗心」的让位会吃掉多少余量（毫秒）：完美音调 7404 的 `AnimationLockMs = 600`。
    /// 让位之后切歌**必然**后移一个动画锁（宿主在锁清零前关掉整条 oGCD 车道，`CombatScheduler.cs` 的
    /// `ogcdQueueOpen`），所以「第二格补切歌」实际就是 +600 毫秒。记账按这个常量累加，不按实际观测到的位移
    /// （那要等切完才知道，届时代价已经付了）。
    /// </summary>
    public const long SongCutDeferCostMs = 600;

    /// <summary>
    /// 同一 GCD 内相邻两个织入格之间的预算（毫秒）：= 一个 oGCD 的动画锁。
    /// 与 <c>CombatScheduler.CalculateWindow</c> 的 <c>weavesThatFit</c> 同源——它按
    /// <c>(GcdRemainingMs − 动画锁 − 延迟 − 余量) / WeaveLockBudgetMs</c> 数「这一刻还能插几发」，
    /// 而 <c>ExecutionWindow.WeaveLockBudgetMs</c> 的出厂值就是 600。所以「本 GCD 第二格」= GCD 起点 + 600 ms。
    /// </summary>
    public const long WeaveLockBudgetMs = 600;

    /// <summary>
    /// 歌轴网格的「重新对齐」阈值（毫秒）：一刀比网格目标晚出这么多还没交出去（被搁置、歌断档、刚复活），
    /// 就把网格钉到这一刀上重新开始，而不是按原网格连切两首去追。正常晚到只有几百毫秒（下一个织入格）。
    /// </summary>
    public const long SongGridResyncMs = 5_000;

    /// <summary>
    /// 一个 GCD 槽里最多几发 oGCD（两发）：**宿主执行面的策略默认值**（`ExecutionHostState.MaxWeaves`，
    /// 宿主配置允许三插时才放到三），不是 FFXIV 规则；物理上两发动画锁只占 2 × 600 ms。
    /// 它归入口包执行层，不放进 `BardJobFacts`——那里的成员全是 `= GeneratedFacts.X` 的职业事实。
    /// <c>const</c> 跨程序集是编译期内联：改这里必须连带重编训练器（另一个程序集），否则那里还是旧值。
    /// </summary>
    public const int MaxOgcdsPerGcdSlot = 2;

    /// <summary>当前排班表（诊断与测试读；生产只经构造函数与 <see cref="Replace"/> 改）。</summary>
    public SchedulePlan Plan => _plan;

    /// <summary>
    /// 这张排班表给的歌轴余量（毫秒；见 <see cref="SchedulePlan.SongCycleSlackMs"/>）——也是让位记账的预算上界。
    /// </summary>
    public long SongCycleSlackMs => _plan.SongCycleSlackMs;

    /// <summary>本圈（从轴首曲起唱算起）已经花掉的让位预算（毫秒；只读诊断）。</summary>
    public long SongCutDeferralSpentMs => _songDeferralSpentMs;

    /// <summary>当前两个容差（诊断与测试读）。</summary>
    public BardPolicyParameters Parameters => _parameters;

    /// <summary>
    /// 换一张排班表与那份标量。换表等于换打法：跨帧进度（轴首曲锚点、窗头交了几件、搁置截止）全部作废，
    /// 下一帧按新表重新观察；同一张表重复换是幂等的。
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

    /// <summary>
    /// 复活后把爆发窗头重锚到当帧（WM 落在团辅窗网格上时用）。只在「WM 真的起唱」那一帧调用：
    /// 调用方先跑 <see cref="Observe"/>，本方法再把窗头钉到「现在」——复活后的重锚是**另一条**语义，
    /// 锚点就是当帧，不是第一拍网格（那条网格只服务无时间轴的开场）。
    /// </summary>
    /// <param name="state">当帧状态（`RestartBurst` 要读它的 `NowMs` 与手牌）。</param>
    /// <param name="anchorMs">目标时刻（毫秒，与 `state.NowMs` 同一时钟）；`long.MinValue` = 没有目标，直接返回。</param>
    public void AlignCycleAnchor(in PlannerState state, long anchorMs)
    {
        if (anchorMs == NeverMs)
            return;
        RestartBurstAt(in state, state.NowMs);
    }

    /// <summary>
    /// 把爆发窗头的锚点钉在**开打第一拍**（战斗里第一帧的那个 GCD 槽起点）。**整场只锚一次**：
    /// 之后再调用都是 no-op，直到 <see cref="Reset"/>——调用方每帧都会问一次，而「第一拍」只有一次，
    /// 重复锚会让窗头跟着当前帧无限往后跑，四件团辅永远到不了点。它不抢时间轴的活：声明了爆发窗
    /// （<see cref="PlannerState.BurstWindowKnown"/>）时锚点仍取窗头上升沿，这里只把第一拍记下来备用。
    /// 锚点是参数而不是 <see cref="PlannerState"/> 的字段：那个字段面与大小是规划内核的契约
    /// （53 个字段、`Unsafe.SizeOf` = 7024 B），而「第一帧在战斗里」只有解析器看得见（帧的 `Encounter.InCombat`），
    /// 调度器只拿到投影后的状态——由 <c>BardResolver.Refresh</c> 算好槽起点再喂进来，`PlannerState` 一个字节都不动。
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
    /// 歌被整条搁置过几**段**（只读诊断）。一段 = 从第一次被判非法到真的切出去（或歌换了），中间按
    /// <see cref="BardPolicyParameters.SongCutRetryMs"/> 重试多少次都只算一次——否则「每 0.5 秒重试一次」
    /// 会把读数刷成重试次数，`noteSkipped=song` 就不再是「错过了几刀歌」。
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
        _songBlockedUntilMs = NeverMs;
        _songBlockActive = false;
        _songCutDeferredSong = -1;
        _songDeferralSpentMs = 0;
        _songGridAnchorMs = NeverMs;
        _songCutTargetMs = NeverMs;
        _lastWindowOpen = false;
        _combatFirstBeatMs = NeverMs;
        ClearBurst();
    }

    /// <summary>
    /// 每帧观察一次：歌换到轴首曲时重置周期锚点；时间轴的爆发窗按上升沿/下降沿重置窗头锚点。
    /// 幂等（同一帧重复调用没有副作用），因为两条车道都会走到它。
    /// </summary>
    public void Observe(in PlannerState state)
    {
        if (_observedAtMs == state.NowMs)
            return;

        _observedAtMs = state.NowMs;

        var song = BardMechanics.SongOf(in state);

        // 第一次看到在唱的歌 = 这一把的歌轴原点：从「当前这首已经唱了多久」反推周期起点，
        // 这样起手 plan 预铺的放浪神（或中途复活时先起唱的第二首）也能把网格对上。
        if (song != 0 && _songGridAnchorMs == NeverMs)
            _songGridAnchorMs = SongGridStartOf(in state, song);

        if (song != _lastSong)
        {
            _lastSong = song;

            // 歌真的换了 = 上一段搁置结束（顺利切出去与「等到自己放弃」都走这里）。
            _songBlockActive = false;

            // 新的一首重新拿到「让一次」的机会（让位的上界靠这一条复位撑住）。
            _songCutDeferredSong = -1;

            // 轴首曲起唱 = 新的一圈：周期锚点复位，**让位预算也复位**（上一圈的位移不带到下一圈）。
            if (_plan.SongAxis.Count > 0 && song == SongOfStep(0))
            {
                _songDeferralSpentMs = 0;

                // 网格按整圈推进。走排班自己切的路径已经在 `NoteSubmitted` 里推过（锚点 = 目标时刻，
                // 落地晚多少都不带进下一圈）；这里只补「歌不是排班切的」——起手 plan 与恢复控制器会直接切。
                if (_songGridAnchorMs != NeverMs && state.NowMs - _songGridAnchorMs >= SongCycleLengthMs)
                {
                    var cycles = (state.NowMs - _songGridAnchorMs) / SongCycleLengthMs;
                    _songGridAnchorMs += cycles * SongCycleLengthMs;
                }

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
    /// 窗尾 DoT 刷新项到期就交出（<see cref="SchedulePlan.WindowTailDot"/>）。与 <see cref="TryDue"/> 分开：
    /// 那里是 oGCD 排班（歌与窗头开关），这一件是 GCD，混进去会让 <c>BardScheduleArbiter.TryForce</c>
    /// 把一件 GCD 当成 oGCD 塞进织入点，所以它由 GCD 车道在候选域里单独找。
    /// 判据全是**当帧事实**：本圈有窗且仍在窗内、猛者剩余掉进窗尾宽度、目标身上任一条 DoT 的剩余进了机制门、
    /// 本圈还没交过。安全层的改判不受影响——它在裁剪之前算好，到这一发真的快断时会直接改判，本项排它之后。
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
        // 这一项买的是「快照锁进猛者那一档」，猛者不在时它没有任何意义。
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

        // 切到轴首曲 = 一个整圈结束：锚点推进到**目标时刻**而不是落地时刻，晚到多少都不进下一圈。
        if (_songCutTargetMs != NeverMs
            && _plan.SongAxis.Count > 0
            && step.ActionId == _plan.SongAxis[0].ActionId)
        {
            _songGridAnchorMs = _songCutTargetMs;
            _songCutTargetMs = NeverMs;
        }
    }

    /// <summary>
    /// 这一件到期却不合法（复唱没转好、起手 plan 刚在同一拍交过）：搁置再试，期间让同一圈里后面的项照常排出去。
    /// 爆发项搁置 <see cref="BardPolicyParameters.BurstStepSkipGraceMs"/>：搁置而不是跳过，因为跳过会整圈丢掉
    /// 这一件（每圈少两件开关），而「复唱还差两秒」只是晚一点交。歌搁置
    /// <see cref="BardPolicyParameters.SongCutRetryMs"/>：它买的是同一个切点「等到复唱就绪」，不是「这一件先跳过」，
    /// 所以两个数分开；歌轴被按住时挡掉的是整条歌轴，一次几百毫秒的错过会被放大成相位错位。
    /// `0` 等于取消这条搁置（每帧重问），而每帧重问会把读数刷成帧数，搁置段数越过地板，判据就失去意义。
    /// </summary>
    public void NoteSkipped(in ScheduledStep step, in PlannerState state, long retryAfterMs = 0)
    {
        var index = IndexOfStep(step.ActionId);
        if (index < 0)
        {
            // 一段只记一次：重试是同一段里的重复询问，不是又错过了一刀。
            // 这里**不能**按「复唱还差多久」豁免计数：`songLapse == 0` 只说明歌没断档，而搁置是另一件事。
            if (!_songBlockActive)
            {
                _songBlockActive = true;
                _songBlockCount++;
            }

            _songBlockedUntilMs = state.NowMs + _parameters.SongCutRetryMs;
            return;
        }

        // 每被搁置一次记一次（含 grace 内的重试）：这是跨版本可比的尺子，别换成「每圈错过几件」。
        _burstStepSkipCount++;

        _burstBlockedUntil[index] = state.NowMs + BurstRetryMs(retryAfterMs);
        if (TraceBurstBlockEnabled)
        {
            Console.Error.WriteLine(
                "[burst-block] now=" + state.NowMs.ToString(CultureInfo.InvariantCulture)
                + " index=" + index.ToString(CultureInfo.InvariantCulture)
                + " until=" + _burstBlockedUntil[index].ToString(CultureInfo.InvariantCulture)
                + " retry=" + retryAfterMs.ToString(CultureInfo.InvariantCulture));
        }
    }

    // 搁置多久再看：调用方能算出「复唱还差多久」时按那个数走（夹在一个**织入格**与整段搁置之间），算不出就用整段。
    // 下界是织入格（600 毫秒）而不是整个 GCD 槽：差 120 毫秒的复唱必须能在同一 GCD 的第二格补上，
    // 夹到 2 000 毫秒等于把窗头的一件推到下一个 GCD（本场实测：战斗之声被推到返场余音之后）。
    // 上界：复唱差 5 秒以上时整段仍更便宜。
    private long BurstRetryMs(long retryAfterMs)
    {
        var grace = _parameters.BurstStepSkipGraceMs;
        if (retryAfterMs <= 0)
            return grace;

        return Math.Clamp(retryAfterMs, WeaveLockBudgetMs, grace);
    }

    /// <summary>
    /// 这一首的切歌是不是已经为「先兑现诗心」让过一次（每首歌最多一次）。让位的**上界**由这里撑住：标记按「歌」存，
    /// <see cref="Observe"/> 看到歌真的换了就复位，所以同一首歌第二次到点必须照常切，歌轴最多被推后一个织入槽——
    /// 否则「每次都先打一发 PP」会把切歌无限往后推，直到歌自己断档。
    /// </summary>
    /// <param name="state">当帧规划状态（读当前在唱的那首）。</param>
    public bool SongCutDeferred(in PlannerState state) =>
        _songCutDeferredSong >= 0 && _songCutDeferredSong == BardMechanics.SongOf(in state);

    /// <summary>
    /// 这一刀还让得起吗：本圈已花的让位预算 + 这一次的代价 ≤ 表给的歌轴余量。`SongCutDeferred` 只保证
    /// 「一首歌一圈让一次」，那是**次数**上界；这条是**毫秒**上界，两者缺一不可：出厂余量 1 500、一刀 600，
    /// 三首各让一次就是 1 800，第三次必须被拒，否则切点会被推到复唱就绪之前
    /// （`no charge left in the recast group` 又回来了）。余量 0 的表一律不让——没有余量就没有位移空间。
    /// </summary>
    /// <param name="costMs">这一次让位的代价（毫秒；生产恒为 <see cref="SongCutDeferCostMs"/>）。</param>
    public bool CanDeferSongCut(long costMs) => _songDeferralSpentMs + costMs <= SongCycleSlackMs;

    /// <summary>
    /// 记一笔「这一首的切歌让了一格给诗心」。只记状态，不记搁置也不加计数：让位不是「跳过这一刀」，
    /// 下一次到点照常切（见 <see cref="SongCutDeferred"/> 的上界），但它要**吃掉预算**（见 <see cref="CanDeferSongCut"/>）。
    /// </summary>
    /// <param name="state">当帧规划状态（记当前在唱的那首）。</param>
    public void NoteSongCutDeferred(in PlannerState state)
    {
        _songCutDeferredSong = BardMechanics.SongOf(in state);
        _songDeferralSpentMs += SongCutDeferCostMs;
    }

    /// <summary>
    /// 排班覆盖时，换歌**只能由排班强制交出**：正在唱轴上的歌时，候选域里的一切换歌动作都剔掉。
    /// 这就是把「什么时候切」从逐拍估值里拿走的那一刀：<see cref="Valuation.BardSongValue.Delta"/> 只比
    /// 「旧歌剩余几跳 vs 新歌满几跳」，那个差值恒为正，于是没有这张表时它会在 3 秒内把三首全按掉，然后 80 秒无歌。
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
        var spec = BardKernelActionTable.Find((int)BardActions.Of(catalog).CanonicalId);
        return spec is not null && BardSongCycle.TryTargetSong(in spec, out _);
    }

    /// <summary>
    /// 排班覆盖中吗（**状态级**判据，与「是哪一件换歌动作」无关）：轴非空，且此刻正在唱轴上的歌。
    /// 拆出来之后，<see cref="BlocksSongSwitch(BardSong, BardAction)"/> 仍是逐动作版本的唯一实现，
    /// 状态级判据只此一处。
    /// </summary>
    /// <param name="song">此刻正在唱的歌。</param>
    public bool BlocksSongSwitches(BardSong song) =>
        _plan.SongAxis.Count > 0 && IndexOf((int)song) >= 0;

    /// <summary>
    /// 排班覆盖时被剔出候选域的换歌动作（写进 <paramref name="destination"/>，返回条数）。
    /// 逐条走 <see cref="BlocksSongSwitch(BardSong, BardAction)"/>，所以「哪些动作算换歌」这个知识仍然只有一处
    /// （<c>BardSongCycle.TryTargetSong</c> 认定歌动作）。顺序即目录顺序。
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
    /// 绝峰箭暂缓时被剔出候选域的动作（0 或 1 条）。判据是**两条时间事实**：猛者还开着且剩余不少于门槛
    /// （窗还没关，等一下更划算），或者猛者冷却短于门槛（下一发绝峰箭的爆裂箭正好能压进新窗）；两条都不成立
    /// 就立刻兑现——这条规则只描述「什么时候值得等」，不描述「该打什么」，所以落在排班面而不是价格里。
    /// 窗头当拍织不进去时，等待会把兑现点推过可用尾部：排班项可以为这种情况给出更窄的备用门槛，逐项回落。
    /// </summary>
    /// <param name="ragingRemainingMs">猛者剩余毫秒；0 = 没开。</param>
    /// <param name="ragingCooldownMs">猛者冷却剩余毫秒；0 = 已就绪。</param>
    /// <param name="destination">写入目标；长度不足时只写前若干条。</param>
    /// <returns>写入的条数（不暂缓时为 0）。</returns>
    public int CollectHeldApex(long ragingRemainingMs, long ragingCooldownMs, Span<BardAction> destination)
    {
        if (_plan.ApexHold is not { } rule || destination.IsEmpty)
            return 0;

        // 窗头当拍织不进去时，宽出来的暂缓会把兑现点推过可用尾部：有备用门槛就用备用门槛（逐项回落）。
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
    /// 窗头还没交齐时被剔出候选域的动作（0 ~ <see cref="SchedulePlan.BurstHeadHold"/> 条）。判据只有一条
    /// **排班事实**：这一圈有窗（锚点非空）且窗头还有没交出的件。窗头四件分拍落地，在它们交齐之前把 DoT 续期
    /// 那一发打出去，快照会记成没吃到团辅的基准；扣到交齐再续才对。所以这条规则描述的是「什么时候值得等」，
    /// 与 <see cref="CollectHeldApex"/> 同一性质，落在排班面。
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

    // 歌分支：网格目标过了就交出下一首（环形）。目标 = 圈锚点 + 这一首在本圈的偏移；圈锚点按**整圈**推进，
    // 所以织入格晚到的几百毫秒只让上一首短一点，不会带到下一圈（按剩余量切的旧写法每圈累计 +1.2 秒，
    // 几圈之后放浪神就落到猛者之后了）。
    private bool TryDueSong(in PlannerState state, out ScheduledStep step)
    {
        step = default;
        if (_plan.SongAxis.Count == 0 || _songGridAnchorMs == NeverMs)
            return false;

        var index = IndexOf(BardMechanics.SongOf(in state));
        if (index < 0)
            return false;

        if (state.NowMs < _songBlockedUntilMs)
            return false;

        var nextIndex = (index + 1) % _plan.SongAxis.Count;
        var gridTargetMs = _songGridAnchorMs
            + (nextIndex == 0 ? SongCycleLengthMs : OffsetOfSong(nextIndex));

        // 提前量只用来抵消宿主的一次提交延迟（旧写法的 `SongCutWeaveLeadMs`）：它让这一刀落在网格目标**之前**
        // 一个织入余量，而锚点推进的始终是**未平移**的网格目标，所以逐圈不会积累成相位漂移。
        if (state.NowMs + _parameters.SongCutWeaveLeadMs < gridTargetMs)
            return false;

        var next = _plan.SongAxis[nextIndex];

        // 复唱没就绪：静默等下一帧，**不搁置、不计数**。下一首的充能正好落在目标时刻（它自己 120 秒前那一刀
        // + 120 秒），而那一刀可能晚到过一格，所以「目标已过、充能还差几百毫秒」是常态；照旧搁置
        // `SongCutRetryMs` 会把这一刀推到下一个 GCD，相位就是从这种地方开始偏的。
        if (!HasCharge(in state, next.ActionId))
            return false;

        // 已经晚了半圈以上（被搁置、断档、复活）：把网格重新钉到这一刀上，否则接下来会连切两首。
        if (state.NowMs - gridTargetMs > SongGridResyncMs)
            gridTargetMs = state.NowMs;

        step = new ScheduledStep(next.ActionId);
        _songCutTargetMs = gridTargetMs;
        return true;
    }

    // 一圈的总长（毫秒）：一首的时长 = 自然时长 − 提前量；余量为 0 时正好 120 000。
    private long SongCycleLengthMs
    {
        get
        {
            var total = 0L;
            foreach (var entry in _plan.SongAxis)
                total += BardSongCycle.SongDurationMs - entry.CutLeadMs;

            return total > 0 ? total : BardSongCycle.CycleMs;
        }
    }

    // 轴上第 index 首起唱时，本圈已经过了多久（毫秒）。
    private long OffsetOfSong(int index)
    {
        var offset = 0L;
        for (var i = 0; i < index && i < _plan.SongAxis.Count; i++)
            offset += BardSongCycle.SongDurationMs - _plan.SongAxis[i].CutLeadMs;

        return offset;
    }

    // 从「当前这首已经唱了多久」反推圈锚点（起手预铺、中途复活都靠它把网格对上）。
    private long SongGridStartOf(in PlannerState state, int song)
    {
        var index = Math.Max(0, IndexOf(song));
        var elapsed = 0L;
        if (state.TryGetGauge(PlanGaugeField.SongRemainingMs, out var remaining) && remaining > 0)
            elapsed = Math.Clamp(BardSongCycle.SongDurationMs - remaining, 0, BardSongCycle.SongDurationMs);

        return state.NowMs - elapsed - OffsetOfSong(index);
    }

    // 这一发在自己的复唱组里还有充能吗。查不到动作或查不到组就当「有」：调度器不猜职业表。
    private static bool HasCharge(in PlannerState state, uint actionId)
    {
        if (BardKernelActionTable.Find((int)actionId) is not { } spec)
            return true;

        var group = state.IndexOfRecastGroup(BardKernelActionTable.GroupKeyOf(spec));
        return group < 0 || state.RecastGroups[group].Charges > 0;
    }

    // 爆发分支：窗头之后第 GcdOffset 个 GCD 的第 WeaveSlot 格到了、本圈还没交过、也没被搁置，就交出这一件。
    // 窗内动作是一个**集合**（攻略对这几件的先后无所谓），所以这里不排游标：每一件各看各的到期时刻。
    // 唯一的例外是「光辉不能抢在猛者之前」——它的后续 GCD（返场余音）要落进猛者窗口。
    private bool TryDueBurst(in PlannerState state, out ScheduledStep step)
    {
        step = default;
        if (_burstAnchorMs == NeverMs || _burstFired.Length == 0)
            return false;

        if (state.BurstWindowKnown && !state.InBurstWindow)
            return false;

        // 表序仍是第一判据（同偏移的两件按列表下标先猛者后战斗之声），只在**同一个 GCD 内**把到期更早的织入格
        // 提到前面：`WeaveSlot` 1 的那件必须等槽位到（DueAt 已含 600 ms），而 0 的那件若被搁置/被保序 gate 挡住，
        // 1 的也不会抢在它前面交。
        var chosen = -1;
        for (var index = 0; index < _plan.BurstHead.Count; index++)
        {
            if (_burstFired[index] || state.NowMs < _burstBlockedUntil[index])
                continue;

            var item = _plan.BurstHead[index];
            if (state.NowMs < DueAt(item))
                continue;

            // 复唱没就绪的件**不让位**：`DueAt` 只是「排班说该在这一格」，差 120 毫秒也是差。让它先占住这一格
            // 再被拒，同一格里后面的那一件（战斗之声 / 光辉）就会被整段搁置，窗头直接滑到下一个 GCD。
            // 这里静默跳过它，后面那件照常交出，它自己在同一 GCD 的第二格补上——顺序不变，只少丢一格。
            if (!HasCharge(in state, item.ActionId))
                continue;

            // 本圈保序：猛者（101）还没交出时，光辉（25785）到期也不交出，否则光辉先落地、它的返场余音会早猛者
            // 0.6 秒，整发 700 掉出窗。只在时间轴声明了窗时生效：无轴场的锚点是歌轴周期起点，窗头常常开在猛者
            // 复唱之前，这时保序会把光辉压到十几秒后，反而丢自己的窗。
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

    // 同一 GCD 内按织入格定先后：有效 GCD 索引不同就保持表序（那是「哪一拍」的问题），相同才比 WeaveSlot。
    // 两件的有效索引都含本圈整体退让，所以退让之后仍然只比同一拍。
    private bool IsEarlierWeaveSlot(in BurstHeadStep candidate, in BurstHeadStep incumbent) =>
        EffectiveOffsetOf(candidate) == EffectiveOffsetOf(incumbent)
        && candidate.WeaveSlot < incumbent.WeaveSlot;

    // 本圈保序：猛者还没交出时，光辉不抢先。这里只保这一条链，不推广成「所有后档位等前档位」：
    // 同一份 KPI 下宽口径还会把纷乱箭一并推迟两秒多，整场少掉可观伤害。
    private bool IsRadiantFinaleGatedByRagingStrikes(uint actionId)
    {
        if (actionId != BardActions.Of(BardAction.RadiantFinale).CanonicalId)
            return false;

        var ragingIndex = IndexOfStep(BardActions.Of(BardAction.RagingStrikes).CanonicalId);
        return ragingIndex >= 0 && !_burstFired[ragingIndex];
    }

    // 到期时刻 = 窗头 + (排班偏移 + 本圈整体退让) 个 GCD 槽 + (该 GCD 内的织入格 × 织入预算)。
    // 退让只在「有时间轴窗、且窗头当拍容量报零」时发生；无时间轴与读不到容量的路径照排班原偏移走。
    // 备用槽位写的是**退让前**的槽位：与退让叠加后仍落在同一拍，不会像 +2 槽那样被再推成 +3 槽而溢出窗尾。
    // 织入格相对**这个 GCD 的起点**算：槽位 0 就是起点那一刻，槽位 1 = 再等一发动画锁（`WeaveLockBudgetMs` = 600 ms）。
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

    // 轴上一项对应哪首歌。表里存的是**动作 id**，而量谱的 `ActiveSong` 是 `BardSong` 枚举（1..3）——
    // 两者的对应关系由事实表给出，不在这里另写一张表。
    private int SongOfStep(int index)
    {
        var spec = BardKernelActionTable.Find((int)_plan.SongAxis[index].ActionId);
        return spec is not null && BardSongCycle.TryTargetSong(in spec, out var song) ? (int)song : 0;
    }

    private void RestartBurst(in PlannerState state) => RestartBurstAt(in state, BurstAnchorFor(in state));

    /// <summary>
    /// 这一圈窗头锚在哪一拍。**时间轴优先**：声明了爆发窗就用窗头当拍（上升沿那一刻的 `state.NowMs`）。
    /// 没有时间轴时锚在「开打第一拍 + (N-1) 个 GCD 槽」——第 N-1 拍是猛者的落地拍——再按 120 秒周期
    /// **从第一拍起算**：歌轴一圈实际是 120.9 秒，跟着切歌帧走的话每圈起点都会偏，第三圈的四件团辅
    /// 就会离队友窗越来越远。
    /// </summary>
    private long BurstAnchorFor(in PlannerState state)
    {
        if (state.BurstWindowKnown || _combatFirstBeatMs == NeverMs)
            return state.NowMs;

        var leadMs = Math.Max(0, PartyWindowStartMs - GeneratedFacts.GcdSlotMs);

        // 周期号**四舍五入**，不整除截断：歌轴固定在 120 秒网格上之后，放浪神比第一拍早约一个半秒起唱，
        // 截断会把这一圈算成上一圈，`RestartBurst` 于是退回上一个窗头、四件立刻全部到期。
        var cycles = Math.Max(
            0,
            (long)Math.Round(
                (double)(state.NowMs - _combatFirstBeatMs) / PartyBuffCycleMs,
                MidpointRounding.AwayFromZero));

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
    // 口径与 `BardExpectedGain.MaxDotRemaining` 相同：只认「在场且到期时刻已知」的格子。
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
    /// 排班把首件压在**窗头当拍**、而窗头那一刻**织不进去**时必须整体退一个 GCD 槽。两个条件各是一条事实：
    /// ① 排班把首件放在窗头当拍（<c>BurstHead[0].GcdOffset == 0</c>，表按偏移升序）——只有这种排班才声称
    /// 「第一件就在窗头落地」，首件本来就在 +1 及以后的排班再往后推只会白丢覆盖；
    /// ② 窗头这一拍织不进去：先得有窗（无时间轴时锚点只是歌轴周期的起点，不是窗头），再看宿主的织入容量读数
    /// **报出了零**。窗头落在 GCD 尾部时（该 GCD 只剩半秒）压在窗头的那一件根本交不出去，前移一槽并不改变
    /// 首件相对窗头的滞后，反而把整块 20 000 ms 的 buff 窗一起提前、窗尾覆盖不到；窗头落在第一个织入点上
    /// （还织得进去）时不触发这条规则。读不到容量（时间轴缺席、夹具、离线标签）按「不拦」处理：那正是
    /// <see cref="PlannerState.WeaveCapacityKnown"/> 的既有极性（没有读数 ≠ 一格都没有），
    /// 排班照原样执行，不因为一个缺失的读数把整组动作换到另一个偏移上。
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
