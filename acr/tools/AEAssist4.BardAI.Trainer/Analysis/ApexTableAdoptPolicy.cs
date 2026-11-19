using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>表与生产策略在一个决策点上的差异（影子运行的核心读数）。</summary>
internal sealed record ApexAdoptionRecord(
    int Segment,
    long AtMs,
    string Key,
    string EntrySet,
    int EntryCast,
    bool AtTrainedPoint,
    string InnerAction,
    string TableAction,
    bool Differ,
    string TableSequence,
    double EntryDelta,
    bool Forced,
    bool Abandoned);

/// <summary>
/// 三槽表的**只读**装饰器：影子模式只记"表会选什么"，采纳模式才真的把表的选择交出去。
///
/// <para>
/// 两条纪律：其一，影子模式下**永远返回内层选择**，装饰器不改变任何行为（与
/// <see cref="RecordingPolicy"/> 同一条纪律）；其二，采纳只影响"命中且表的第一格在当场域里"的决策，
/// 其余每一次都原样回落内层——miss 的回落不是异常路径，而是默认路径。
/// </para>
/// <para>
/// 序列怎么钉：与 <see cref="SequencePolicy"/> 同一套"按段推进"语义——段内每次调用压同一格
/// （段尾那次生效），跨段才换下一格。区别是这里的三格来自表，且**第二格起对不上就整串放弃**：
/// 表的下一格不在当场域里，说明这条状态在真实轨迹上已经走岔了，继续硬钉只会把差异算到表头上。
/// </para>
/// </summary>
internal sealed class ApexTableAdoptPolicy : IPolicyProvider
{
    private readonly IPolicyProvider _inner;
    private readonly ApexTable _table;
    private readonly BattlePhaseTable _phase;
    private readonly bool _adopt;
    private readonly int _armCast;
    private readonly List<ApexAdoptionRecord> _records = [];

    private GreedyCandidate[] _pending = [];
    private int _pendingSlot;
    private bool _forced;
    private int _forcedRecord = -1;
    private long _lastCallAtMs;
    private int _segment = -1;
    private bool _segmentRecorded;
    private bool _segmentLookup;

