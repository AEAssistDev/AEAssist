using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>
/// 两层架构的 L1 宿主：世界帧 → <see cref="BardStateProjector"/> → <see cref="GreedyExecutor"/> → 意图。
///
/// <para>
/// 这是"动作层"的完整闭环：每次决策只把当帧观测投影成 <see cref="PlannerState"/>，把 L2 给的
/// <see cref="BardDirective"/> 与目录动作一起交给 L1，L1 用精确威力期望挑一条并翻译成意图。
/// 宿主不记任何决策历史——L1 是无状态纯函数，这里也不许替它记住上一帧。
/// </para>
/// <para>
/// G0 = 放行全开：<see cref="DirectiveProvider"/> 默认返回 <see cref="BardDirective.ReleaseEverything"/>，
/// 也就是"L2 不存在"的读数。G1/G2 换掉这个委托即可，宿主与 L1 一行不改。
/// </para>
/// </summary>
public sealed class TwoLayerRoutineHost : IRotationCallbackHost
{
    /// <summary>L2 指挥源：按状态给位图。按 <c>in</c> 传是因为 <see cref="PlannerState"/> 是大型结构体。</summary>
    public delegate BardDirective DirectiveSource(in PlannerState state, PlanActionKind lane);

    /// <summary>GCD 车道的解析键。</summary>
    public const string GcdKey = "Gcd:two-layer";

    /// <summary>oGCD 车道的解析键。</summary>
    public const string OgcdKey = "Ogcd:two-layer";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly SimulatedCombatWorld _world;
    private readonly BardObservation _observation = new();
    private readonly BardStateProjector _projector = new();
    private readonly BardPlanningKernel _kernel = new(long.MaxValue);
    private readonly GreedyCandidate[] _buffer = new GreedyCandidate[GreedyCandidates.Capacity];
    private readonly Dictionary<uint, int> _castsByGameId = new();

    private PlannerState _state;
    private long _projectedAtMs = long.MinValue;
    private BardDirective _lastDirective;

    /// <summary>构造：world 为本场世界。</summary>
    public TwoLayerRoutineHost(SimulatedCombatWorld world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _lastDirective = BardDirective.ReleaseEverything;
    }

    /// <summary>L2 的指挥来源。默认放行全开；G1/G2 换掉它，宿主其余部分不动。</summary>
    public DirectiveSource DirectiveProvider { get; set; } = static (in PlannerState _, PlanActionKind _) => BardDirective.ReleaseEverything;

    /// <summary>宿主使用的规划内核（模型侧构特征时要靠它枚举候选）。</summary>
    public BardPlanningKernel Kernel => _kernel;

    /// <summary>GCD 车道做出的动作次数。</summary>
    public int GcdActions { get; private set; }

    /// <summary>oGCD 车道做出的动作次数。</summary>
    public int OgcdActions { get; private set; }

    /// <summary>oGCD 车道选中 NONE 的次数（无候选或最优收益 ≤ 0）。</summary>
    public int NoneChoices { get; private set; }

    /// <summary>Fire 位取到的提交次数，按组计。</summary>
    public IReadOnlyDictionary<BardDirectiveGroup, int> FireSubmissions => _fireSubmissions;

    /// <summary>L2 指挥发生变化（位图与上一帧不同）的次数。</summary>
    public int DirectiveChanges { get; private set; }

    /// <summary>L1 选中的敌人不是投影目标表第一个（宿主会按当前目标提交）的次数。</summary>
    public int TargetFallbacks { get; private set; }

    /// <summary>投影报出的缺口种类数（每帧取本帧的 <see cref="BardStateProjector.ProjectionGaps"/> 计数）。</summary>
    public int ProjectionGapKinds { get; private set; }

    /// <summary>按游戏动作 id 统计的提交次数（只含提交给宿主的动作）。</summary>
    public IReadOnlyDictionary<uint, int> CastsByGameId => _castsByGameId;

    private readonly Dictionary<BardDirectiveGroup, int> _fireSubmissions = new();

    // 诊断用：每次 L1 决定提交时的（时刻、游戏动作 id、灵魂之声、诗心层数）。只给校准命令读，不进 KPI。
    private readonly List<(long AtMs, uint GameId, int SoulVoice, int Repertoire)> _decisionLog = new();

    /// <summary>诊断：L1 决定提交的逐发记录（时刻、游戏动作 id、决定时的灵魂之声与诗心层数）。</summary>
    public IReadOnlyList<(long AtMs, uint GameId, int SoulVoice, int Repertoire)> DecisionLog => _decisionLog;

    /// <inheritdoc />
    public string Name => "two-layer L1 (exact potency gain, no training)";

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
        if (resolverKey is not (GcdKey or OgcdKey))
            return ResolverResult.NoDecision;
        var lane = resolverKey == GcdKey ? PlanActionKind.Gcd : PlanActionKind.Ogcd;

        var state = Project(frame);
        var directive = DirectiveProvider(in state, lane);
        if (!directive.Equals(_lastDirective))
        {
            DirectiveChanges++;
            _lastDirective = directive;
        }

        if (!GreedyExecutor.TryChoose(_kernel, in state, in directive, lane, _buffer, out var choice, out _))
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
        }

        // 投影里只有当前目标排在敌人表第一；L1 选了别的敌人时宿主仍按当前目标提交，必须如实计数。
        if (choice.Action.Target.IsEnemy
            && state.EnemyCount > 0
            && !choice.Action.Target.Enemy.Equals(state.Enemies[0].Identity))
            TargetFallbacks++;

        return Submit(in choice, lane);
    }

    // 同一帧两条车道共用一次观测与投影：`BardObservation` 按帧时刻缓存，重复刷新是 no-op。
    private PlannerState Project(ICombatFrame frame)
    {
        _observation.Refresh(frame);
        var now = _observation.State.NowMs;
        if (now == _projectedAtMs)
            return _state;

        _state = _projector.Project(_kernel, _observation, frame);
        _projectedAtMs = now;
        ProjectionGapKinds = _projector.ProjectionGaps.Count;

        return _state;
    }

    // 把 L1 的选择翻译成意图：敌对动作锁当前目标，其余锁自己（与既有贪心基线同口径）。
    private ResolverResult Submit(in GreedyCandidate choice, PlanActionKind lane)
    {
        ref readonly var definition = ref BardActions.Of(choice.Catalog);
        var target = definition.Target == ActionTargetCompatibility.Hostile
            ? ActionTarget.CurrentTarget
            : ActionTarget.Self;

        if (choice.IsFire)
        {
            var group = BardDirectiveGroups.GroupOf(choice.Action.ActionId);
            _fireSubmissions[group] = _fireSubmissions.GetValueOrDefault(group) + 1;
        }

        if (Pi0Candidates.TryGameId(choice.Catalog, out var gameId))
        {
            _castsByGameId[gameId] = _castsByGameId.GetValueOrDefault(gameId) + 1;
            _decisionLog.Add((_world.MonotonicTimeMs, gameId, _world.SoulVoice, _world.Repertoire));
        }

        if (lane is PlanActionKind.Gcd)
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


