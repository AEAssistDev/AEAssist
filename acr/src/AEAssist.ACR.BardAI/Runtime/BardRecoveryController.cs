using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 死亡 / 复活恢复状态机：识别 `IsDead` 的两条边沿，死前按最后一帧分类爆发相位并记 <see cref="BardDeathSnapshot"/>；
/// 复活后按歌复唱网格选第一首（让放浪神落在团辅窗网格上）、量恢复用了几个 GCD、对齐成立时给出重锚点；
/// 并给执行侧两条硬门：刚开完爆发就死的补交门，以及复活初期"还剩得住的 DoT 不重上"。
/// 它是 rotation 生命期的跨帧对象，由 <see cref="BardPolicy"/> 每帧驱动。**不持有策略**：只收调用方传进来的
/// 帧事实与开关，所有赋值、比较与短路顺序只依赖这几样入参。
/// </summary>
public sealed class BardRecoveryController
{
    // 与 `BardPolicy.NeverMs` 同一个哨兵：`long.MinValue` = "从未发生"。
    private const long NeverMs = long.MinValue;

    // 终章判据没量到层数（这次恢复里 RF 没亮过）。
    private const int NoCoda = -1;

    // ── 死亡/复活（rotation 生命期） ─────────────────────────────────────────────
    // 死亡不是"少打几秒"：自身 buff/歌/量谱全没、目标 DoT 还在、复唱照常走。这里只识别边沿、记死前快照、
    // 按死前相位恢复（清跨帧承诺由策略在边沿当帧做）。
    private bool _dead;
    private long _deathAtMs = NeverMs;
    private long _resurrectedAtMs = NeverMs;
    private int _deathCount;
    private int _resurrectionCount;
    private BardBurstPhase _burstPhaseAtDeath;
    private BardDeathSnapshot _deathSnapshot;

    // 死前最后一帧还活着的状态。死亡帧观测到的已是清空后的 buff/量谱，分类必须读上一帧；
    // 没有上一帧（一进场就死）时退回当前帧，那时所有事实本来就是空的。
    private BardState _lastLiveState;
    private bool _hasLastLiveState;

    // `BurstJustOpened` 的恢复门：死前刚把爆发交出去，复活后不许把没交的开关单独补开，保持到下一个 120 秒周期。
    private bool _holdBurstUntilNextWindow;
    private long _burstReleaseAtMs = NeverMs;

    // 恢复读数：复活到"歌在唱 + 焦点两条 DoT 都在"之间提交了几个 GCD（诊断，不进决策）。
    private bool _recoveryActive;
    private int _recoveryGcds;
    private long _recoveryCompletedAtMs = NeverMs;
    private long _dotGuardUntilMs = NeverMs;

    /// <summary>复活后 DoT 重上门关掉的时刻（`NeverMs` = 没在恢复），交给约束层转成合法性窗口。</summary>
    public long DotGuardUntilMs => _dotGuardUntilMs;

    // ── 歌复唱网格与重锚（复活那一帧算一次） ─────────────────────────────────────
    // 复活时按"让 WM 落在团辅窗网格上"挑第一首；它起唱之前，别的歌不在候选域里。
    private BardRecoverySongPlan _songPlan;
    private bool _songHoldActive;
    // 上一次看到的歌：只用来识别"WM 起唱"这一条边沿（歌从 None/别的歌换成 WM）。
    private BardSong _observedSong;
    private bool _awaitingWmStart;

    // 第一首允许起唱的最早 `ElapsedMs`（= 复活帧 + 摆位算出的推迟量）；`NeverMs` = 不推迟。
    private long _songStartElapsedMs = NeverMs;

    // 最近一帧的 `ElapsedMs`：候选域剔除要看"推迟到点没有"，而 `CollectRecoverySongSwitches`
    // 是门在帧外调的，拿不到当帧状态。
    private long _lastElapsedMs = NeverMs;

    // 被维持的那首还剩这么多就放开另外两首（一个 GCD 槽）：让下一首紧接在它的效果结束处起唱，接缝而不是空档。
    private const long KeepSongReleaseMs = BardRecoverySongPlan.AlignToleranceMs;

    // WM 起唱帧判出"这一窗值得对齐"之后，等解析器在 `Observe` 之后取走（一帧至多一件）。
    private bool _cycleAnchorPending;
    private long _cycleAnchorMs = NeverMs;

    // ── 补交判据（`BurstJustOpened` 的重算）与重叠读数 ────────────────────────────
    // 窗起点/终点都按时间轴时钟（与 `_burstReleaseAtMs` 同一时基）；窗长取支援窗长度——"本次补交能叠多久"
    // 问的就是这些开关还能盖住团辅窗多少。
    private long _burstWindowStartMs = NeverMs;
    private long _burstWindowEndMs = NeverMs;
    private long _burstOverlapMs;
    private int _burstOverlapMask;
    private long _prevRagingStrikesMs;
    private long _prevBattleVoiceMs;
    private long _prevRadiantFinaleMs;

