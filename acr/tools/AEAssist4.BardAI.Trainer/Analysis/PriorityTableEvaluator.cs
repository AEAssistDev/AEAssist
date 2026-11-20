using System.Globalization;

using AEAssist.ACR.BardAI.Decision;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一条 dev 副本的坐标：集名 + 副本 rank。</summary>
/// <param name="Set">集名。</param>
/// <param name="Rank">副本 rank（1 起）。</param>
internal readonly record struct PriorityDevCopy(string Set, int Rank)
{
    /// <inheritdoc />
    public override string ToString() => FormattableString.Invariant($"{Set}#{Rank}");
}

/// <summary>加载好的一条 dev 副本：parse 对象与它那套尺子（`Bind` 会就地回填落点，所以每次重放前都要重新绑）。</summary>
/// <param name="Set">集名。</param>
/// <param name="Rank">副本 rank。</param>
/// <param name="Parse">参考序列。</param>
/// <param name="Source">这一集的尺子来源。</param>
internal sealed record PriorityDevReplica(string Set, int Rank, FflogsReferenceSequence Parse, LandscapeSource Source);

/// <summary>一个集上的配对读数：复用 <see cref="SearchEval"/>（同一套 G1–G3 判决面），另加期望伤害的 Δ。</summary>
/// <param name="Set">集名。</param>
/// <param name="Eval">配对读数（候选 = 表策略，对手 = 贪心基线）。</param>
/// <param name="ExpectedDelta">逐副本 Δ期望伤害（`PolicyExpectedDamage`）的摘要。</param>
/// <param name="ReplayStats">
/// 候选侧的表执行账（命中 / 桶缺失 / 候选缺失）。它回答"表到底被用上了没有"——
/// 一张学得很好但桶缺失率极高的表，Δ 不能归因给表。
/// </param>
internal sealed record PrioritySetEval(
    string Set,
    SearchEval Eval,
    PairedDelta ExpectedDelta,
    PriorityReplayStats ReplayStats);

/// <summary>
/// 表策略的配对重放器：镜像 <see cref="PairedScenarioCommand.RunOne"/>，但候选侧的动作来源是
/// <see cref="PriorityTablePolicy"/>（构造时用 `policyFactory` 注入）。
///
/// <para>
/// 两条口径与 `eval scenario --paired` 完全一致：同一 parse 上两侧先后跑、参考侧威力必须逐位相等、
/// 集与尺子走同一套 `--landscape` 解析。所以学习期接受的 Δ 与验收期的 20 副本读数用的是同一把尺子，
/// 不存在"训练时一个数、验收时另一个数"。
/// </para>
/// <para>
/// 本类不持有跨副本状态：并发只在副本之间（<see cref="ReplicaReplay.Run"/>），学习期的记录与统计由调用方串行维护。
/// </para>
/// </summary>
internal sealed class PriorityTableEvaluator
{
    private readonly string _dataRoot;
    private readonly PolicyAssembly _assembly;
    private readonly BardConstraintProfile _profile;
    private readonly BardConstraintProfile _candidateProfile;
    private readonly long? _windowMs;
    private readonly int? _stepMs;
    private readonly Action<RoutineHost>? _inspect;

    /// <summary>构造。</summary>
    /// <param name="dataRoot">参考序列数据根（绝对路径）。</param>
    /// <param name="assembly">两侧共用的装配（默认排班 + 默认标量）。</param>
    /// <param name="profile">基线侧（生产贪心）的约束档。</param>
    /// <param name="candidateProfile">候选侧（表策略）的约束档；`hard+order` = 关掉启发式裁剪的纯合法集。</param>
    /// <param name="windowMs">窗口；null = 整场。</param>
    /// <param name="stepMs">步长；null = 生产口径。</param>
    /// <param name="inspect">每次重放后把宿主交给它（观测宿主实际生效的约束档 / 策略）；null = 不观测，生产路径不传。</param>
    public PriorityTableEvaluator(
        string dataRoot,
        PolicyAssembly assembly,
        BardConstraintProfile profile,
        BardConstraintProfile candidateProfile,
        long? windowMs = null,
        int? stepMs = null,
        Action<RoutineHost>? inspect = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _dataRoot = dataRoot;
        _assembly = assembly ?? throw new ArgumentNullException(nameof(assembly));
        _profile = profile;
        _candidateProfile = candidateProfile;
        _windowMs = windowMs;
        _stepMs = stepMs;
        _inspect = inspect;
    }

    /// <summary>基线侧（生产贪心）的约束档。</summary>
    public BardConstraintProfile Profile => _profile;

    /// <summary>候选侧（表策略）的约束档。</summary>
    public BardConstraintProfile CandidateProfile => _candidateProfile;

