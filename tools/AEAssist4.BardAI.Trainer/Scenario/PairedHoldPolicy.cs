using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 候选域扣留装饰器：在把候选交给被装饰的策略之前，按 <see cref="HoldRule"/> 剔掉几个动作。
///
/// <para>
/// 为什么是装饰器而不是改生产包：要判的是「扣住某一发」这一条**假设**，判完可能仍要撤销，
/// 所以它不该进 <c>BardPruneRules</c> 的 ledger，也不该改 <see cref="IPolicyProvider"/> 的语义。
/// 装饰器只削候选域，选择仍交给包自己的策略——本类型因此能保住 `GreedyPolicy` 私有的
/// 约束集与软约束序（自己 new 一个 `GreedyPolicy` 会丢掉那份 <c>PlanConstraintSet</c>）。
/// </para>
/// <para>
/// <see cref="Removed"/> 是被剔掉的候选条数：它是"这轮实验到底生效了没有"的证据，
/// 空实验（一次都没剔）必须能在报告里读出来，而不是靠读数碰巧为零去猜。
/// </para>
/// </summary>
internal sealed class PairedHoldPolicy : IPolicyProvider
{
    private readonly IPolicyProvider _inner;
    private readonly BardScheduler _scheduler;
    private readonly int _burstHeadCount;
    private readonly uint[] _held;
    private readonly bool _always;
    private readonly GreedyCandidate[] _scratch = new GreedyCandidate[GreedyCandidates.Capacity];

    /// <summary>包住一条策略，按规则扣留候选。</summary>
    /// <param name="inner">真正做选择的策略（通常是 `RoutineHost` 自己的贪心）。</param>
    /// <param name="scheduler">排班器（读锚点与窗头进度）。</param>
    /// <param name="burstHeadCount">窗头件数（`BurstHead.Count`）。</param>
    /// <param name="rule">扣留规则。</param>
    public PairedHoldPolicy(IPolicyProvider inner, BardScheduler scheduler, int burstHeadCount, HoldRule rule)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(rule);

        if (rule.IsActive && rule.Mode == HoldMode.BurstHead && burstHeadCount <= 0)
        {
            throw new ArgumentException(
                "hold mode 'burst-head' needs a non-empty burst head, otherwise the rule never fires.",
                nameof(rule));
        }

        _inner = inner;
        _scheduler = scheduler;
        _burstHeadCount = burstHeadCount;
        _held = [.. rule.Actions];
        _always = rule.Mode == HoldMode.Always;
    }

    /// <summary>被剔出候选域的候选条数（整场累计）。</summary>
    public int Removed { get; private set; }

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        if (_held.Length == 0 || !IsOpen())
            return _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        var count = 0;
        foreach (var candidate in candidates)
        {
            if (IsHeld(candidate))
            {
                Removed++;
                continue;
            }

            if (count < _scratch.Length)
                _scratch[count++] = candidate;
        }

        return _inner.TrySelect(in state, _scratch.AsSpan(0, count), lane, in weave, out choice);
    }

    /// <summary>规则此刻是否生效：窗头没交齐（或整场生效）。</summary>
    private bool IsOpen()
    {
        if (_always)
            return true;
        return _scheduler.BurstAnchorMs != long.MinValue && _scheduler.BurstStepIndex < _burstHeadCount;
    }

    /// <summary>这条候选是不是被扣住的那几个动作（按规范 id 比，不按目录序号）。</summary>
    private bool IsHeld(in GreedyCandidate candidate)
    {
        var canonicalId = BardActions.Of(candidate.Catalog).CanonicalId;
        foreach (var actionId in _held)
        {
            if (actionId == canonicalId)
                return true;
        }

        return false;
    }
}
