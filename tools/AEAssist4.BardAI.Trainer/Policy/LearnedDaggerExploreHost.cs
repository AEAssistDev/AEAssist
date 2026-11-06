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
/// P2-d 一轮 DAgger 的探索宿主：与 <see cref="LearnedPolicyRotationHost"/> 同一套合法候选与执行方式，
/// 但偏离采用 **ε-贪心（ε 以整百分比给出，固定种子）**：每次决策以 ε 概率在合法候选上均匀随机选择，否则 argmax。
/// 偏离不经过任何手写门；NONE 也可被随机选中（NONE 只在 oGCD 车道合法）。
/// 提交决策点（非 NONE）记录快照特征；NONE 决策点只计数（数量过大，不逐个存）。
/// </summary>
public sealed class LearnedDaggerExploreHost : IRotationCallbackHost
{
    /// <summary>GCD 车道的解析键（与 P2-c 宿主同名，便于对照）。</summary>
    public const string GcdKey = "Gcd:p2d";

    /// <summary>oGCD 车道的解析键。</summary>
    public const string OgcdKey = "Ogcd:p2d";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly SimulatedCombatWorld _world;
    private readonly LearnedPolicyModel _model;
    private readonly LearnedPolicyCandidateVocabulary _vocabulary;
    private readonly Func<long, LearnedLabelCutContext> _contextAt;
    private readonly int _epsilonPercent;
    private readonly LearnedScenarioRandom _random;
    private readonly List<LearnedDaggerDecisionRecord> _decisions = [];

    /// <summary>构造：world 为本副本世界；epsilonPercent 为 ε 的百分比；exploreSeed 为偏离随机源的固定种子。</summary>
    public LearnedDaggerExploreHost(
        SimulatedCombatWorld world,
        LearnedPolicyModel model,
        LearnedPolicyCandidateVocabulary vocabulary,
        Func<long, LearnedLabelCutContext> contextAt,
        int epsilonPercent,
        ulong exploreSeed)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _vocabulary = vocabulary ?? throw new ArgumentNullException(nameof(vocabulary));
        _contextAt = contextAt ?? throw new ArgumentNullException(nameof(contextAt));
        ArgumentOutOfRangeException.ThrowIfNegative(epsilonPercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(epsilonPercent, 100);
        _epsilonPercent = epsilonPercent;
        _random = new LearnedScenarioRandom(exploreSeed);
    }

    /// <summary>ε 随机偏离次数。</summary>
    public int EpsilonPicks { get; private set; }

    /// <summary>argmax（贪心）次数。</summary>
    public int GreedyPicks { get; private set; }

    /// <summary>NONE 选择次数（含 ε 随机选中 NONE）。</summary>
    public int NoneChoices { get; private set; }

    /// <summary>最近一次提交决策对应的目标标签（"boss" 或 "self"），供轨迹记录使用。</summary>
    public string PendingTarget { get; private set; } = "self";

    /// <summary>提交决策点的记录（按决策顺序）。</summary>
    public IReadOnlyList<LearnedDaggerDecisionRecord> Decisions => _decisions;

    /// <inheritdoc />
    public string Name => "p2d dagger exploration (epsilon-greedy)";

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

    // 当前车道的合法词表下标（升序）。与 LearnedPolicyRotationHost.Legal 同口径。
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

    // 一次决策：读快照 → ε-贪心选候选 → 执行（与策略宿主同一执行口径）。
    private ResolverResult Decide(Pi0Lane lane)
    {
        var legal = Legal(lane);
        if (legal.Length == 0)
            return ResolverResult.NoDecision;

        var now = (long)_world.MonotonicTimeMs;
        var snapshot = LearnedLabelSnapshotReader.Read(_world, now, _contextAt(now));
        var features = LearnedFeatureVector.Build(snapshot);
        var explored = _random.Percent(_epsilonPercent);
        int choice;
        if (explored)
        {
            EpsilonPicks++;
            choice = legal[_random.Next(legal.Length)];
        }
        else
        {
            GreedyPicks++;
            choice = _model.Argmax(features, legal);
        }

        var candidate = _vocabulary.Candidate(choice);
        if (candidate.Kind == LearnedCeilingCandidateKind.None)
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
        }

        if (!Pi0Candidates.TryActionOf(candidate.ActionId, out var chosen))
            return ResolverResult.NoDecision;
        ref readonly var definition = ref BardActions.Of(chosen);
        var hostile = definition.Target == ActionTargetCompatibility.Hostile;
        var target = hostile ? ActionTarget.CurrentTarget : ActionTarget.Self;
        PendingTarget = hostile ? "boss" : "self";
        _decisions.Add(new LearnedDaggerDecisionRecord(now, lane, features, choice, explored));
        if (lane == Pi0Lane.Gcd)
            return IntentBuild.Gcd(definition.Key, target);
        return IntentBuild.Ogcd(definition.Key, WeaveTiming.Asap, target);
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

