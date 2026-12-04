using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 只观察不改行为的策略装饰器：GCD 车道上每一次真的定下了 GCD 的求值，原样透传选择，同时抄一份状态与候选域。
/// <para>一个 GCD 槽只留一行（同一毫秒的重复求值丢掉、没出手的帧丢掉、域为空的帧没有可读的账）。域里没有伶牙俐齿的
/// 那一拍也留（<see cref="DotRefreshPoint.IronJawsIndex"/> 为 −1）：这张账要看的不只是「给了 Iron Jaws 时账怎么算」，
/// 还有「为什么这一拍没给」——窗内 Iron Jaws 压根不在域里，本身就是结论。</para>
/// <para>包一层之后决策序列与不包时必须逐位相同。</para>
/// </summary>
internal sealed class DotRefreshRecorder : IPolicyProvider
{
    private readonly IPolicyProvider _inner;

    private readonly List<DotRefreshPoint> _points = new();

    private readonly long _partyWindowStartMs;

    private readonly Func<bool> _potionActive;

    private int _gcdCalls;

    private long _lastKeptNowMs = long.MinValue;

    /// <summary>构造：<paramref name="inner"/> 是真正的选择规则（生产默认的 <see cref="GreedyPolicy"/>）；<paramref name="potionActive"/> 读策略当前药水状态。</summary>
    internal DotRefreshRecorder(IPolicyProvider inner, long partyWindowStartMs, Func<bool> potionActive)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _partyWindowStartMs = partyWindowStartMs;
        _potionActive = potionActive ?? throw new ArgumentNullException(nameof(potionActive));
    }

    /// <summary>按发生顺序记录的决策点。</summary>
    internal IReadOnlyList<DotRefreshPoint> Points => _points;

    /// <summary>被问过多少拍（用于判定某一拍是不是策略给的）。</summary>
    internal int GcdCalls => _gcdCalls;

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        if (lane != PlanActionKind.Gcd)
            return _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        _gcdCalls++;
        var selected = _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        // 「这一拍真的定了一个 GCD」才算决策点：没出手的帧只是询问，不是账上的一次选择。
        if (!selected || !state.IsGcdReady || state.NowMs == _lastKeptNowMs || candidates.Length == 0)
            return selected;

        var jawsIndex = -1;
        var chosenIndex = -1;
        var catalogs = new BardAction[candidates.Length];
        var gains = new float[candidates.Length];
        for (var index = 0; index < candidates.Length; index++)
        {
            catalogs[index] = candidates[index].Catalog;
            gains[index] = candidates[index].Gain;
            if (jawsIndex < 0 && candidates[index].Catalog == BardAction.IronJaws)
                jawsIndex = index;
            if (chosenIndex < 0 && candidates[index].Catalog == choice.Catalog)
                chosenIndex = index;
        }

        _lastKeptNowMs = state.NowMs;
        _points.Add(new DotRefreshPoint
        {
            NowMs = state.NowMs,
            State = state,
            DomainCaptured = true,
            Catalogs = catalogs,
            Gains = gains,
            SelectedIndex = chosenIndex,
            IronJawsIndex = jawsIndex,
            Pick = choice.Catalog,
            Gate = "policy",
            GcdReady = state.IsGcdReady,
            GcdRemainingMs = state.GcdRemainingMs,
            PartyWindowStartMs = _partyWindowStartMs,
            HasPotionBuff = _potionActive(),
        });
        return selected;
    }
}