    /// <summary>
    /// 构造。<paramref name="adopt"/> = false 是影子（只记不选）；<paramref name="armCast"/> ≥ 0 时
    /// 只在指定施放号上采纳（"只提前采纳这一个点"的整场实验），-1 = 命中就采纳。
    /// </summary>
    public ApexTableAdoptPolicy(
        IPolicyProvider inner,
        ApexTable table,
        BattlePhaseTable phase,
        bool adopt,
        int armCast = -1)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _table = table ?? throw new ArgumentNullException(nameof(table));
        _phase = phase ?? throw new ArgumentNullException(nameof(phase));
        _adopt = adopt;
        _armCast = armCast;
    }

    /// <summary>这一场属于哪一集（判断命中的是不是表里那条训练点时用）。</summary>
    public string Set { get; init; } = "";

    /// <summary>按发生顺序记录的差异点（每段至多一条）。</summary>
    public IReadOnlyList<ApexAdoptionRecord> Records => _records;

    /// <summary>GCD 决策段数（≈ 施放数）。</summary>
    public int Segments => _segment + 1;

    /// <summary>查过表的段数。</summary>
    public int LookupSegments { get; private set; }

    /// <summary>命中的段数。</summary>
    public int HitSegments { get; private set; }

    /// <summary>命中但表的第一格不在当场域里（状态过期）的段数。</summary>
    public int StaleSegments { get; private set; }

    /// <summary>真的开始强制（采纳模式）的次数。</summary>
    public int ForcedStarts { get; private set; }

    /// <summary>第二格起对不上、整串放弃的次数。</summary>
    public int AbandonedSequences { get; private set; }

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        if (lane != PlanActionKind.Gcd || candidates.Length == 0)
            return _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        // 段推进：与 SequencePolicy 完全同一套阈值与方向。
        if (_segment < 0 || state.NowMs - _lastCallAtMs >= ApexCastSegment.CastGapMs)
        {
            _segment++;
            _segmentRecorded = false;
            _segmentLookup = false;
            if (_forced)
                _pendingSlot++;
        }

        _lastCallAtMs = state.NowMs;

        if (_forced && _pendingSlot < _pending.Length)
        {
            if (TryFind(candidates, _pending[_pendingSlot], out var at))
            {
                choice = candidates[at];
                return true;
            }

            AbandonSequence();
        }
        else if (_forced)
        {
            _forced = false;
            _pending = [];
        }

        if (_segmentRecorded || _armCast >= 0 && _segment != _armCast)
            return _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        var innerSelected = _inner.TrySelect(in state, candidates, lane, in weave, out choice);
        var key = ApexTableKey.Full(in state, _phase);
        if (!_segmentLookup)
        {
            _segmentLookup = true;
            LookupSegments++;
        }

        if (!_table.TryLookup(key, out var entry))
            return innerSelected;

        HitSegments++;
        var planned = entry.ToCandidates();
        var exactAt = IndexOfIdentity(candidates, planned[0]);
        var tableAt = exactAt >= 0 ? exactAt : IndexOfCatalog(candidates, planned[0]);
        var innerAt = innerSelected ? IndexOfIdentity(candidates, choice) : -1;
        var differ = exactAt < 0 || innerAt < 0 || innerAt != exactAt;
        _records.Add(new ApexAdoptionRecord(
            _segment,
            state.NowMs,
            key,
            entry.Set,
            entry.Cast,
            string.Equals(entry.Set, Set, StringComparison.Ordinal) && entry.Cast == _segment,
            innerAt >= 0 ? DeviationExperiment.ActionToken(candidates[innerAt].Catalog) : "none",
            DeviationExperiment.ActionToken(entry.Steps[0].Catalog),
            differ,
            entry.SequenceToken,
            entry.Delta,
            Forced: false,
            Abandoned: false));
        _segmentRecorded = true;

        if (!_adopt || tableAt < 0)
        {
            if (tableAt < 0)
                StaleSegments++;
            return innerSelected;
        }

        // 采纳：从这一格起把整串钉住（段内后续调用继续压这一格，段尾那次生效）。
        _pending = planned;
        _pendingSlot = 0;
        _forced = true;
        _forcedRecord = _records.Count - 1;
        ForcedStarts++;
        _records[_forcedRecord] = _records[_forcedRecord] with { Forced = true };
        choice = candidates[tableAt];
        return true;
    }

    // 整串放弃：把"这一格对不上"记到发起这次强制的那条记录上，再交回内层。
    private void AbandonSequence()
    {
        _forced = false;
        _pending = [];
        AbandonedSequences++;
        if (_forcedRecord >= 0 && _forcedRecord < _records.Count)
            _records[_forcedRecord] = _records[_forcedRecord] with { Abandoned = true };
        _forcedRecord = -1;
    }

    // 先按完整身份（目录动作 + 规划动作）找；第二格起退一步只按目录动作（与 SequencePolicy 的兜底同口径）。
    private static bool TryFind(ReadOnlySpan<GreedyCandidate> candidates, in GreedyCandidate target, out int at)
    {
        at = IndexOfIdentity(candidates, target);
        if (at < 0)
            at = IndexOfCatalog(candidates, target);
        return at >= 0;
    }

    // 完整身份（目录动作 + 规划动作）。
    private static int IndexOfIdentity(ReadOnlySpan<GreedyCandidate> candidates, in GreedyCandidate target)
    {
        for (var index = 0; index < candidates.Length; index++)
        {
            if (SameIdentity(candidates[index], target))
                return index;
        }

        return -1;
    }

    // 只按目录动作（目标可能换了身份）。
    private static int IndexOfCatalog(ReadOnlySpan<GreedyCandidate> candidates, in GreedyCandidate target)
    {
        for (var index = 0; index < candidates.Length; index++)
        {
            if (candidates[index].Catalog == target.Catalog)
                return index;
        }

        return -1;
    }

    private static bool SameIdentity(in GreedyCandidate left, in GreedyCandidate right) =>
        left.Catalog == right.Catalog && left.Action.Equals(right.Action);
}
