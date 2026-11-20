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
/// 爆发窗的锚点有两处来源，**时间轴优先**：时间轴声明了 `Allowed` 窗时锚点取窗头
/// （<see cref="PlannerState.InBurstWindow"/> 的上升沿），没有时间轴时退回歌轴周期起点。
/// 于是"这一场几点开爆发"永远来自外部数据，包自己不带固定相位。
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

    // 切歌被复唱按住时的搁置截止时刻：期间让爆发窗头先排，不被一首还没转好的歌挡住。
    private long _songBlockedUntilMs = NeverMs;

    // 爆发窗头的锚点与每一件"这一圈交出没有 / 什么时候可以再试"。`NeverMs` = 当前没有可排的窗。
    private long _burstAnchorMs = NeverMs;
    private bool[] _burstFired = [];
    private long[] _burstBlockedUntil = [];

    // 窗头四件的整体偏移（GCD 槽数）：0 = 排班原样（首件压在窗头当拍），1 = 整体退一个槽。
    // 只在"排班把首件放在窗头当拍、而窗头那一刻织不进去"时取 1，见 `HeadAnchoredBurstIsUnweavable`。
    private int _burstHeadDefer;

    // 时间轴窗内的上一帧状态，用来识别上升沿/下降沿。
    private bool _lastWindowOpen;

    /// <summary>装一张排班表与一份标量。</summary>
    public BardScheduler(SchedulePlan plan, BardPolicyParameters parameters)
    {
        _plan = plan ?? SchedulePlan.Empty;
        _parameters = parameters ?? BardPolicyParameters.Default;
        AllocateBurst();
    }

    /// <summary>歌轴上的曲数（诊断：0 = 歌仍由收益排序决定）。</summary>
    public int SongAxisCount => _plan.SongAxis.Count;

    /// <summary>当前排班表（诊断与测试读；生产只经构造函数与 <see cref="Replace"/> 改）。</summary>
    public SchedulePlan Plan => _plan;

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

    /// <summary>清空跨帧状态（换场/重开）。</summary>
    public void Reset()
    {
        _observedAtMs = NeverMs;
        _lastSong = -1;
        _cycleAnchorMs = NeverMs;
        _songBlockedUntilMs = NeverMs;
        _lastWindowOpen = false;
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

            // 轴首曲起唱 = 新的一圈。没有时间轴时，爆发窗头也跟着这一圈走。
            if (_plan.SongAxis.Count > 0 && song == SongOfStep(0))
            {
                _cycleAnchorMs = now;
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

    /// <summary>这一件交出成功（调用方已确认落地）。</summary>
    public void NoteSubmitted(in ScheduledStep step)
    {
        var index = IndexOfStep(step.ActionId);
        if (index >= 0)
            _burstFired[index] = true;
    }

    /// <summary>
    /// 这一件到期却不合法（复唱没转好、起手 plan 刚在同一拍交过）：搁置
    /// <see cref="BardPolicyParameters.BurstStepSkipGraceMs"/> 再试，期间让同一圈里后面的项照常排出去。
    ///
    /// 搁置而不是跳过：跳过会整圈丢掉这一件（实测每圈少两件开关），而"复唱还差两秒"只是晚一点交。
    /// </summary>
    public void NoteSkipped(in ScheduledStep step, in PlannerState state)
    {
        var index = IndexOfStep(step.ActionId);
        if (index < 0)
        {
            _songBlockedUntilMs = state.NowMs + _parameters.BurstStepSkipGraceMs;
            return;
        }

        _burstBlockedUntil[index] = state.NowMs + _parameters.BurstStepSkipGraceMs;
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
        step = new ScheduledStep(next.ActionId);
        return true;
    }

    // 爆发分支：窗头之后第 GcdOffset 个 GCD 到了、本圈还没交过、也没被搁置，就交出这一件。
    // 窗内动作是一个**集合**（攻略对这几件的先后无所谓），所以这里不排游标：每一件各看各的到期时刻。
    // 唯一的例外是"光辉不能抢在猛者之前"——它的后续 GCD（返场余音）要落进猛者窗口，见下。
    private bool TryDueBurst(in PlannerState state, out ScheduledStep step)
    {
        step = default;
        if (_burstAnchorMs == NeverMs || _burstFired.Length == 0)
            return false;

        if (state.BurstWindowKnown && !state.InBurstWindow)
            return false;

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

            step = new ScheduledStep(item.ActionId);
            return true;
        }

        return false;
    }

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

    // 到期时刻 = 窗头 + (排班偏移 + 本圈整体退让) 个 GCD 槽。退让只在"有时间轴窗、且窗头当拍
    // 容量报零"时发生；无时间轴与读不到容量的路径照排班原偏移走。
    // 窗头当拍织不进去时，排班项可以给出一个**退让前**的备用槽位：它与退让叠加后落在同一拍，
    // 不会像 +2 槽那样被再推成 +3 槽而溢出窗尾。
    private long DueAt(in BurstHeadStep item) =>
        _burstAnchorMs + ((OffsetOf(item) + _burstHeadDefer) * GeneratedFacts.GcdSlotMs);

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

    private void RestartBurst(in PlannerState state)
    {
        _burstAnchorMs = state.NowMs;
        _burstHeadDefer = HeadAnchoredBurstIsUnweavable(in state) ? 1 : 0;
        Array.Clear(_burstFired);
        Array.Clear(_burstBlockedUntil);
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
