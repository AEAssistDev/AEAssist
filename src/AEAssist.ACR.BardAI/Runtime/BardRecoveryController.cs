using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 死亡 / 复活恢复状态机：
/// <list type="bullet">
/// <item>识别 `IsDead` 的两条边沿（死亡 / 复活）；</item>
/// <item>死亡那一刻按**死前最后一帧**分类爆发相位，并记下 <see cref="BardDeathSnapshot"/>；</item>
/// <item>复活后按死前的歌推进下一首（放浪神要等爆发窗）、补当前焦点缺的 DoT、量恢复用了几个 GCD；</item>
/// <item>给执行侧两条硬门：刚开完爆发就死的保持门、复活后 10 秒内不重上已有 DoT。</item>
/// </list>
/// 它是 rotation 生命期的跨帧对象，由 <see cref="BardPolicy"/> 持有并每帧驱动。本类型**不持有策略**：
/// 只收调用方传进来的帧事实与开关（<see cref="BardState"/>、<see cref="BardObservation"/>、
/// <see cref="BardControl"/>、`BardSongPlan` 与算好的时间轴时刻）。所有赋值、比较与短路顺序都与内联版一致。
/// </summary>
public sealed class BardRecoveryController
{
    // 与 `BardPolicy.NeverMs` 同一个哨兵：`long.MinValue` = "从未发生"。
    private const long NeverMs = long.MinValue;

    // ── 死亡/复活（rotation 生命期） ─────────────────────────────────────────────
    // 死亡不是"少打几秒"：自身 buff/歌/量谱全没、目标 DoT 还在、复唱照常走。这里只识别边沿、记死前
    // 快照、按死前相位恢复（清跨帧承诺由策略在边沿当帧做）。
    private bool _dead;
    private long _deathAtMs = NeverMs;
    private long _resurrectedAtMs = NeverMs;
    private int _deathCount;
    private int _resurrectionCount;
    private BardBurstPhase _burstPhaseAtDeath;
    private BardDeathSnapshot _deathSnapshot;

    // 死前最后一帧还活着的状态。死亡那一帧观测到的已经是清空后的 buff/量谱，分类必须读上一帧；
    // 没有上一帧（一进场就死）时退回当前帧，这时所有事实本来就是空的。
    private BardState _lastLiveState;
    private bool _hasLastLiveState;

    // `BurstJustOpened` 的恢复门：死前刚把爆发交出去，复活后不许把没交的开关单独补开，保持到下一个
    // 120 秒周期（窗起点 + 120 秒）。
    private bool _holdBurstUntilNextWindow;
    private long _burstReleaseAtMs = NeverMs;

    // 恢复读数：复活到"歌在唱 + 焦点两条 DoT 都在"之间提交了几个 GCD（诊断，不进决策）。
    private bool _recoveryActive;
    private int _recoveryGcds;
    private long _recoveryCompletedAtMs = NeverMs;
    private long _dotGuardUntilMs = NeverMs;

    /// <summary>
    /// 复活后那条 DoT 重上门关掉的时刻（`NeverMs` = 没在恢复）。
    ///
    /// <para>
    /// 暴露它的唯一理由是**把它变成规划约束**：这条门若只活在 lane 的
    /// `BlocksDotAfterResurrection` 里，"lane 拒了"没有
    /// 第二个决策者接手。实测（死亡 10 000–18 000 的恢复场景）：方案首步是伶牙俐齿，
    /// lane 以 `dot-guard` 拒、GCD lane 当帧静默，**复活后整整 10 秒零 GCD**（第一发在 28 000）。
    /// 写进 `PlanConstraintSet` 之后，内核自己就不会再提这一发——
    /// "恢复限制进入合法性，选招仍归唯一 owner"。
    /// </para>
    /// </summary>
    public long DotGuardUntilMs => _dotGuardUntilMs;

    /// <summary>这条 DoT 重上门还在生效（`[复活时刻, DotGuardUntilMs)` 的右端点还没到）。</summary>
    public bool DotGuardActiveAt(long nowMs) =>
        _dotGuardUntilMs != NeverMs && nowMs < _dotGuardUntilMs;
    // 恢复计数的去重：`RecordGcd` 会同时被决策与执行历史各喂一次，同一发的时间差不到 1.5 秒。
    private long _resurrectedAtElapsedMs = NeverMs;
    private long _recoveryLastGcdAtMs = NeverMs;