    // 终章判据的跨帧状态：判过没有、当前是否还按着、按键到什么时候、历史上按过没有。
    // `_codaHoldActive` 是决策面的活值（裁剪跟着它放开）；`_codaHeldAtAnyPoint` 是读数用的闩。
    private bool _codaDecided;
    private bool _codaHoldActive;
    private bool _codaHeldAtAnyPoint;
    private long _codaHoldUntilMs = NeverMs;

    /// <summary>复活那一刻算出来的歌复唱网格摆位（含 WM 真落地后补填的对齐误差）。</summary>
    public BardRecoverySongPlan RecoverySongPlan => _songPlan;

    /// <summary>DoT 重上门用的"剩余多少以下才补"阈值（毫秒）；交给约束层当剩余判据。</summary>
    public long DotGuardRefreshBelowMs => DotRefreshRemainingMs;

    /// <summary>本次补交的几个开关实际与本窗重叠的秒数（诊断，不进决策与门）。</summary>
    public double BurstOverlapS => _burstOverlapMs / 1000d;

    // 恢复计数的去重：`RecordGcd` 会同时被决策与执行历史各喂一次，同一发的时间差不到 1.5 秒。
    private long _resurrectedAtElapsedMs = NeverMs;
    private long _recoveryLastGcdAtMs = NeverMs;

    // 复活后这段时间里 DoT 重上门的**判据启用范围**：只在前 10 秒里问"目标身上那条还剩多少"，
    // 足够盖住复活后的第一遍起手又不会拖成常态。窗内不是一律不重上：只剩 3 秒的那条照样补。
    private const long RecoveryDotGuardMs = 10_000;

    // DoT 重上判据：目标身上那条剩余 ≤ 3 秒（或已断）才补。3 秒 = 一个 GCD 槽 2.5 秒 + 一帧容差；
    // 剩余更多时补上去，新 DoT 会吞掉还没打完的伤害，而 3 秒以内补是纯赚。
    private const long DotRefreshRemainingMs = 3_000;
    private const long BurstCycleMs = 120_000;
    private const long JustOpenedWindowMs = 5_000;
    private const long BurstSoonMs = 10_000;
    // 恢复预算：不追求 30 秒内的极限读数，只要 120 秒内回到正常循环。
    private const long RecoveryBudgetMs = 120_000;

    // ── 公开诊断（诊断面与测试读） ─────────────────────────────────────────────────
    public bool IsDead => _dead;

    public int DeathCount => _deathCount;

    public int ResurrectionCount => _resurrectionCount;

    public long DeathAtMs => _deathAtMs;

    public long ResurrectedAtMs => _resurrectedAtMs;

    public BardBurstPhase BurstPhaseAtDeath => _burstPhaseAtDeath;

    /// <summary>最近一次死亡时记录的**死前**事实（歌/DoT/资源/爆发 buff）。</summary>
    public BardDeathSnapshot LastDeath => _deathSnapshot;

    /// <summary>`BurstJustOpened` 后是否仍在"等下一窗"的爆发门里。</summary>
    public bool BurstSwitchesHeld => _holdBurstUntilNextWindow;

    /// <summary>复活后到恢复完成之间提交的 GCD 数；`-1` = 还没恢复完成。</summary>
    public int RecoveryGcds => _recoveryCompletedAtMs == NeverMs ? -1 : _recoveryGcds;

    /// <summary>恢复完成（歌在唱或按循环推迟 + 存活焦点两条 DoT 都在）的时刻；`NeverMs` = 还没完成。</summary>
    public long RecoveryCompletedAtMs => _recoveryCompletedAtMs;

    /// <summary>恢复完成时歌是否按循环被推迟（死在军神后等爆发窗唱放浪神；诊断）。</summary>
    public bool RecoverySongDeferred { get; private set; }

    /// <summary>
    /// 终章判据读到的尾声层数（0..3）；`-1` = 这次恢复里 RF 一次都没亮过。记的是**判决那一帧**的层数
    /// （按住时是放开那一帧，立刻交时是 RF 第一次亮起那一帧），所以读作"这一发 RF 是按几层交的"。
    /// </summary>
    public int CodaAtRf { get; private set; } = NoCoda;

    /// <summary>
    /// 这一发 RF 真正落地时的尾声层数（0..3）；`-1` = 没量到。与 <see cref="CodaAtRf"/> 分开记：
    /// 判据在"RF 第一次可交"那一帧读层数，按住之后放开往往已是下一窗、层数也涨了。三档分布看这一列。
    /// </summary>
    public int CodaAtCast { get; private set; } = NoCoda;