    /// <summary>按坐标把 dev 副本读出来（缺一条都直接失败，不许静默缩小 dev 集）。</summary>
    /// <param name="copies">要哪几条。</param>
    /// <param name="landscape">`--landscape` 的值。</param>
    public IReadOnlyList<PriorityDevReplica> LoadDev(IReadOnlyList<PriorityDevCopy> copies, string landscape)
    {
        ArgumentNullException.ThrowIfNull(copies);
        ArgumentException.ThrowIfNullOrWhiteSpace(landscape);

        var replicas = new List<PriorityDevReplica>(copies.Count);
        foreach (var copy in copies)
        {
            var parses = ScenarioEvalCommand.LoadParses(_dataRoot, copy.Set);
            if (parses.Count == 0)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"set '{copy.Set}' has no parses under {RepositoryPath.Display(_dataRoot)}."));
            }

            var parse = parses.FirstOrDefault(candidate => candidate.Rank == copy.Rank)
                ?? throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"set '{copy.Set}' has no replica ranked {copy.Rank}."));

            replicas.Add(new PriorityDevReplica(copy.Set, copy.Rank, parse, LandscapeSource.Resolve(copy.Set, landscape)));
        }

        return replicas;
    }

    /// <summary>跑一条 dev 副本：表为 null 就是基线（贪心），给了表就用表策略；可选把决策点记下来。</summary>
    /// <param name="replica">dev 副本。</param>
    /// <param name="table">表；null = 基线。</param>
    /// <param name="decisions">决策记录落点；null = 不记。</param>
    public ScenarioReplicaReading Replay(
        PriorityDevReplica replica,
        PriorityTable? table,
        List<PriorityDecision>? decisions = null)
    {
        return Replay(replica, table, decisions, out _);
    }

    /// <summary>
    /// 同上，并抄出这条副本上表策略的命中账（`Accepted`/`NoBucket`/`NoCandidate`）。
    /// 学习期把三条 dev 的账加起来，报告据此证明"注入真的被问到了"，而不是学了一张没人读的表。
    /// </summary>
    /// <param name="replica">dev 副本。</param>
    /// <param name="table">表；null = 基线。</param>
    /// <param name="decisions">决策记录落点；null = 不记。</param>
    /// <param name="stats">命中账。</param>
    public ScenarioReplicaReading Replay(
        PriorityDevReplica replica,
        PriorityTable? table,
        List<PriorityDecision>? decisions,
        out PriorityReplayStats stats)
    {
        ArgumentNullException.ThrowIfNull(replica);

        var source = replica.Source;
        var scale = source.Schedule is null
            ? ScenarioLandscape.Free()
            : ScenarioLandscape.Bind(replica.Parse, source.Name, source.Schedule, source.AxisFile, source.Hash, source.ResponsePlan);
        // 表为 null = 基线侧（生产贪心），非 null = 候选侧（表策略）：两侧各用各的约束档。
        var profile = table is null ? _profile : _candidateProfile;
        return Run(replica.Parse, replica.Set, scale, table, decisions, profile, out stats);
    }

    /// <summary>一个集上的配对读数（表 vs 基线），供验收门复用。</summary>
    /// <param name="set">集名。</param>
    /// <param name="copies">取前几个副本。</param>
    /// <param name="landscape">`--landscape` 的值。</param>
    /// <param name="table">候选侧的表。</param>
    /// <param name="threads">副本间并行度。</param>
    public PrioritySetEval EvaluateSet(string set, int copies, string landscape, PriorityTable table, int threads)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(set);
        ArgumentNullException.ThrowIfNull(table);

        var parses = ScenarioEvalCommand.LoadParses(_dataRoot, set);
        if (parses.Count == 0)
            throw new InvalidDataException($"set '{set}' has no parses under {RepositoryPath.Display(_dataRoot)}.");

        return EvaluateTaken(set, parses.Take(copies).ToList(), landscape, table, threads);
    }

    /// <summary>只跑指定 rank 的副本（hard set 的一条点只关心它那一场）；缺任何一个 rank 都直接失败。</summary>
    /// <param name="set">集名。</param>
    /// <param name="ranks">要重放的 rank。</param>
    /// <param name="landscape">`--landscape` 的值。</param>
    /// <param name="table">候选侧的表。</param>
    /// <param name="threads">副本间并行度。</param>
    public PrioritySetEval EvaluateRanks(string set, IReadOnlyCollection<int> ranks, string landscape, PriorityTable table, int threads)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(set);
        ArgumentNullException.ThrowIfNull(ranks);
        ArgumentNullException.ThrowIfNull(table);

        var parses = ScenarioEvalCommand.LoadParses(_dataRoot, set);
        var wanted = ranks.ToHashSet();
        var taken = parses.Where(parse => wanted.Contains(parse.Rank)).ToList();
        var missing = wanted.Where(rank => taken.All(parse => parse.Rank != rank)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"set '{set}' has no parse for rank(s) {string.Join(", ", missing)}; the hard set would silently shrink."));
        }

        return EvaluateTaken(set, taken, landscape, table, threads);
    }

    private PrioritySetEval EvaluateTaken(
        string set,
        IReadOnlyList<FflogsReferenceSequence> taken,
        string landscape,
        PriorityTable table,
        int threads)
    {
        var source = LandscapeSource.Resolve(set, landscape);
        var freeScale = ScenarioLandscape.Free();

        var rows = ReplicaReplay.Run(taken.Count, threads, index =>
        {
            var parse = taken[index];
            var scale = source.Schedule is null
                ? freeScale
                : ScenarioLandscape.Bind(parse, source.Name, source.Schedule, source.AxisFile, source.Hash, source.ResponsePlan);

            var baseline = Run(parse, set, scale, null, null, _profile, out _);
            var candidate = Run(parse, set, scale, table, null, _candidateProfile, out var stats);

            if (baseline.Error is not null || candidate.Error is not null)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"set '{set}' rank {parse.Rank}: a side failed (baseline={baseline.Error ?? "ok"} candidate={candidate.Error ?? "ok"})."));
            }

            if (baseline.ReferencePotency != candidate.ReferencePotency)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"set '{set}' rank {parse.Rank}: the reference side differs between the two runs "
                    + $"({baseline.ReferencePotency:0.###} vs {candidate.ReferencePotency:0.###}); the pair is not the same fight."));
            }

            return new DeltaRow(parse.Rank, baseline, candidate, stats);
        });

        var challenger = default(PrincipleReading);
        var opponent = default(PrincipleReading);
        var replayStats = PriorityReplayStats.Empty;
        foreach (var row in rows)
        {
            challenger += row.Candidate.Principle;
            opponent += row.Baseline.Principle;
            replayStats += row.CandidateStats;
        }

        var eval = new SearchEval(
            set,
            rows.Length,
            PairedDelta.Of(rows.Select(row => row.Candidate.Ratio - row.Baseline.Ratio).ToList()),
            PairedDelta.Of(rows.Select(row => row.Candidate.PolicyPotency - row.Baseline.PolicyPotency).ToList()),
            PairedDelta.Of(rows.Select(row => (double)(row.Candidate.PolicyDamageDealt - row.Baseline.PolicyDamageDealt)).ToList()),
            rows.Count(row => !string.Equals(
                row.Baseline.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
                row.Candidate.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
                StringComparison.Ordinal)),
            rows
                .Select(row => new ReplicaDelta(
                    row.Rank,
                    row.Candidate.Ratio - row.Baseline.Ratio,
                    row.Candidate.PolicyPotency - row.Baseline.PolicyPotency,
                    row.Candidate.PolicyDamageDealt - row.Baseline.PolicyDamageDealt,
                    string.Equals(
                        row.Baseline.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
                        row.Candidate.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
                        StringComparison.Ordinal)))
                .OrderBy(row => row.Rank)
                .ToList(),
            challenger,
            opponent);

        return new PrioritySetEval(
            set,
            eval,
            PairedDelta.Of(rows.Select(row => row.Candidate.PolicyExpectedDamage - row.Baseline.PolicyExpectedDamage).ToList()),
            replayStats);
    }

    private ScenarioReplicaReading Run(
        FflogsReferenceSequence parse,
        string set,
        ScenarioLandscape scale,
        PriorityTable? table,
        List<PriorityDecision>? decisions,
        BardConstraintProfile constraintProfile,
        out PriorityReplayStats stats)
    {
        var gcd = new PriorityStateLaneStats();
        var ogcd = new PriorityStateLaneStats();
        Func<RoutineHost, IPolicyProvider>? factory = null;
        if (_assembly.Hold.IsActive || table is not null || decisions is not null)
        {
            factory = host =>
            {
                IPolicyProvider inner = host.Policy;
                if (_assembly.Hold.IsActive)
                    inner = new PairedHoldPolicy(inner, host.Scheduler, host.Plan.BurstHead.Count, _assembly.Hold);

                IPolicyProvider policy = table is null ? inner : new PriorityTablePolicy(table, inner, gcd, ogcd);
                return decisions is null ? policy : new PriorityRecordingPolicy(policy, decisions);
            };
        }

        var reading = ScenarioRunner.Run(
            parse,
            set,
            landscape: scale,
            constraintProfile: constraintProfile,
            windowMs: _windowMs,
            plan: _assembly.Plan,
            parameters: _assembly.Parameters,
            policyFactory: factory,
            stepMs: _stepMs,
            inspect: _inspect);

        // 表为 null 时策略根本没被装上，两条车道的计数必然是 0：返回 Empty 而不是"看起来有账"。
        stats = table is null
            ? PriorityReplayStats.Empty
            : new PriorityReplayStats(PriorityLaneTally.Of(gcd), PriorityLaneTally.Of(ogcd));
        return reading;
    }

    private readonly record struct DeltaRow(
        int Rank,
        ScenarioReplicaReading Baseline,
        ScenarioReplicaReading Candidate,
        PriorityReplayStats CandidateStats);
}