    // 复活后这段时间里，已经在目标身上的 DoT 不重上（"掉了才补"）。10 秒足够盖住复活后的
    // 第一轮起手，又不会把自然到期的 DoT 拖掉太久。
    private const long RecoveryDotGuardMs = 10_000;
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

    /// </summary>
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
    }

    /// <summary>
    /// 每帧推进死亡 / 复活状态机。返回本帧是否出现边沿，**边沿当帧的策略侧清理（开窗计划 / 搜索缓存 /
    /// 周期承诺 / 窗起点）由调用方负责**。`burstWindowStartMs` 是策略的窗起点（`ElapsedMs` 时钟），
    /// 本方法只读它，归零由 <see cref="BardPolicy"/> 在边沿当帧完成，所以按值传。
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
        if (state.IsDead && !_dead)
        {
            EnterDeath(in state, observation, timelineNowMs, burstWindowStartMs);
            edge = BardRecoveryEdge.Died;
        }
        else if (!state.IsDead && _dead)
        {
            EnterResurrection(in state, timelineNowMs);
            edge = BardRecoveryEdge.Resurrected;
        }

        if (_dead)
            return edge;

        // `BurstJustOpened` 的门保持到下一个 120 秒周期。死前刚交掉的爆发不能在复活后
        // 把剩下没交的开关单开掉；到下一窗再按复唱正常交。
        if (_holdBurstUntilNextWindow && timelineNowMs >= _burstReleaseAtMs)
            _holdBurstUntilNextWindow = false;

        UpdateRecovery(in state, observation, control, songPlan, timelineNowMs);
        return edge;
    }

    public void RecordLiveState(in BardState state)
    {
        _lastLiveState = state;
        _hasLastLiveState = true;
    }

    /// <summary>
    /// 提交一发 GCD 时的恢复计数（`BardPolicy.RecordGcd` 调）。决策与执行历史会各喂一次同一发
    /// （时间差 &lt; 1.5 秒），按 GCD 周期去重；只记复活边之后、恢复完成之前的 GCD。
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
        // 死亡帧的 buff/量谱已经被清空，分类必须读上一帧；没有上一帧（一进场就死）时
        // 当前帧本来就是空的，按"爆发未交"处理。
        var live = _hasLastLiveState ? _lastLiveState : state;
        var phase = ClassifyBurstPhase(in live, observation, burstWindowStartMs);
        var deathAtMs = timelineNowMs;
        // 窗起点记的是 `ElapsedMs` 时钟；释放门用时间轴时钟，按"死前最后一帧离窗起点多久"换算。
        var windowAgeMs = burstWindowStartMs is { } windowStartAt
            ? Math.Max(0, live.ElapsedMs - windowStartAt)
            : 0;
        var windowStartMs = burstWindowStartMs is null ? (long?)null : deathAtMs - windowAgeMs;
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

        // 死前的计划/门/搜索全部作废：复活后重新按当时的帧决策（策略侧三项由 `Died` 边沿同帧清）。
        _recoveryActive = false;
        _recoveryGcds = 0;
        _recoveryCompletedAtMs = NeverMs;
        RecoverySongDeferred = false;
        _dotGuardUntilMs = NeverMs;
        _resurrectedAtElapsedMs = NeverMs;
        _recoveryLastGcdAtMs = NeverMs;
    }

    private void EnterResurrection(in BardState state, long timelineNowMs)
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
        // 死亡期间可能又攒下了计划/搜索缓存；复活第一帧必须重新求值（由边沿当帧清）。
    }

    /// <summary>
    /// 恢复期补歌：只在"复活后、歌还没起"时生效，且尊重 `SongPlan.Off` 与手动禁用。
    /// **按死前那首歌的下一首走，不跳歌**：死在军神时下一首是放浪神，而放浪神要等爆发窗；这期间宁可没歌，
    /// 也不拿贤者/军神把位置占掉（用户 2026-10-24 的口径）。
    /// </summary>
    public bool TryRecoverSong(
        in BardState state,
        BardObservation observation,
        BardControl control,
        BardSongPlan songPlan,
        out BardAction song)
    {
        song = default;
        if (!_recoveryActive || songPlan == BardSongPlan.Off || state.Song != BardSong.None)
            return false;
        var next = NextSongInCycle(_deathSnapshot.Song);
        if (RecoverySongShouldWait(in state, _deathSnapshot.Song)
            || !IsRecoverySongReady(next, observation, control))
        {
            return false;
        }

        song = ToBardAction(next);
        return true;
    }

    // 歌的固定循环：放浪神 → 贤者 → 军神 → 放浪神。死亡时没有歌就从放浪神重新起。
    private static BardSong NextSongInCycle(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardSong.MagesBallad,
        BardSong.MagesBallad => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };

    // 下一首是放浪神时，等爆发窗再唱；`PartyBuffActive` / `NextPartyBuffMs` 是队友支援窗，
    // 也是本策略的开窗锚点。提前 5 秒起唱，保证放浪神覆盖窗起点。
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

    // 恢复完成允许"歌按循环被推迟"：死在军神后下一首放浪神要等爆发窗，这期间没歌是
    // 预期结果，不是恢复失败。DoT 补齐后就可以回到正常循环。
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

    // 恢复期缺 DoT 的硬优先：只挑**活着、可选中、非黑名单**的焦点，缺哪条补哪条。
    // 已经在身上的 DoT 仍由 `BlocksDotAfterResurrection` 挡住，不会无条件重上。
    public bool TryRecoveryDot(
        in BardState state,
        BardObservation observation,
        BardControl control,
        out BardAction action,
        out BardTarget target)
    {
        action = default;
        target = default;
        if (!_recoveryActive)
            return false;
        if (TryMissingDot(state.CurrentTarget, observation, control, out action, out target))
            return true;
        if (state.FocusTargetA.IsValid && state.FocusTargetA.ObjectId != state.CurrentTarget.ObjectId
            && TryMissingDot(state.FocusTargetA, observation, control, out action, out target))
        {
            return true;
        }

        if (state.FocusTargetB.IsValid
            && state.FocusTargetB.ObjectId != state.CurrentTarget.ObjectId
            && state.FocusTargetB.ObjectId != state.FocusTargetA.ObjectId
            && TryMissingDot(state.FocusTargetB, observation, control, out action, out target))
        {
            return true;
        }

        return false;
    }

    private static bool TryMissingDot(
        in BardTarget candidate,
        BardObservation observation,
        BardControl control,
        out BardAction action,
        out BardTarget target)
    {
        action = default;
        target = default;
        if (!candidate.IsValid || !candidate.IsAttackable || candidate.IsDotBlacklisted)
            return false;
        action = !candidate.HasCaustic
            ? BardAction.CausticBite
            : !candidate.HasStorm
                ? BardAction.Stormbite
                : default;
        if (action == default
            || !observation.View(action).Ready
            || control.IsBlocked(action)
            || !BardCandidateGate.ActionInRange(action, in candidate, observation))
        {
            return false;
        }

        target = candidate;
        return true;
    }

    // 恢复完成 = 歌在唱 + 当前焦点两条 DoT 都在。DoT 本来就不随玩家死亡消失，所以这两条
    // 通常复活第一帧就成立；歌要重新唱，`RecoveryGcds` 量的是这中间提交了几个 GCD。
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
        // 两个焦点时"恢复完成"要把两个焦点的 DoT 都算上；只盖当前目标会让第二个焦点的
        // 缺失被藏起来。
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

    private static bool IsBurstSwitch(BardAction action) =>
        action is BardAction.RagingStrikes or BardAction.BattleVoice or BardAction.RadiantFinale;

    /// <summary>刚开完爆发就死的恢复门：到下一个 120 秒周期之前，三件开关一件都不许交。</summary>
    public bool HeldBurstSwitch(BardAction action) => _holdBurstUntilNextWindow && IsBurstSwitch(action);

    /// <summary>
    /// 复活后的 10 秒里，已经在目标身上的 DoT 不重上。只 mask 单条 DoT 与"两条都在"的伶牙俐齿；
    /// 缺哪条仍然可以补哪条。
    /// </summary>
    public bool BlocksDotAfterResurrection(BardAction action, in BardTarget target, long elapsedMs)
    {
        if (_dotGuardUntilMs == NeverMs || !target.IsValid || elapsedMs >= _dotGuardUntilMs)
            return false;
        return action switch
        {
            BardAction.CausticBite => target.HasCaustic,
            BardAction.Stormbite => target.HasStorm,
            BardAction.IronJaws => target.HasCaustic && target.HasStorm,
            _ => false,
        };
    }
}

/// <summary>
/// 本帧死亡状态机出现的边沿。策略据此在**同一帧**清掉开窗计划 / 搜索缓存 / 周期承诺；
/// 恢复状态本身由 <see cref="BardRecoveryController"/> 持有。
/// </summary>
public enum BardRecoveryEdge : byte
{
    None,

    Died,

    Resurrected,
}

