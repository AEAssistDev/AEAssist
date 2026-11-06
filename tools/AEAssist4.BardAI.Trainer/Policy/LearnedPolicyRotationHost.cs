using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-c 学习策略闭环决策宿主：每次 <see cref="Resolve"/> 读出决策快照（<see cref="LearnedLabelSnapshotReader"/>），
/// 经 <see cref="LearnedFeatureVector"/> 构造 55 维特征，在当前车道的合法候选子集上做 argmax。
/// 合法候选 = 词表中（a）NONE（仅 oGCD 车道）或（b）动作的 Kind 与车道一致、模拟世界中就绪的动作。
/// 同一动作的多个词表键（Reference / Timing / Delay）执行结果相同，argmax 自然取其中分数最高者。
/// 时机偏移（Timing 的 500 ms）闭环中未实现，按立即施放执行（见报告 deviations）。
/// </summary>
public sealed class LearnedPolicyRotationHost : IRotationCallbackHost
{
    /// <summary>GCD 车道的解析键。</summary>
    public const string GcdKey = "Gcd:p2";

    /// <summary>oGCD 车道的解析键。</summary>
    public const string OgcdKey = "Ogcd:p2";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly SimulatedCombatWorld _world;
    private readonly LearnedPolicyModel _model;
    private readonly LearnedPolicyCandidateVocabulary _vocabulary;
    private readonly Func<long, LearnedLabelCutContext> _contextAt;

    /// <summary>构造：world 为本场世界；contextAt 给出时刻 t 的窗口与剩余 GCD 上下文。</summary>
    public LearnedPolicyRotationHost(
        SimulatedCombatWorld world,
        LearnedPolicyModel model,
        LearnedPolicyCandidateVocabulary vocabulary,
        Func<long, LearnedLabelCutContext> contextAt)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _vocabulary = vocabulary ?? throw new ArgumentNullException(nameof(vocabulary));
        _contextAt = contextAt ?? throw new ArgumentNullException(nameof(contextAt));
    }

    /// <summary>GCD 车道做出的动作次数。</summary>
    public int GcdActions { get; private set; }

    /// <summary>oGCD 车道做出的动作次数。</summary>
    public int OgcdActions { get; private set; }

    /// <summary>oGCD 车道选中 NONE 的次数。</summary>
    public int NoneChoices { get; private set; }

    /// <inheritdoc />
    public string Name => "p2 learned policy (regret-weighted softmax)";

    /// <inheritdoc />
    public string Author => "AEAssist4";

    /// <inheritdoc />
    public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

    /// <inheritdoc />
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

    /// <inheritdoc />
    public ActionCatalog ActionCatalog => BardActions.Catalog;

    /// <inheritdoc />
    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
    {
        return resolverKey switch
        {
            GcdKey => Decide(Pi0Lane.Gcd),
            OgcdKey => Decide(Pi0Lane.Ogcd),
            _ => ResolverResult.NoDecision,
        };
    }

    // 当前车道的合法词表下标（升序，保证 argmax 并列取小下标的确定性）。
    private int[] Legal(Pi0Lane lane)
    {
        var want = lane == Pi0Lane.Gcd ? ActionKind.Gcd : ActionKind.Ogcd;
        var legal = new List<int>();
        for (var index = 0; index < _vocabulary.Count; index++)
        {
            var candidate = _vocabulary.Candidate(index);
            if (candidate.Kind == LearnedCeilingCandidateKind.None)
            {
                if (lane == Pi0Lane.Ogcd)
                    legal.Add(index);
                continue;
            }

            if (!Pi0Candidates.TryActionOf(candidate.ActionId, out var action))
                continue;
            ref readonly var definition = ref BardActions.Of(action);
            if (definition.Kind != want)
                continue;
            if (!Pi0Candidates.TryGameId(action, out var gameId) || !_world.IsReady(gameId))
                continue;
            legal.Add(index);
        }

        return legal.ToArray();
    }

    private ResolverResult Decide(Pi0Lane lane)
    {
        var legal = Legal(lane);
        if (legal.Length == 0)
            return ResolverResult.NoDecision;

        var now = (long)_world.MonotonicTimeMs;
        var snapshot = LearnedLabelSnapshotReader.Read(_world, now, _contextAt(now));
        var features = LearnedFeatureVector.Build(snapshot);
        var choice = _model.Argmax(features, legal);
        var candidate = _vocabulary.Candidate(choice);
        if (candidate.Kind == LearnedCeilingCandidateKind.None)
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
        }

        if (!Pi0Candidates.TryActionOf(candidate.ActionId, out var chosen))
            return ResolverResult.NoDecision;
        ref readonly var definition = ref BardActions.Of(chosen);
        var target = definition.Target == ActionTargetCompatibility.Hostile
            ? ActionTarget.CurrentTarget
            : ActionTarget.Self;
        if (lane == Pi0Lane.Gcd)
        {
            GcdActions++;
            return IntentBuild.Gcd(definition.Key, target);
        }

        OgcdActions++;
        return IntentBuild.Ogcd(definition.Key, WeaveTiming.Asap, target);
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