    /// <summary>
    /// 这一发 RF 是否被终章判据按过（true = "不交"那一侧）。读数是**闩存**的：判据放开之后仍为真，
    /// 否则"按住过、到下一窗才交"这一格在 episode 结束时读成没按住。
    /// </summary>
    public bool CodaHeldAtRf => _codaHeldAtAnyPoint;

    /// <summary>清空全部跨帧状态（rotation 重建时调）。</summary>
    public void Reset()
    {
        _dead = false;
        _deathAtMs = NeverMs;
        _resurrectedAtMs = NeverMs;
        _deathCount = 0;
        _resurrectionCount = 0;
        _burstPhaseAtDeath = default;
        _deathSnapshot = default;
        _hasLastLiveState = false;
        _lastLiveState = default;
        _holdBurstUntilNextWindow = false;
        _burstReleaseAtMs = NeverMs;
        _recoveryActive = false;
        _recoveryGcds = 0;
        _recoveryCompletedAtMs = NeverMs;
        RecoverySongDeferred = false;
        _dotGuardUntilMs = NeverMs;
        _resurrectedAtElapsedMs = NeverMs;
        _recoveryLastGcdAtMs = NeverMs;
        CodaAtRf = NoCoda;
        CodaAtCast = NoCoda;
        _codaHoldActive = false;
        _codaHeldAtAnyPoint = false;
        _codaDecided = false;
        _codaHoldUntilMs = NeverMs;
        ResetSongPlan();
        _burstWindowStartMs = NeverMs;
        _burstWindowEndMs = NeverMs;
        ResetBurstOverlap();
    }

    /// <summary>
    /// 每帧推进死亡 / 复活状态机，返回本帧是否出现边沿。**边沿当帧的策略侧清理（开窗计划 / 搜索缓存 /
    /// 周期承诺 / 窗起点）由调用方负责**；`burstWindowStartMs` 是策略的窗起点（`ElapsedMs` 时钟），这里只读。
    /// </summary>
    public BardRecoveryEdge UpdateDeathState(
        in BardState state,
        BardObservation observation,
        BardControl control,
        BardSongPlan songPlan,
        long timelineNowMs,
        long? burstWindowStartMs)
    {
        var edge = BardRecoveryEdge.None;
        _lastElapsedMs = state.ElapsedMs;
        if (state.IsDead && !_dead)
        {
            EnterDeath(in state, observation, timelineNowMs, burstWindowStartMs);
            edge = BardRecoveryEdge.Died;
        }
        else if (!state.IsDead && _dead)
        {
            EnterResurrection(in state, observation, timelineNowMs);
            edge = BardRecoveryEdge.Resurrected;
        }

        if (_dead)
            return edge;

        // `BurstJustOpened` 的门保持到下一个 120 秒周期；要不要保持、保持到哪，由复活那一帧按
        // "本次能叠多久 vs 会漂多久"重算（见 `ShouldHoldBurstSwitches`）。
        if (_holdBurstUntilNextWindow && timelineNowMs >= _burstReleaseAtMs)
            _holdBurstUntilNextWindow = false;

        TrackSongGrid(in state, observation);
        TrackBurstOverlap(in state);
        TrackCoda(in state, observation);
        UpdateRecovery(in state, observation, control, songPlan, timelineNowMs);
        return edge;
    }

    public void RecordLiveState(in BardState state)
    {
        _lastLiveState = state;
        _hasLastLiveState = true;
    }

    /// <summary>
    /// 提交一发 GCD 时的恢复计数（决策与执行历史各喂一次同一发，按 GCD 周期去重）；只记复活边之后、
    /// 恢复完成之前的 GCD。
    /// </summary>
    public void NoteRecoveryGcd(long elapsedMs)
    {
        if (!_recoveryActive
            || elapsedMs < _resurrectedAtElapsedMs
            || (_recoveryLastGcdAtMs != NeverMs && elapsedMs - _recoveryLastGcdAtMs < 1_500))
        {
            return;
        }

        _recoveryGcds++;
        _recoveryLastGcdAtMs = elapsedMs;
    }

