using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// 贪心基线宿主（不训练）：每次 <see cref="Resolve"/> 取当前世界就绪的合法候选（<see cref="Pi0Candidates.MaskFor"/>），
/// 按 <see cref="LearnedGreedyScorer"/> 的即时威力打分：GCD 车道取最高；oGCD 车道最优 ≤ 0（或无候选）选 NONE。
/// 资源按现状即时使用，不积攒、不溢出预测、不做爆发规划。AoE 按 <see cref="AoeHandling.SingleTargetUniform"/> 单体结算；
/// ≥3 目标替换规则本次不生效（闭环 targets=1）。
/// </summary>
public sealed class LearnedGreedyRoutineHost : IRotationCallbackHost
{
    /// <summary>GCD 车道的解析键。</summary>
    public const string GcdKey = "Gcd:greedy";

    /// <summary>oGCD 车道的解析键。</summary>
    public const string OgcdKey = "Ogcd:greedy";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly SimulatedCombatWorld _world;
    private readonly Dictionary<uint, int> _castsByGameId = new();

    /// <summary>构造：world 为本场世界。</summary>
    public LearnedGreedyRoutineHost(SimulatedCombatWorld world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
    }

    /// <summary>GCD 车道做出的动作次数。</summary>
    public int GcdActions { get; private set; }

    /// <summary>oGCD 车道做出的动作次数。</summary>
    public int OgcdActions { get; private set; }

    /// <summary>oGCD 车道选中 NONE 的次数（最优收益 ≤ 0 或无候选）。</summary>
    public int NoneChoices { get; private set; }

    /// <summary>按游戏动作 id 统计的提交次数（只含提交给宿主的动作）。</summary>
    public IReadOnlyDictionary<uint, int> CastsByGameId => _castsByGameId;

    /// <inheritdoc />
    public string Name => "greedy baseline (immediate potency, no training)";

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

    // 当前车道的合法候选（就绪 + 车道一致 + AoE 单体口径）及其即时收益。
    private List<(BardAction Action, float Value)> Candidates(Pi0Lane lane)
    {
        var mask = Pi0Candidates.MaskFor(_world, lane);
        var inputs = LearnedGreedyWorldReader.Read(_world);
        var list = new List<(BardAction Action, float Value)>();
        for (var index = 0; index < BardActions.Count; index++)
        {
            if ((mask & Pi0Candidates.Bit(index)) == 0)
                continue;
            var action = (BardAction)index;
            list.Add((action, LearnedGreedyScorer.ValueOf(action, in inputs)));
        }

        return list;
    }

    private ResolverResult Decide(Pi0Lane lane)
    {
        var candidates = Candidates(lane);
        if (lane == Pi0Lane.Gcd)
        {
            var gcd = LearnedGreedyScorer.PickGcd(candidates);
            return gcd is { } gcdAction ? Submit(gcdAction, lane) : ResolverResult.NoDecision;
        }

        var ogcd = LearnedGreedyScorer.PickOgcd(candidates);
        if (ogcd is not { } ogcdAction)
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
        }

        return Submit(ogcdAction, lane);
    }

    // 把选中的动作翻译成意图：敌对动作锁当前目标，其余锁自己（与 LearnedPolicyRotationHost 同口径）。
    private ResolverResult Submit(BardAction chosen, Pi0Lane lane)
    {
        ref readonly var definition = ref BardActions.Of(chosen);
        var target = definition.Target == ActionTargetCompatibility.Hostile
            ? ActionTarget.CurrentTarget
            : ActionTarget.Self;
        if (Pi0Candidates.TryGameId(chosen, out var gameId))
            _castsByGameId[gameId] = _castsByGameId.GetValueOrDefault(gameId) + 1;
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

