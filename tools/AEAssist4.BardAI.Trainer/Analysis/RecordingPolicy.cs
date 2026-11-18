using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 只观察不改行为的策略装饰器：把每一格的候选域、选中项与状态快照记下来，选择结果原样透传。
///
/// <para>
/// 它包住的是默认的 <see cref="GreedyPolicy"/>；包一层之后决策序列必须与不包时逐位相同，
/// 这一点由 <see cref="DeviationExperiment"/> 在每次测量前用两遍基线自证。
/// </para>
/// </summary>
internal sealed class RecordingPolicy : IPolicyProvider
{
    // 车道槽位数取 PlanActionKind 的取值个数；未知车道不会进宿主，但数组仍按枚举上界开。
    private const int LaneSlots = 5;

    private readonly IPolicyProvider _inner;
    private readonly int[] _counts = new int[LaneSlots];
    private readonly List<DecisionRecord> _records;

    /// <summary>构造：<paramref name="inner"/> 是真正的选择规则。</summary>
    public RecordingPolicy(IPolicyProvider inner, int capacity = 4096)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _records = new List<DecisionRecord>(capacity);
    }

    /// <summary>按发生顺序记录的决策点。</summary>
    public IReadOnlyList<DecisionRecord> Records => _records;

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        var accepted = _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        // 只把「域非空」的调用当成一个决策点：空域调用不是决策，计进序号只会把序号撑到几万。
        // 注意这仍**不是**施放序号：GCD 车道每帧都有域，一次 GCD 会留下上百条记录，
        // 按施放取点的一方要自己用 DecisionRecord.GcdReady 折叠。
        if (candidates.Length == 0)
            return accepted;

        var index = _counts[(int)lane]++;
        // ReadOnlySpan 不能存进列表：复制一份，决策点之后与它无关。
        var domain = candidates.ToArray();
        var selected = accepted ? Find(domain, in choice) : -1;
        _records.Add(new DecisionRecord(
            lane,
            index,
            state.NowMs,
            state.InBurstWindow,
            state.BurstWindowKnown,
            domain,
            selected,
            state.IsGcdReady,
            state.GcdRemainingMs));
        return accepted;
    }

    // 按身份（目录动作 + 规划动作）找回内层选择落在域里的哪个下标。
    private static int Find(GreedyCandidate[] domain, in GreedyCandidate choice)
    {
        for (var index = 0; index < domain.Length; index++)
        {
            if (domain[index].Catalog == choice.Catalog && domain[index].Action.Equals(choice.Action))
                return index;
        }

        return -1;
    }
}