    private void EnterDeath(
        in BardState state,
        BardObservation observation,
        long timelineNowMs,
        long? burstWindowStartMs)
    {
        // 死亡帧的 buff/量谱已被清空，分类必须读上一帧；没有上一帧（一进场就死）时按"爆发未交"处理。
        var live = _hasLastLiveState ? _lastLiveState : state;
        var phase = ClassifyBurstPhase(in live, observation, burstWindowStartMs);
        var deathAtMs = timelineNowMs;
        // 补交判据比的是"这窗外还能叠多久 vs 已经漂了多久"。窗起点取**时间轴声明的**那一窗：策略记的自 buff
        // 边沿会被歌网格推迟（声明窗 122.2 秒、边沿到 129.1 秒），拿它当起点会把"窗已开 15 秒"读成"刚开 8 秒"，
        // 补交/保持的判断随之翻转。没有时间轴、或声明窗不包含死亡时刻时退回自 buff 边沿。
        long? windowStartMs;
        if (DeclaredBurstWindowStartMs(observation, deathAtMs) is { } declaredStartMs)
        {
            windowStartMs = declaredStartMs;
        }
        else
        {
            // 窗起点记的是 `ElapsedMs` 时钟；释放门用时间轴时钟，按**死亡当帧**离窗起点多久换算。
            var windowAgeMs = burstWindowStartMs is { } windowStartAt
                ? Math.Max(0, state.ElapsedMs - windowStartAt)
                : 0;
            windowStartMs = burstWindowStartMs is null ? (long?)null : deathAtMs - windowAgeMs;
        }
        _dead = true;
        _deathCount++;
        _deathAtMs = deathAtMs;
        _burstPhaseAtDeath = phase;
        _deathSnapshot = new BardDeathSnapshot(
            deathAtMs,
            phase,
            windowStartMs,
            live.Song,
            live.SongRemainingMs,
            live.CausticRemainingMs,
            live.StormRemainingMs,
            live.SoulVoice,
            live.Repertoire,
            live.CodaCount,
            live.RagingRemainingMs,
            live.BattleVoiceRemainingMs,
            live.RadiantFinaleRemainingMs);

        _holdBurstUntilNextWindow = phase == BardBurstPhase.BurstJustOpened;
        _burstReleaseAtMs = (windowStartMs ?? deathAtMs) + BurstCycleMs;
        // 补交判据要的那一段窗：起点是声明窗起点（没有声明才是自 buff 边沿），终点按支援窗长度推
        // （复活帧用它算"还剩多少能叠"）。窗起点未知时留 `NeverMs`，判据退化成"只看下一窗还有多远"。
        _burstWindowStartMs = windowStartMs ?? NeverMs;
        // 补交判据要的那一段窗：起点是声明窗起点（没有声明才是自 buff 边沿），终点按支援窗长度推。
        // 窗起点未知时留 `NeverMs`，判据退化成"只看下一窗还有多远"。
        _burstWindowEndMs = windowStartMs is { } startAt ? startAt + BardObservation.PartyBuffDurationMs : NeverMs;

        // 死前的计划/门/搜索全部作废：复活后重新按当时的帧决策。
        _recoveryActive = false;
        _recoveryGcds = 0;
        _recoveryCompletedAtMs = NeverMs;
        RecoverySongDeferred = false;
        _dotGuardUntilMs = NeverMs;
        _resurrectedAtElapsedMs = NeverMs;
        _recoveryLastGcdAtMs = NeverMs;
        _lastElapsedMs = NeverMs;
        _songStartElapsedMs = NeverMs;
        CodaAtRf = NoCoda;
        CodaAtCast = NoCoda;
        _codaHoldActive = false;
        _codaHeldAtAnyPoint = false;
        _codaDecided = false;
        _codaHoldUntilMs = NeverMs;
        // 死亡把自身 buff 全清掉，所以"复活后第一次亮起"一定是补交；上一份读数按 0 起算。
        ResetBurstOverlap();
        ResetSongPlan();
    }

    private void EnterResurrection(in BardState state, BardObservation observation, long timelineNowMs)
    {
        _dead = false;
        _resurrectionCount++;
        _resurrectedAtMs = timelineNowMs;
        _recoveryActive = true;
        _recoveryGcds = 0;
        _recoveryCompletedAtMs = NeverMs;
        RecoverySongDeferred = false;
        _dotGuardUntilMs = _resurrectedAtMs + RecoveryDotGuardMs;
        _resurrectedAtElapsedMs = state.ElapsedMs;
        _recoveryLastGcdAtMs = NeverMs;

        // 歌复唱网格：复活这一帧算一次摆位（先唱哪首、WM 该落在哪）。合法集为空时计划里
        // `NoLegalSong` 为真，`TrackSongGrid` 每帧重算到有歌就绪为止。
        _songPlan = SolveSongPlan(in state, observation);
        _observedSong = state.Song;
        // 歌复唱网格：复活这一帧算一次摆位（先唱哪首、WM 该落在哪）。合法集为空时 `NoLegalSong` 为真，
        // `TrackSongGrid` 每帧重算到有歌就绪为止。
        _awaitingWmStart = _songPlan.HasPlan;
        // 摆位要求"维持正在响的那首"时，另外两首同样要按住——否则解析器下一个 GCD 就会把它切掉
        //（21 秒空档就是这么来的）。放开时机见 `TrackSongGrid`。
        _songHoldActive = _songPlan.HasPlan && !_songPlan.NoLegalSong;
        // 摆位可能要求第一首晚点起唱（推迟到自然结束正好接上下一首）：在推迟到点之前，三首都不许唱，
        // 否则"抢跑"的那一首会把被迫的空档留回循环中间。
        _songStartElapsedMs = _songPlan.StartDelayMs > 0
        // 摆位可能要求第一首晚点起唱（推迟到自然结束正好接上下一首）：推迟到点之前三首都不许唱，
        // 否则"抢跑"的那一首会把被迫的空档留回循环中间。
            ? _resurrectedAtElapsedMs + _songPlan.StartDelayMs
            : NeverMs;
        // 终章判据：复活这一帧重新起算（上一轮的死前读数作废）。
        CodaAtRf = NoCoda;
        CodaAtCast = NoCoda;
        _codaHoldActive = false;
        _codaHeldAtAnyPoint = false;
        _codaDecided = false;
        _codaHoldUntilMs = NeverMs;

        // 补交判据：死亡期间交不出任何东西，所以"现在"只能是复活帧。
        _holdBurstUntilNextWindow = ShouldHoldBurstSwitches(timelineNowMs);
    }

