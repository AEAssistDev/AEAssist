using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>
/// 诊断用策略宿主：决策规则与 <see cref="LearnedPolicyRotationHost"/> 逐条相同（合法集、argmax 并列取小下标、
/// NONE 仅 oGCD 车道、目标与 WeaveTiming.Asap），额外提供（a）特征维置零（Q3 消融，训练与闭环同步置零）
/// （b）按 <see cref="BardAction"/> 统计施放意图次数（Q1）。生产与 p2-train / p2-dagger 路径不引用本类。
/// </summary>
public sealed class P2DiagPolicyHost : IRotationCallbackHost
{
    /// <summary>GCD 车道解析键（与生产宿主相同）。</summary>
    public const string GcdKey = "Gcd:p2";

    /// <summary>oGCD 车道解析键（与生产宿主相同）。</summary>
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
    private readonly int[] _maskDims;
    private readonly Dictionary<BardAction, int> _casts = new();

    /// <summary>构造。<paramref name="maskDims"/> 为需置零的特征维（null 或空 = 不消融）。</summary>
    public P2DiagPolicyHost(
        SimulatedCombatWorld world,
        LearnedPolicyModel model,
        LearnedPolicyCandidateVocabulary vocabulary,
        Func<long, LearnedLabelCutContext> contextAt,
        int[]? maskDims)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _vocabulary = vocabulary ?? throw new ArgumentNullException(nameof(vocabulary));
        _contextAt = contextAt ?? throw new ArgumentNullException(nameof(contextAt));
        _maskDims = maskDims ?? [];
    }

    /// <summary>GCD 车道做出的动作意图次数。</summary>
    public int GcdActions { get; private set; }

    /// <summary>oGCD 车道做出的动作意图次数。</summary>
    public int OgcdActions { get; private set; }

    /// <summary>oGCD 车道选中 NONE 的次数。</summary>
    public int NoneChoices { get; private set; }

    /// <summary>按动作统计的施放意图次数（GCD 与 oGCD 合计）。</summary>
    public IReadOnlyDictionary<BardAction, int> Casts => _casts;

    /// <inheritdoc />
    public string Name => "p2-diag learned policy (feature-mask / per-action tally)";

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

    // 与 LearnedPolicyRotationHost.Legal 相同的合法集定义。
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

    // 与 LearnedPolicyRotationHost.Decide 相同，唯一差别：特征维置零，并记录施放意图。
    private ResolverResult Decide(Pi0Lane lane)
    {
        var legal = Legal(lane);
        if (legal.Length == 0)
            return ResolverResult.NoDecision;

        var now = (long)_world.MonotonicTimeMs;
        var snapshot = LearnedLabelSnapshotReader.Read(_world, now, _contextAt(now));
        var features = LearnedFeatureVector.Build(snapshot);
        foreach (var dim in _maskDims)
            features[dim] = 0f;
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
        _casts[chosen] = _casts.GetValueOrDefault(chosen) + 1;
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

