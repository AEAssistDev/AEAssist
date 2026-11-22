using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 跨帧「会话记忆」：只保存帧与帧之间必须延续的事实，**不持有 <see cref="BardPolicy"/>**、
/// 不读时钟、不做决策；`BardState` / `BardObservation` / 执行历史按参数传入。
/// 四件事：上一发被提交的 GCD（同一发去重）、爆发窗起点（死前相位分类与爆发保持门）、两条 DoT 各自的
/// **快照增伤倍率**、执行历史的已处理水位。时间一律用观测层的 `ElapsedMs`——时间倒着走（重锚）时必须
/// 作废，否则上一发的记录会跨场。
/// </summary>
public sealed class BardSessionMemory
{
    // 未知时刻。与 `BardPolicy.NeverMs` 同值：任何真实帧时刻都比它大。
    private const long NeverMs = long.MinValue;

    // ── 上一发被**提交**的 GCD（`ResolveGcd` 返回的，或执行历史里 plan 提交的）；null = 本场还没出过手 ──
    private BardAction? _lastGcdAction;

    private long _lastGcdAtMs;

    // ── W1：两条 DoT 的**快照倍率**（跨帧事实） ───────────────────────────────────────────
    // 世界在 DoT **施加/刷新那一刻**锁住增伤倍率，之后每跳都用那份快照（"刷新 = 重拍"）。这里记
    // "身上那条 DoT 被哪份倍率锁住了"，每帧投影进本帧事实；**从未观察到 = 1.0**（保守：倾向于刷）。
    private float _causticSnapshotMultiplier = 1f;
    private float _stormSnapshotMultiplier = 1f;

    // 上一帧两条 DoT 的剩余毫秒；`-1` = 本场还没观测过（第一条 DoT 可能落在策略首帧之前）。
    private long _lastCausticRemainingMs = -1;
    private long _lastStormRemainingMs = -1;

    // 上一次做快照观察的帧时刻：帧时刻倒退 = 换了一场（与观测层同一条判据）。
    private long _snapshotAtMs = NeverMs;

    // "这一刻 DoT 被新施加/重拍"的判据：剩余跳到满覆盖，且（上一帧已不在/将尽 或 剩余比上一帧更大）。
    // 后一半是**窗内提前刷**能被记住的唯一迹象——满覆盖率下重拍只会把剩余抬回 45 秒；
    // 少了它，窗内刷过的 DoT 会一直带着"旧快照 1.0"，模型会以为每一发都该再刷一次。
    private const long DotRenewTailMs = 3_000;
    private const long DotRenewFullMs = 30_000;
    private const long DotRenewRiseMs = 1_000;

    // 执行历史里已处理到的最新 `Sequence`。历史是**跨场滚动**的（`AttemptLedger` 只在容量满时淘汰），
    // 所以只认比它新的条目：`Reset()` 之后的下一场不会把上一场的提交重放进来。
    private long _historySequence;

    // `Reset()` 之后还没核对过"这是不是同一本账"。训练器每个 episode 新建一个调度器（`Sequence` 从 1 重来），
    // 生产只在换场时 Reset（`ledger` 连续）。首次观测用当前最大序号判是哪种：小于水位就是新的 `ledger`，水位归零。
    private bool _ledgerBaselinePending;

    // 起手第一拍所在的 GCD 周期计数（`-1` = 还没见过）。
    //
    // `GcdCycleTracker` 的计数是**单调的、从不复位**，所以"这是起手第几拍"必须减基址
    // （`BardOpenerExpectation.OrdinalOf`）。基址取本场第一次看到的那一拍：起手期望只活在开场，
    // 战斗第十分钟时拿计数直接当序数会得到 300 之类的数，`PartyBuffsDueAt` 永远为假。
    private long _openerBaseCycle = -1;

    /// <summary>
    /// 爆发窗的起点（`ElapsedMs` 时钟；`null` = 此刻没有爆发窗）：`ClassifyBurstPhase` 判"刚开窗 5 秒内"，
    /// `EnterDeath` 用它换算死前窗起点。由 `TrackBurstWindow` 维护；**死亡期间冻结**（调用方跳过跟踪），
    /// 复活后仍沿用死前的窗起点，直到 buff 自然消失（窗关）或进入下一窗。
    /// </summary>
    public long? BurstWindowStartMs { get; internal set; }