    // 歌复唱网格：判据与算术都在 `BardRecoverySongGrid`（纯函数，可脱离帧单独验证），这里只喂三个复唱视图。
    private static BardRecoverySongPlan SolveSongPlan(in BardState state, BardObservation observation) =>
        BardRecoverySongGrid.Solve(
            state.NowMs,
            state.NextPartyBuffMs,
            observation.View(BardAction.WanderersMinuet),
            observation.View(BardAction.MagesBallad),
            observation.View(BardAction.ArmysPaeon),
            state.Song,
            state.SongRemainingMs);

    // 每帧推进网格摆位：合法集为空的那段每帧重算、第一首生效当帧解除剔除、WM 起唱帧量对齐误差并决定要不要重锚。
    private void TrackSongGrid(in BardState state, BardObservation observation)
    {
        if (!_songPlan.HasPlan)
            return;

        if (_songPlan.NoLegalSong)
        {
            // 已经唱上了就不要再覆盖读数（摆位记录的是"这次恢复怎么摆的"）。
            if (state.Song != BardSong.None)
                return;
            _songPlan = SolveSongPlan(in state, observation);
            if (_songPlan.NoLegalSong)
                return;
            _songHoldActive = true;
            _awaitingWmStart = true;
            _observedSong = state.Song;
            _songStartElapsedMs = _songPlan.StartDelayMs > 0
                ? state.ElapsedMs + _songPlan.StartDelayMs
                : NeverMs;
        }

        // 候选域放开的两条路：普通摆位在第一首真唱上时放开（正常歌循环接管）；维持摆位要等被维持的那首**结束**
        // ——它在唱不等于摆位结束，提前放开会立刻被切成另一首，那正是 21 秒空档的成因。
        // 兜底出口：恢复预算用完还没唱上（第一首被玩家控制挡住之类）也必须放开，否则另两首被永久剔出候选域。
        if (_songHoldActive)
        {
            var released = _songPlan.KeptSong
                ? state.Song != _songPlan.FirstSong || state.SongRemainingMs <= KeepSongReleaseMs
                : state.Song == _songPlan.FirstSong;
            if (released || state.ElapsedMs - _resurrectedAtElapsedMs >= RecoveryBudgetMs)
                _songHoldActive = false;
        }

        if (!_awaitingWmStart)
            return;

        var song = state.Song;
        if (song == _observedSong)
            return;
        _observedSong = song;
        if (song != BardSong.WanderersMinuet || _songPlan.WmTargetMs is not { } targetMs)
            return;

        // WM 起唱这一帧：量"实际落地 − 网格目标"，只有差在 1 GCD 内才值得把歌轴钉过去。
        _awaitingWmStart = false;
        var errorMs = state.NowMs - targetMs;
        _songPlan = _songPlan with { WmAlignErrMs = errorMs };
        if (!_songPlan.WmAligned)
            return;
        _cycleAnchorMs = targetMs;
        _cycleAnchorPending = true;
    }

    /// <summary>
    /// 取走"WM 起唱帧判出该把歌轴锚点钉到网格上"的判决（一帧至多一件）。调用方必须在歌轴自己的换歌重置
    /// **之后**取，否则锚点会被换歌时的"落地瞬间"覆盖掉；`anchorMs` 是网格目标时刻，不是落地瞬间。
    /// </summary>
    public bool TryTakeCycleAnchor(out long anchorMs)
    {
        if (!_cycleAnchorPending)
        {
            anchorMs = NeverMs;
            return false;
        }

        _cycleAnchorPending = false;
        anchorMs = _cycleAnchorMs;
        return true;
    }

