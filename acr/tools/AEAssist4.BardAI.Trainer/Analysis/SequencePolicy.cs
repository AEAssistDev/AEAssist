using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 连续多格强制策略：从某一刻起把**连续几次 GCD 施放**映射到一串写死的候选，其余每一次都原样交给内层策略。
///
/// <para>
/// 与 <see cref="ForcedPolicy"/> 的区别有两条。其一，一次能钉住连续若干格——三槽穷举要的是
/// 「这一格之后那两格也确定」，单点强制只能钉住第一格，后面会退回贪心，量到的就不是那条序列。
/// 其二，它按**施放**而不是按调用计数：GCD 车道每一帧都被问一次，冷却期间候选域同样非空，
/// 按调用计数会把同一个 GCD 数成上百个决策点（见 <see cref="DecisionRecord"/> 的说明）。
/// </para>
/// <para>
/// 施放怎么认：不能用 <see cref="PlannerState.IsGcdReady"/>，也不能用
/// <see cref="PlannerState.GcdRemainingMs"/>——训练器宿主的投影把冷却剩余写成 0，两者恒为「就绪」。
/// 真正可用的事实是**调用本身是一段一段的**：宿主在冷却期间反复问同一个决定，直到某一次真的交出去
/// 世界才进冷却，于是「间隔 ≥ 1 秒」把调用切成段，段内所有调用都在争同一个 GCD，段尾那次才是生效的那一次。
/// 本类因此按段推进槽位：段内每次调用都压同一个目标（最后一次提交生效），跨段才换下一格。
/// </para>
/// <para>
/// 顺带记两件诊断事实：每一格的**实际**时刻（同一条序列在不同分支上的施放时刻会不同）与在指定槽位上
/// 捕获到的完整候选域（下一槽的候选域只能这样拿到，不能从基线轨迹上借）。
/// </para>
/// </summary>
internal sealed class SequencePolicy : IPolicyProvider
{
    /// <summary>切段阈值：相邻两次 GCD 车道调用的间隔超过它，就认为进入了下一个 GCD。</summary>
    internal const long CastGapMs = 1_000;

    private readonly IPolicyProvider _inner;
    private readonly PlanActionKind _lane;
    private readonly long _firstAtMs;
    private readonly GreedyCandidate[] _targets;
    private readonly int _captureSlot;
    private readonly long[] _atMs;
    private readonly bool[] _applied;
    private readonly bool[] _approximated;
    private readonly bool[] _missed;
    private bool _started;
    private long _lastCallAtMs;
    private int _slot;
    private GreedyCandidate[]? _captured;

    /// <summary>
    /// 构造：从 <paramref name="firstAtMs"/> 起的连续若干次 <paramref name="lane"/> 车道施放依次钉成
    /// <paramref name="targets"/>，并在第 <paramref name="captureSlot"/> 次施放上捕获候选域
    /// （-1 = 不捕获；等于 <c>targets.Length</c> 表示捕获被强制段之后的那一格）。
    /// </summary>
    public SequencePolicy(
        IPolicyProvider inner,
        PlanActionKind lane,
        long firstAtMs,
        GreedyCandidate[] targets,
        int captureSlot = -1)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        ArgumentNullException.ThrowIfNull(targets);
        if (targets.Length == 0)
            throw new ArgumentException("a forced sequence needs at least one candidate.", nameof(targets));
        if (captureSlot >= 0 && captureSlot < targets.Length - 1)
            throw new ArgumentOutOfRangeException(nameof(captureSlot), "the capture slot must not precede a forced slot.");

        _lane = lane;
        _firstAtMs = firstAtMs;
        _targets = targets;
        _captureSlot = captureSlot;
        _atMs = new long[targets.Length];
        _applied = new bool[targets.Length];
        _approximated = new bool[targets.Length];
        _missed = new bool[targets.Length];
    }

    /// <summary>每一格被强制时的实际施放时刻（毫秒）；从未走到那一格时是 0。</summary>
    public IReadOnlyList<long> SlotAtMs => _atMs;

    /// <summary>每一格的强制是否按完整身份（目录动作 + 规划动作）命中。</summary>
    public IReadOnlyList<bool> SlotApplied => _applied;

    /// <summary>每一格是否只能用同目录动作兜底。</summary>
    public IReadOnlyList<bool> SlotApproximated => _approximated;

    /// <summary>每一格是否连同目录动作都没有。</summary>
    public IReadOnlyList<bool> SlotMissed => _missed;

    /// <summary>在捕获槽位上看到的候选域；没走到那一格时为 null。</summary>
    public GreedyCandidate[]? CapturedDomain => _captured;

    /// <summary>整条序列都按完整身份命中。</summary>
    public bool AllApplied
    {
        get
        {
            for (var index = 0; index < _applied.Length; index++)
            {
                if (!_applied[index])
                    return false;
            }

            return true;
        }
    }

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        if (lane != _lane)
            return _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        if (!_started)
        {
            if (state.NowMs < _firstAtMs)
                return _inner.TrySelect(in state, candidates, lane, in weave, out choice);
            _started = true;
            _slot = 0;
        }
        else if (state.NowMs - _lastCallAtMs >= CastGapMs)
        {
            _slot++;
        }

        _lastCallAtMs = state.NowMs;

        // 捕获要在「这一段的每一次调用」上覆盖：段尾的域才是策略真正据以决策的那一份。
        if (_slot == _captureSlot)
            _captured = candidates.ToArray();

        if (_slot >= _targets.Length)
            return _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        var target = _targets[_slot];
        _atMs[_slot] = state.NowMs;
        _applied[_slot] = false;
        _approximated[_slot] = false;
        _missed[_slot] = false;
        for (var at = 0; at < candidates.Length; at++)
        {
            if (candidates[at].Catalog == target.Catalog && candidates[at].Action.Equals(target.Action))
            {
                choice = candidates[at];
                _applied[_slot] = true;
                return true;
            }
        }

        for (var at = 0; at < candidates.Length; at++)
        {
            if (candidates[at].Catalog == target.Catalog)
            {
                choice = candidates[at];
                _approximated[_slot] = true;
                return true;
            }
        }

        _missed[_slot] = true;
        return _inner.TrySelect(in state, candidates, lane, in weave, out choice);
    }
}