    /// <summary>起手第一拍所在的 GCD 周期计数（`-1` = 还没见过）。</summary>
    public long OpenerBaseCycle => _openerBaseCycle;

    /// <summary>
    /// 烈毒咬箭身上那份快照的增伤倍率（诊断/离线复算用）：训练器的第二份观测层要靠它把同一帧的
    /// `Potency` 复算成与策略一致的那一份。
    /// </summary>
    public float CausticSnapshotMultiplier => _causticSnapshotMultiplier;

    /// <summary>狂风蚀箭身上那份快照的增伤倍率（W1，语义同上）。</summary>
    public float StormSnapshotMultiplier => _stormSnapshotMultiplier;

    /// <summary>新一场清空：上一发 GCD、爆发窗起点、两条 DoT 的快照与观察时刻、执行历史基线、起手基址。</summary>
    public void Reset()
    {
        _lastGcdAction = null;
        _lastGcdAtMs = 0;
        BurstWindowStartMs = null;
        ClearDotSnapshots();
        _snapshotAtMs = NeverMs;
        _ledgerBaselinePending = true;
        _openerBaseCycle = -1;
    }

    /// <summary>
    /// 记下起手第一拍所在的 GCD 周期（**只记第一次**；本场后续调用是空操作）。
    /// 起手期望只活在开场，基址一旦定下就不再移动——重锚不该把"第几拍"整体平移。
    /// 倒计时里 GCD 没在转、周期计数恒为 0；基址从第一发 GCD（计数 1）起算，
    /// 序数才等于"开打后第几拍"。
    /// </summary>
    /// <param name="gcdCycle">本帧的 GCD 周期计数。</param>
    public void NoteOpenerBaseCycle(long gcdCycle)
    {
        if (_openerBaseCycle < 0 && gcdCycle > 0)
            _openerBaseCycle = gcdCycle;
    }

    /// <summary>
    /// 只有**这一帧真的提交了一发 GCD**才记（被 mask 或出手阈值挡掉的帧不改变"上一发"）；
    /// `(action, elapsedMs)` 与上一条相同 = 同一发，直接忽略。<paramref name="onRecorded"/> 在去重通过后、
    /// 写字段之前调用——回调必须在那一步之前跑。
    /// </summary>
    public void RecordGcd(BardAction action, long elapsedMs, Action<long> onRecorded)
    {
        if (action == _lastGcdAction && elapsedMs == _lastGcdAtMs)
            return;
        onRecorded(elapsedMs);
        _lastGcdAction = action;
        _lastGcdAtMs = elapsedMs;
    }

    /// <summary>
    /// 从执行历史补记**已提交的 GCD**（起手 plan 的路径）。只认比水位新的 `Submitted` 条目；
    /// 终止态是同一发的后续记账，不是第二发。策略自己返回的那一发按 (动作, 时刻) 去重。
    /// </summary>
    /// <param name="history">本帧执行历史（只在当次 callback 内有效）。</param>
    /// <param name="sampledAtMs">本帧头时刻（历史条目用的是同一条帧时间轴）。</param>
    /// <param name="state">本帧事实（只读 `ElapsedMs`）。</param>
    /// <param name="onRecorded">每记下一发新的 GCD 调一次（策略的恢复计数入口）。</param>
    public void ObserveSubmittedGcds(
        ExecutionHistory history,
        long sampledAtMs,
        in BardState state,
        Action<long> onRecorded)
    {
        if (_ledgerBaselinePending)
        {
            _ledgerBaselinePending = false;
            var newest = 0L;
            foreach (var entry in history.Entries.Span)
            {
                if (entry.Sequence > newest)
                    newest = entry.Sequence;
            }
            // 新 `ledger` 的序号从 1 重来：水位比它大说明这是另一本账，归零后从这一场的提交开始记。
            if (newest < _historySequence)
                _historySequence = 0;
        }

        if (history.Entries.IsEmpty)
            return;
        var now = sampledAtMs;
        foreach (var entry in history.Entries.Span)
        {
            if (entry.Sequence <= _historySequence)
                continue;
            _historySequence = entry.Sequence;
            if (entry.State != ExecutionHistoryState.Submitted)
                continue;
            if (!BardActions.TryParseKey(entry.ActionKey.Value, out var action))
                continue;
            if ((BardActions.Of(action).Tags & BardActionTag.Gcd) == 0)
                continue;
            // 历史的时刻是帧时间轴，换成策略的战斗时刻。**早于首次观测的那几发落到 0**：
            // 起手 plan 的前几拍（预铺 DoT、开怪 GCD）就发生在策略第一次求值之前，它们属于本场，
            // 只是"已经多久以前"无从谈起——记成 0 相当于"开打那一刻刚发生"，比丢掉它们更接近事实。
            var occurredAtMs = state.ElapsedMs - (now - entry.OccurredAtMs);
            if (occurredAtMs < 0)
                occurredAtMs = 0;
            RecordGcd(action, occurredAtMs, onRecorded);
        }
    }