    // 歌的固定循环：放浪神 → 贤者 → 军神 → 放浪神。死亡时没有歌就从放浪神重新起。
    private static BardSong NextSongInCycle(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardSong.MagesBallad,
        BardSong.MagesBallad => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };

    // 下一首是放浪神时等爆发窗再唱（`PartyBuffActive` / `NextPartyBuffMs` 是队友支援窗，也是开窗锚点）；
    // 提前 5 秒起唱，保证放浪神覆盖窗起点。
    private static bool RecoverySongShouldWait(in BardState state, BardSong diedWith)
    {
        if (NextSongInCycle(diedWith) != BardSong.WanderersMinuet)
            return false;
        return !BardCandidateGate.IsBurstWindowOpen(in state)
               && !state.PartyBuffActive
               && state.NextPartyBuffMs > 5_000;
    }

    private static bool IsRecoverySongReady(BardSong song, BardObservation observation, BardControl control)
    {
        var action = ToBardAction(song);
        return observation.View(action).Ready && !control.IsBlocked(action);
    }

    private static BardAction ToBardAction(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardAction.WanderersMinuet,
        BardSong.MagesBallad => BardAction.MagesBallad,
        _ => BardAction.ArmysPaeon,
    };

    // 恢复完成允许"歌按循环被推迟"：死在军神后下一首放浪神要等爆发窗，这期间没歌是预期结果而不是恢复失败。
    private bool RecoverySongDeferredNow(
        in BardState state,
        BardObservation observation,
        BardControl control,
        BardSongPlan songPlan)
    {
        if (!_recoveryActive || songPlan == BardSongPlan.Off || state.Song != BardSong.None)
            return false;
        if (RecoverySongShouldWait(in state, _deathSnapshot.Song))
            return true;
        return !IsRecoverySongReady(NextSongInCycle(_deathSnapshot.Song), observation, control);
    }

    // 恢复完成 = 歌在唱 + 当前焦点两条 DoT 都在。DoT 不随玩家死亡消失，所以这两条通常复活第一帧就成立；
    // 歌要重新唱，`RecoveryGcds` 量的是这中间提交了几个 GCD。
    private void UpdateRecovery(
        in BardState state,
        BardObservation observation,
        BardControl control,
        BardSongPlan songPlan,
        long timelineNowMs)
    {
        if (!_recoveryActive)
            return;
        var target = state.CurrentTarget;
        var dotsReady = !target.IsValid || (target.HasCaustic && target.HasStorm);
        // 两个焦点时"恢复完成"要把两个焦点的 DoT 都算上；只盖当前目标会让第二个焦点的缺失被藏起来。
        if (state.FocusTargetCount > 0)
        {
            dotsReady = (!state.FocusTargetA.IsValid
                         || (state.FocusTargetA.HasCaustic && state.FocusTargetA.HasStorm))
                        && (state.FocusTargetCount < 2
                            || !state.FocusTargetB.IsValid
                            || (state.FocusTargetB.HasCaustic && state.FocusTargetB.HasStorm));
        }
        if ((state.Song != BardSong.None
             || RecoverySongDeferredNow(in state, observation, control, songPlan))
            && dotsReady)
        {
            RecoverySongDeferred = RecoverySongDeferredNow(in state, observation, control, songPlan);
            _recoveryActive = false;
            _recoveryCompletedAtMs = timelineNowMs;
            return;
        }

        // 120 秒还没回正轨就停止计数（`RecoveryGcds` 返回 -1），不把长期缺口伪装成"恢复慢"。
        if (timelineNowMs - _resurrectedAtMs >= RecoveryBudgetMs)
            _recoveryActive = false;
    }

    private BardBurstPhase ClassifyBurstPhase(
        in BardState live,
        BardObservation observation,
        long? burstWindowStartMs)
    {
        if (BardCandidateGate.IsBurstWindowOpen(in live))
            return BardBurstPhase.BurstJustOpened;
        if (burstWindowStartMs is { } start && live.ElapsedMs - start <= JustOpenedWindowMs)
            return BardBurstPhase.BurstJustOpened;

        var readyOrSoon = 0;
        if (observation.View(BardAction.RagingStrikes).CooldownRemainingMs <= BurstSoonMs)
            readyOrSoon++;
        if (observation.View(BardAction.BattleVoice).CooldownRemainingMs <= BurstSoonMs)
            readyOrSoon++;
        if (observation.View(BardAction.RadiantFinale).CooldownRemainingMs <= BurstSoonMs)
            readyOrSoon++;
        return readyOrSoon >= 2 ? BardBurstPhase.BurstNotYet : BardBurstPhase.BurstPassed;
    }

