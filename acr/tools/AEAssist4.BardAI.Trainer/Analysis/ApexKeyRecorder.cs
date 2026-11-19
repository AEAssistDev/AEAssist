using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条**带状态键**的决策记录。<see cref="RecordingPolicy"/> 只记候选域与选中项，
/// 记不下"当时的状态键"——<see cref="PlannerState"/> 是 <c>in</c> 参数、只在策略内部可见，
/// 所以键必须在策略内部当场算完再记。
/// </summary>
internal sealed class ApexKeyRecord
{
    /// <summary>车道。</summary>
    public PlanActionKind Lane { get; init; }

    /// <summary>车道内调用序号（不是施放号）。</summary>
    public int LaneIndex { get; init; }

    /// <summary>决策时刻。</summary>
    public long NowMs { get; init; }

    /// <summary>完整状态键。</summary>
    public string Key { get; init; } = "";

    /// <summary>粗状态键。</summary>
    public string CoarseKey { get; init; } = "";

    /// <summary>候选域。</summary>
    public GreedyCandidate[] Candidates { get; init; } = [];

    /// <summary>内层策略选中的下标（-1 = 没选）。</summary>
    public int SelectedIndex { get; init; }

    /// <summary>投影说在爆发窗内。</summary>
    public bool InBurstWindow { get; init; }

    /// <summary>投影说爆发窗已知。</summary>
    public bool BurstWindowKnown { get; init; }

    /// <summary>域里是否有绝峰箭/爆裂箭。</summary>
    public bool TouchesApexOrBlast => ApexTableKey.TouchesApexOrBlast(Candidates);

    /// <summary>选中的候选；没选时为 null。</summary>
    public GreedyCandidate? Selected => SelectedIndex >= 0 && SelectedIndex < Candidates.Length ? Candidates[SelectedIndex] : null;
}

/// <summary>
/// 只读装饰器：透传内层选择，同时把每次决策的**状态键**记下来。**不改变任何行为**
/// （与 <see cref="RecordingPolicy"/> 同一条纪律：只观察）。
/// </summary>
internal sealed class ApexKeyRecorder : IPolicyProvider
{
    private readonly IPolicyProvider _inner;
    private readonly BattlePhaseTable _phase;
    private readonly List<ApexKeyRecord> _records;
    private readonly int[] _laneCounts = new int[8];

    /// <summary>构造；<paramref name="capacity"/> 只是预分配，不截断。</summary>
    public ApexKeyRecorder(IPolicyProvider inner, BattlePhaseTable phase, int capacity = 65_536)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _phase = phase ?? throw new ArgumentNullException(nameof(phase));
        _records = new List<ApexKeyRecord>(capacity);
    }

    /// <summary>按发生顺序记录的全部决策。</summary>
    public IReadOnlyList<ApexKeyRecord> Records => _records;

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        var selected = _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        // 与 RecordingPolicy 同一口径：只记"有东西可挑"的调用（空域不是决策点）。
        if (candidates.Length > 0)
        {
            var laneIndex = _laneCounts[(int)lane]++;
            _records.Add(new ApexKeyRecord
            {
                Lane = lane,
                LaneIndex = laneIndex,
                NowMs = state.NowMs,
                Key = ApexTableKey.Full(in state, _phase),
                CoarseKey = ApexTableKey.Coarse(in state, _phase),
                Candidates = candidates.ToArray(),
                SelectedIndex = selected ? IndexOf(candidates, choice) : -1,
                InBurstWindow = state.InBurstWindow,
                BurstWindowKnown = state.BurstWindowKnown,
            });
        }

        return selected;
    }

    // 选中项在域里的下标（内层返回的 choice 是域元素的拷贝，按完整身份回查）。
    private static int IndexOf(ReadOnlySpan<GreedyCandidate> candidates, in GreedyCandidate choice)
    {
        for (var index = 0; index < candidates.Length; index++)
        {
            if (candidates[index].Catalog == choice.Catalog && candidates[index].Action.Equals(choice.Action))
                return index;
        }

        return -1;
    }
}

/// <summary>
/// 把 GCD 车道的逐帧记录折成**施放段**：相邻记录的间隔 ≥ <see cref="CastGapMs"/> 就换下一段。
///
/// <para>
/// 段尾那次调用才是生效的那一次（宿主在冷却期间反复问同一个决定，直到某一次真的交出去），
/// 所以段的**状态键与候选域取段尾记录**，而段的起始时刻取**段首记录**——三槽穷举从那里开始钉。
/// </para>
/// </summary>
internal sealed class ApexCastSegment
{
    /// <summary>切段阈值（毫秒），与 <see cref="SequencePolicy.CastGapMs"/> 同一个数。</summary>
    internal const long CastGapMs = SequencePolicy.CastGapMs;

    /// <summary>段序号（从 0 开始，即"施放号"）。</summary>
    public int Index { get; init; }

    /// <summary>段首记录的决策时刻（三槽穷举的起点）。</summary>
    public long FirstAtMs { get; init; }

    /// <summary>段尾记录的决策时刻（生效的那一次）。</summary>
    public long LastAtMs { get; init; }

    /// <summary>段尾的状态键。</summary>
    public string Key { get; init; } = "";

    /// <summary>段尾的粗状态键。</summary>
    public string CoarseKey { get; init; } = "";

    /// <summary>段尾的候选域。</summary>
    public GreedyCandidate[] Candidates { get; init; } = [];

    /// <summary>段尾内层选中的下标。</summary>
    public int SelectedIndex { get; init; }

    /// <summary>段尾域里是否有绝峰箭/爆裂箭。</summary>
    public bool TouchesApexOrBlast { get; init; }

    /// <summary>段尾投影说在爆发窗内（分类要用；与 <see cref="ApexKeyRecord.InBurstWindow"/> 同一来源）。</summary>
    public bool InBurstWindow { get; init; }

    /// <summary>选中的候选；没选时为 null。</summary>
    public GreedyCandidate? Selected => SelectedIndex >= 0 && SelectedIndex < Candidates.Length ? Candidates[SelectedIndex] : null;

    /// <summary>把 GCD 车道记录折成施放段。</summary>
    internal static IReadOnlyList<ApexCastSegment> Fold(IReadOnlyList<ApexKeyRecord> records)
    {
        var segments = new List<ApexCastSegment>();
        ApexKeyRecord? head = null;
        ApexKeyRecord? tail = null;
        foreach (var record in records)
        {
            if (record.Lane != PlanActionKind.Gcd || record.Candidates.Length == 0)
                continue;

            if (head is null)
            {
                head = record;
                tail = record;
                continue;
            }

            if (record.NowMs - tail!.NowMs >= CastGapMs)
            {
                segments.Add(Build(segments.Count, head, tail));
                head = record;
            }

            tail = record;
        }

        if (head is not null && tail is not null)
            segments.Add(Build(segments.Count, head, tail));

        return segments;
    }

    private static ApexCastSegment Build(int index, ApexKeyRecord head, ApexKeyRecord tail) => new()
    {
        Index = index,
        FirstAtMs = head.NowMs,
        LastAtMs = tail.NowMs,
        Key = tail.Key,
        CoarseKey = tail.CoarseKey,
        Candidates = tail.Candidates,
        SelectedIndex = tail.SelectedIndex,
        TouchesApexOrBlast = tail.TouchesApexOrBlast,
        InBurstWindow = tail.InBurstWindow,
    };
}