    /// <summary>
    /// 每帧观察两条 DoT 是不是在这一刻被新施加/重拍，把**当下的增伤倍率**记成那条 DoT 的快照倍率；
    /// 起手 plan 挂的那两条也走这里。**必须在两条 lane 读 `View(...)` 之前**（`BardPolicy.Refresh` 的顺序）。
    /// </summary>
    public void ProjectDotSnapshots(ICombatFrame frame, BardObservation observation)
    {
        var now = frame.Header.SampledAtMs;
        // 帧时刻倒退 = 换了一场（与观测层的重锚判据同一条）。不清的话上一场的快照会带进新一场，
        // 而新一场的开头恰好是"能不能刷"最敏感的地方。
        if (now < _snapshotAtMs)
            ClearDotSnapshots();
        _snapshotAtMs = now;

        var state = observation.State;
        var applied = BardDamageModel.CurrentMultiplier(in state);
        if (IsFreshDot(_lastCausticRemainingMs, state.CausticRemainingMs))
            _causticSnapshotMultiplier = applied;
        if (IsFreshDot(_lastStormRemainingMs, state.StormRemainingMs))
            _stormSnapshotMultiplier = applied;
        _lastCausticRemainingMs = state.CausticRemainingMs;
        _lastStormRemainingMs = state.StormRemainingMs;
        observation.SetDotSnapshotMultipliers(_causticSnapshotMultiplier, _stormSnapshotMultiplier);
    }

    /// <summary>
    /// 跨帧记录早于当前战斗时刻才有效。**用 ≥ / ≤ 而不是严格不等**：新一场恰好在 0 时刻重锚时，
    /// 上一场"0 时刻的那一发"必须一起作废，否则它会一直冒充本场的上一发。
    /// </summary>
    public void DropCrossFrameStateBefore(long elapsedMs)
    {
        if (elapsedMs <= _lastGcdAtMs)
        {
            _lastGcdAction = null;
            _lastGcdAtMs = 0;
        }

        if (BurstWindowStartMs >= elapsedMs)
            BurstWindowStartMs = null;
    }

    /// <summary>
    /// 爆发窗的进入/离开边沿。**唯一消费者是死前相位分类**；判据（`BardCandidateGate.IsBurstWindowOpen`）
    /// 留在候选门里，这里只记边沿，避免两份"什么算爆发窗"分叉。
    /// </summary>
    public void TrackBurstWindow(bool windowOpen, long elapsedMs)
    {
        if (!windowOpen)
        {
            BurstWindowStartMs = null;
            return;
        }

        BurstWindowStartMs ??= elapsedMs;
    }

    // 见 `DotRenewTailMs` 上方的注释：满覆盖 +（上一帧已不在/将尽 或 剩余被抬高）。
    // `previousMs` 为 -1（本场还没观测过）时按 0 处理——起手那两条 DoT 常常落在策略首帧之前。
    private static bool IsFreshDot(long previousMs, long currentMs) =>
        currentMs >= DotRenewFullMs
        && (previousMs <= DotRenewTailMs || currentMs > previousMs + DotRenewRiseMs);

    private void ClearDotSnapshots()
    {
        _causticSnapshotMultiplier = 1f;
        _stormSnapshotMultiplier = 1f;
        _lastCausticRemainingMs = -1;
        _lastStormRemainingMs = -1;
    }
}