    // 时间轴声明的、包住 `nowMs` 的 Allowed 爆发窗起点；没声明、或此刻不在任何声明窗内 = null。
    // 补交判据只认这一份：它问的是"团辅窗还剩多少 / 已经漂了多久"，而自 buff 边沿比声明窗晚，只配当兜底。
    private static long? DeclaredBurstWindowStartMs(BardObservation observation, long nowMs)
    {
        var windows = observation.Timeline.BurstWindows;
        for (var index = 0; index < windows.Count; index++)
        {
            var window = windows[index];
            if (window.Mode != TimelineBurstMode.Allowed)
                continue;
            if (nowMs >= window.StartMs && nowMs < window.EndMs)
                return window.StartMs;
        }

        return null;
    }

    private static bool IsBurstSwitch(BardAction action) =>
        action is BardAction.RagingStrikes or BardAction.BattleVoice or BardAction.RadiantFinale;

    /// <summary>刚开完爆发就死的恢复门：到下一个 120 秒周期之前，三件开关一件都不许交。</summary>
    public bool HeldBurstSwitch(BardAction action) => _holdBurstUntilNextWindow && IsBurstSwitch(action);

    /// <summary>
    /// 恢复期被按住的**全部**开关（写进 <paramref name="destination"/>，返回条数）。名单在这里枚举、门只读
    /// ledger，是为了让"哪几件算爆发开关"只有 <see cref="IsBurstSwitch"/> 一处出处；尤其不能用
    /// <c>BardBurstSwitches.IsSwitch</c> 顶替——那条判据额外包含 <c>Barrage</c>，会把纷乱箭也按掉。
    /// </summary>
    public int CollectHeldBurstSwitches(Span<BardAction> destination)
    {
        if (!_holdBurstUntilNextWindow)
            return 0;

        var written = 0;
        foreach (var action in BurstSwitchList)
        {
            if (written >= destination.Length)
                break;
            destination[written++] = action;
        }

        return written;
    }

    // ── 补交判据（死前刚交完爆发、复活后剩下没交的开关要不要立刻补） ────────────────
    // 判据在 `BardRecoveryBurstHold.ShouldHold`（纯比较，可逐采样点验证）：比"补交能叠多久"与"会漂多久"。
    // 决策点是**复活那一帧**——死亡期间交不出任何东西，"现在"只能是它。
    private bool ShouldHoldBurstSwitches(long nowMs) =>
        BardRecoveryBurstHold.ShouldHold(
            _burstPhaseAtDeath,
            _burstWindowStartMs,
            _burstWindowEndMs,
            _burstReleaseAtMs,
            nowMs,
            JustOpenedWindowMs,
            RecoveryBudgetMs);

    // 补交读数：三件开关各自"复活后第一次亮起"的那一帧，记下它还能与本窗重叠多久；出窗或三件都亮过就停。
    private void TrackBurstOverlap(in BardState state)
    {
        if (_burstOverlapMask == BurstOverlapAll || _burstWindowEndMs == NeverMs)
            return;
        var overlapMs = _burstWindowEndMs - state.NowMs;
        if (overlapMs <= 0)
        {
            _burstOverlapMask = BurstOverlapAll;
            return;
        }

        NoteOverlapEdge(ref _prevRagingStrikesMs, state.RagingRemainingMs, 1, overlapMs);
        NoteOverlapEdge(ref _prevBattleVoiceMs, state.BattleVoiceRemainingMs, 2, overlapMs);
        NoteOverlapEdge(ref _prevRadiantFinaleMs, state.RadiantFinaleRemainingMs, 4, overlapMs);
    }

    private void NoteOverlapEdge(ref long previousMs, long currentMs, int flag, long overlapMs)
    {
        if ((_burstOverlapMask & flag) != 0)
            return;
        var wasUp = previousMs > 0;
        previousMs = currentMs;
        if (wasUp || currentMs <= 0)
            return;
        _burstOverlapMask |= flag;
        _burstOverlapMs += overlapMs;
    }

    private void ResetBurstOverlap()
    {
        _burstOverlapMs = 0;
        _burstOverlapMask = 0;
        _prevRagingStrikesMs = 0;
        _prevBattleVoiceMs = 0;
        _prevRadiantFinaleMs = 0;
    }

