using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 把 <see cref="PolicyRotationHost"/> 包一层：只为抓到「策略没被问过、但这一拍交出了续期」的两类决策点
/// （<see cref="BardSafetyPolicy"/> 的强制续期、窗尾排班续期）。它们在生产里先于 <c>_policy.TrySelect</c>
/// 决定，策略装饰器看不见，而这张账要的是**全部**续期决策点。
/// <para>判据是三条计数器的当拍增量：被问过（<see cref="DotRefreshRecorder.GcdCalls"/>）就不归这里；
/// 没交出去（<see cref="BardPolicy.SubmissionHandedOut"/> 没涨）也不是决策。</para>
/// </summary>
internal sealed class DotRefreshProbeHost : IRotationCallbackHost
{
    private readonly PolicyRotationHost _inner;

    private readonly BardPolicy _policy;

    private readonly DotRefreshRecorder _recorder;

    private readonly List<DotRefreshPoint> _points;

    private readonly long _partyWindowStartMs;

    /// <summary>构造。</summary>
    /// <param name="inner">真正的 rotation 回调面（生产装配同一个 <paramref name="policy"/>）。</param>
    /// <param name="policy">这一场的策略。</param>
    /// <param name="recorder">同一场的策略装饰器（用来判定「被问过」）。</param>
    /// <param name="points">这些强制/排班决策点写进哪一份列表。</param>
    /// <param name="partyWindowStartMs">这一场策略侧用的支援窗起点。</param>
    internal DotRefreshProbeHost(
        PolicyRotationHost inner,
        BardPolicy policy,
        DotRefreshRecorder recorder,
        List<DotRefreshPoint> points,
        long partyWindowStartMs)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
        _points = points ?? throw new ArgumentNullException(nameof(points));
        _partyWindowStartMs = partyWindowStartMs;
    }

    /// <inheritdoc />
    public string Name => _inner.Name;

    /// <inheritdoc />
    public string Author => _inner.Author;

    /// <inheritdoc />
    public IReadOnlyList<JobId> SupportedJobs => _inner.SupportedJobs;

    /// <inheritdoc />
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => _inner.ResolverRegistrations;

    /// <inheritdoc />
    public IReadOnlyList<PlanDefinition> Plans => _inner.Plans;

    /// <inheritdoc />
    public ActionCatalog ActionCatalog => _inner.ActionCatalog;

    /// <inheritdoc />
    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
    {
        if (!string.Equals(resolverKey, PolicyRotationHost.GcdKey, StringComparison.Ordinal))
            return _inner.Resolve(frame, resolverKey, epoch);

        var callsBefore = _recorder.GcdCalls;
        var overridesBefore = _policy.IronJawsOverrides;
        var submittedBefore = _policy.SubmissionHandedOut;
        var result = _inner.Resolve(frame, resolverKey, epoch);


        if (_recorder.GcdCalls != callsBefore || _policy.SubmissionHandedOut == submittedBefore)
            return result;

        var pick = _policy.LastGcd;
        if (pick is not (BardAction.IronJaws or BardAction.CausticBite or BardAction.Stormbite))
            return result;

        var state = _policy.CurrentPlannerState;
        _points.Add(new DotRefreshPoint
        {
            NowMs = state.NowMs,
            State = state,
            DomainCaptured = false,
            Catalogs = [],
            Gains = [],
            SelectedIndex = -1,
            IronJawsIndex = -1,
            Pick = pick,
            Gate = _policy.IronJawsOverrides != overridesBefore ? "safety" : "scheduled",
            GcdReady = state.IsGcdReady,
            GcdRemainingMs = state.GcdRemainingMs,
            PartyWindowStartMs = _partyWindowStartMs,
            HasPotionBuff = _policy.HasPotionBuff,
        });
        return result;
    }

    /// <inheritdoc />
    public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) =>
        _inner.AdvancePlan(frame, epoch, invocation);

    /// <inheritdoc />
    public void Dispose() => _inner.Dispose();
}