    // ── 终章判据（恢复期这一发 Radiant Finale 交不交） ──────────────────────────
    // 判据在 `BardRecoveryCoda.ShouldHold`；这里只做三件事：RF 第一次可交那一帧问一次判据、按住期间每帧看层数
    // 涨回来没有、放开时把"按几层交的"记进去。RF 复唱 110 秒、一交就是整个周期，而层数只随唱过的歌涨，
    // 所以"现在几层"只有在真要落地时才有意义。
    private void TrackCoda(in BardState state, BardObservation observation)
    {
        if (_codaDecided)
            return;

        // 恢复已经结束但判据还按着 RF：继续放到下一窗（按住不等于必须在这一轮恢复里交）。
        if (!_recoveryActive && !_codaHoldActive)
        {
            _codaDecided = true;
            return;
        }

        if (!observation.View(BardAction.RadiantFinale).Ready)
            return;

        if (_codaHoldActive)
        {
            // 按住期间不再覆盖 `CodaAtRf`：读数是判决那一帧的层数，放开往往正是层数涨到 3 的那一帧。
            if (state.CodaCount >= BardRecoveryCoda.CodaMax
                || state.NowMs >= _codaHoldUntilMs
                || state.NowMs - _resurrectedAtMs >= RecoveryBudgetMs)
            {
                _codaHoldActive = false;
                _codaDecided = true;
                CodaAtCast = state.CodaCount;
            }

            return;
        }

        var nextWindowStartMs = NextBurstWindowStartMs(in state, observation);
        var windowEndMs = DeclaredBurstWindowStartMs(observation, state.NowMs) is { } windowStartMs
            ? windowStartMs + BardObservation.PartyBuffDurationMs
            : state.NowMs;
        CodaAtRf = state.CodaCount;
        _codaHoldActive = BardRecoveryCoda.ShouldHold(
            state.CodaCount,
            state.NowMs,
            windowEndMs,
            nextWindowStartMs,
            RecoveryBudgetMs);
        if (_codaHoldActive)
        {
            _codaHeldAtAnyPoint = true;
            _codaHoldUntilMs = nextWindowStartMs;
            return;
        }

        CodaAtCast = state.CodaCount;
        _codaDecided = true;
    }

    // 下一个团辅窗头：优先用时间轴声明的窗（与补交判据同源）；没有声明退回自 buff 读数，窗内退回一整格。
    private long NextBurstWindowStartMs(in BardState state, BardObservation observation)
    {
        if (DeclaredBurstWindowStartMs(observation, state.NowMs) is { } windowStartMs)
            return windowStartMs + BurstCycleMs;

        var nextMs = state.NextPartyBuffMs;
        return state.NowMs + (nextMs > 0 ? nextMs : BurstCycleMs);
    }

    /// <summary>
    /// 终章判据按住的那一发 RF（写进 <paramref name="destination"/>，返回条数）。名单只有一件仍走"控制器枚举、
    /// 门读 ledger"这条既有形状：谁是 RF 属于候选域剔除的既有五族，不在这里另开判据。
    /// </summary>
    public int CollectCodaHold(Span<BardAction> destination)
    {
        if (!_codaHoldActive || destination.IsEmpty)
            return 0;

        destination[0] = BardAction.RadiantFinale;
        return 1;
    }

    private void ResetSongPlan()
    {
        _songPlan = BardRecoverySongPlan.None;
        _songHoldActive = false;
        _awaitingWmStart = false;
        _cycleAnchorPending = false;
        _cycleAnchorMs = NeverMs;
        _observedSong = BardSong.None;
        _songStartElapsedMs = NeverMs;
    }

    /// <summary>
    /// 恢复期"选定的第一首还没生效"时被剔出候选域的歌（第一首本身不写）；第一首起唱当帧解除。
    /// 枚举在这里而不在裁剪规则里：'先唱哪首'的唯一出处是 <see cref="BardRecoverySongGrid.Solve"/>。
    /// </summary>
    public int CollectRecoverySongSwitches(Span<BardAction> destination)
    {
        if (!_songHoldActive || _songPlan.NoLegalSong)
            return 0;

        // 推迟起唱时连第一首一起按住（三首都不许抢跑），到点自动放开。
        var holdAll = _songStartElapsedMs != NeverMs
                      && _lastElapsedMs != NeverMs
                      && _lastElapsedMs < _songStartElapsedMs;

        var written = 0;
        foreach (var song in SongSwitchList)
        {
            if (!holdAll && song == _songPlan.FirstSong)
                continue;
            if (written >= destination.Length)
                break;
            destination[written++] = ToBardAction(song);
        }

        return written;
    }

    // 三件开关的固定顺序（枚举顺序，与 `IsBurstSwitch` 同源）。
    private static readonly BardAction[] BurstSwitchList =
    [
        BardAction.RagingStrikes,
        BardAction.BattleVoice,
        BardAction.RadiantFinale,
    ];

    // 三件开关都亮过。
    private const int BurstOverlapAll = 7;

    // 换歌剔除要列举的三首歌（= 复活摆位可能选中的全部候选）。
    private static readonly BardSong[] SongSwitchList =
    [
        BardSong.WanderersMinuet,
        BardSong.MagesBallad,
        BardSong.ArmysPaeon,
    ];
}

/// <summary>
/// 本帧死亡状态机出现的边沿。策略据此在**同一帧**清掉开窗计划 / 搜索缓存 / 周期承诺。
/// </summary>
public enum BardRecoveryEdge : byte
{
    None,

    Died,

    Resurrected,
}
