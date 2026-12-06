using System.Collections.Concurrent;
using System.Globalization;

using AEAssist.ACR.BardAI.Decision;

using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 一次配对评估的读数：同一批 parse 上，候选装配相对基准装配的逐副本 Δ 及其摘要。
///
/// 它刻意与 <see cref="PairedScenarioCommand"/> 的 `paired-v1` 报告共用同一条执行路径
/// （<see cref="PairedScenarioCommand.RunOne"/>），而不是自己再写一遍重放：搜索里的每一次接受都要能
/// 用 `eval scenario --paired` 原样复现，否则「搜出来的收益」只是一次私有口径的数字。
/// </summary>
internal sealed record SearchEval(
    string Set,
    int Copies,
    PairedDelta RatioDelta,
    PairedDelta PotencyDelta,
    PairedDelta DamageDelta,
    int DecisionChanges,
    IReadOnlyList<ReplicaDelta> Replicas,
    PrincipleReading ChallengerPrinciples,
    PrincipleReading OpponentPrinciples)
{
    /// <summary>只要摘要、不要明细的便捷构造（联赛读数、测试）。</summary>
    public SearchEval(
        string set,
        int copies,
        PairedDelta ratioDelta,
        PairedDelta potencyDelta,
        PairedDelta damageDelta,
        int decisionChanges)
        : this(
            set,
            copies,
            ratioDelta,
            potencyDelta,
            damageDelta,
            decisionChanges,
            [],
            default,
            default)
    {
    }
}

/// <summary>一个副本的配对差（候选减对手）：ΔR、Δ威力、Δ结算伤害，以及两侧决策哈希是否逐位相同。</summary>
internal sealed record ReplicaDelta(
    int Rank,
    double DeltaRatio,
    double DeltaPotency,
    double DeltaDamage,
    bool SameDecision);

/// <summary>
/// 配对评估器：把「两个装配在同一批副本上各跑一遍」收成一个函数，供搜索循环反复调用。
///
/// 三条守卫：parse 按进程只读缓存复用（<c>ScenarioLandscape.Bind</c> 通过不可变投影回填落点，不就地改写原对象）；
/// 同一 parse 的两侧必须给出逐位相同的参考侧威力（否则分母被换过，这一轮作废）；
/// 集与尺子走 `--landscape` 的同一套解析（<see cref="LandscapeSource.Resolve"/>），
/// 不做「搜索用一个尺子、验收用另一个」。
/// </summary>
internal static class PairedEvaluator
{
    /// <summary>在同一批副本上分别跑两侧，返回逐副本 Δ。</summary>
    /// <param name="axisFile">把两侧都钉在一条指定的轴上（求应对轴的第二段用）；null = 按 `set` 走 `--landscape`。</param>
    /// <param name="offset">从第几个副本开始取（升序）；给「同一份轴拆成 fit / select 两半」用。</param>
    /// <param name="candidateProfile">
    /// 候选侧的约束档；null = 与 <paramref name="profile"/> 相同（自对弈的既有调用一律走这条：两侧同档，
    /// Δ 只来自装配）。非 null 时只有候选侧重放换档，基线侧仍是生产档。
    /// </param>
    public static SearchEval Evaluate(
        string dataRoot,
        string set,
        int copies,
        string landscape,
        PolicyAssembly baseline,
        PolicyAssembly candidate,
        BardConstraintProfile profile,
        int threads,
        long? windowMs = null,
        int? stepMs = null,
        string? axisFile = null,
        int offset = 0,
        BardConstraintProfile? candidateProfile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(set);
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        var parses = ScenarioEvalCommand.LoadParses(dataRoot, set);
        if (parses.Count == 0)
            throw new InvalidDataException($"no parses for set '{set}' under {RepositoryPath.Display(dataRoot)}.");

        var taken = parses.Skip(offset).Take(copies).ToList();
        if (taken.Count == 0)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"set '{set}' has {parses.Count} parses, so offset {offset} leaves nothing to replay."));
        }

        return Run(dataRoot, set, taken, landscape, baseline, candidate, profile, candidateProfile, threads, windowMs, stepMs, axisFile);
    }

    /// <summary>
    /// 只重放指定 rank 的副本（critic hard set 用：一个 hard 点只关心它自己所在的那一场）。
    /// 缺任何一个 rank 都直接失败——静默少跑等于把 hard 点从门里悄悄移走。
    /// </summary>
    public static SearchEval EvaluateRanks(
        string dataRoot,
        string set,
        IReadOnlyCollection<int> ranks,
        string landscape,
        PolicyAssembly baseline,
        PolicyAssembly candidate,
        BardConstraintProfile profile,
        int threads,
        long? windowMs = null,
        int? stepMs = null,
        string? axisFile = null,
        BardConstraintProfile? candidateProfile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(set);
        ArgumentNullException.ThrowIfNull(ranks);
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(candidate);

        var parses = ScenarioEvalCommand.LoadParses(dataRoot, set);
        var wanted = ranks.ToHashSet();
        var taken = parses.Where(parse => wanted.Contains(parse.Rank)).ToList();
        var missing = wanted.Where(rank => taken.All(parse => parse.Rank != rank)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"set '{set}' has no parse for rank(s) {string.Join(", ", missing)}; the hard set would silently shrink."));
        }

        return Run(dataRoot, set, taken, landscape, baseline, candidate, profile, candidateProfile, threads, windowMs, stepMs, axisFile);
    }

    // champion 侧在扫一个旋钮的整段取值时逐点重放同一份基线；按「规范化数据根 + 原始 landscape +
    // 集合 + 名额 + 装配指纹 + 剖面 + 窗口/步长 + 规范化轴文件 + 尺子名」缓存，省掉一半重放。
    // 采用双代有界会话缓存：在 Parallel.For 外部按原子计数轮换世代，并行循环内部只做无锁 TryGetValue / TryAdd，
    // 彻底消除 ConcurrentDictionary.Count 全桶加锁与并行中途 Clear 导致的锁雪崩。
    private const int MaxBaselineCacheEntries = 8192;
    private static readonly object BaselineCacheGate = new();
    private static ConcurrentDictionary<BaselineKey, PairedScenarioCommand.ReplicaRun> _currentBaselineCache = new();
    private static ConcurrentDictionary<BaselineKey, PairedScenarioCommand.ReplicaRun> _previousBaselineCache = new();
    private static int _currentBaselineCount;

    /// <summary>清空会话级基线缓存（用于长会话重置或测试隔离）。</summary>
    internal static void ResetBaselineCache()
    {
        lock (BaselineCacheGate)
        {
            _currentBaselineCache = new();
            _previousBaselineCache = new();
            Interlocked.Exchange(ref _currentBaselineCount, 0);
        }
    }

    private static BaselineCacheSnapshot AcquireBaselineCache()
    {
        if (Volatile.Read(ref _currentBaselineCount) > MaxBaselineCacheEntries)
        {
            lock (BaselineCacheGate)
            {
                if (Volatile.Read(ref _currentBaselineCount) > MaxBaselineCacheEntries)
                {
                    _previousBaselineCache = _currentBaselineCache;
                    _currentBaselineCache = new();
                    Interlocked.Exchange(ref _currentBaselineCount, 0);
                }
            }
        }

        return new BaselineCacheSnapshot(_currentBaselineCache, _previousBaselineCache);
    }

    private readonly record struct BaselineCacheSnapshot(
        ConcurrentDictionary<BaselineKey, PairedScenarioCommand.ReplicaRun> Current,
        ConcurrentDictionary<BaselineKey, PairedScenarioCommand.ReplicaRun> Previous)
    {
        public PairedScenarioCommand.ReplicaRun GetOrCompute(
            BaselineKey key,
            Func<PairedScenarioCommand.ReplicaRun> compute)
        {
            if (Current.TryGetValue(key, out var cached))
                return cached;
            if (Previous.TryGetValue(key, out cached))
            {
                if (Current.TryAdd(key, cached))
                    Interlocked.Increment(ref _currentBaselineCount);
                return cached;
            }

            var computed = compute();
            if (Current.TryAdd(key, computed))
                Interlocked.Increment(ref _currentBaselineCount);
            return computed;
        }
    }

    private readonly record struct BaselineKey(
        string NormalizedDataRoot,
        string Landscape,
        string Set,
        int Rank,
        string AssemblyHash,
        BardConstraintProfile Profile,
        long? WindowMs,
        int? StepMs,
        string? NormalizedAxisFile,
        string ScaleName);

    /// <summary>配对重放的主体：逐副本两侧各跑一遍，收成 <see cref="SearchEval"/>。</summary>
    private static SearchEval Run(
        string dataRoot,
        string set,
        IReadOnlyList<FflogsReferenceSequence> taken,
        string landscape,
        PolicyAssembly baseline,
        PolicyAssembly candidate,
        BardConstraintProfile profile,
        BardConstraintProfile? candidateProfile,
        int threads,
        long? windowMs,
        int? stepMs,
        string? axisFile)
    {
        var normalizedDataRoot = Path.GetFullPath(dataRoot);
        var normalizedAxisFile = axisFile is null ? null : Path.GetFullPath(axisFile);
        // 指定了轴文件就两侧都用它：换装配的搜索本来就不该顺带换世界。
        var source = axisFile is null ? LandscapeSource.Resolve(set, landscape) : LandscapeSource.FromFile(axisFile);
        var freeScale = ScenarioLandscape.Free();
        // 在并行重放开始前获取缓存世代快照；Parallel.For 内部零 Count / Clear 调用。
        var baselineCache = AcquireBaselineCache();

        var deltas = ReplicaReplay.Run(taken.Count, threads, index =>
        {
            var parse = taken[index];
            var scale = source.Schedule is null
                ? freeScale
                : ScenarioLandscape.Bind(parse, source.Name, source.Schedule, source.AxisFile, source.Hash, source.ResponsePlan);

            var key = new BaselineKey(
                normalizedDataRoot,
                landscape,
                set,
                parse.Rank,
                baseline.Hash,
                profile,
                windowMs,
                stepMs,
                normalizedAxisFile,
                scale.Name);
            var left = baselineCache.GetOrCompute(
                key,
                () => PairedScenarioCommand.RunOne(parse, set, scale, baseline, profile, windowMs, stepMs));
            var right = PairedScenarioCommand.RunOne(parse, set, scale, candidate, candidateProfile ?? profile, windowMs, stepMs);

            if (left.Reading.Error is not null || right.Reading.Error is not null)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"set '{set}' rank {parse.Rank}: a side failed (baseline={left.Reading.Error ?? "ok"} candidate={right.Reading.Error ?? "ok"})."));
            }

            if (left.Reading.ReferencePotency != right.Reading.ReferencePotency)
            {
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"set '{set}' rank {parse.Rank}: the reference side differs between the two runs ({left.Reading.ReferencePotency:0.###} vs {right.Reading.ReferencePotency:0.###}); the pair is not the same fight."));
            }

            return new DeltaRow(
                parse.Rank,
                right.Reading.Ratio - left.Reading.Ratio,
                right.Reading.PolicyPotency - left.Reading.PolicyPotency,
                right.Reading.PolicyDamageDealt - left.Reading.PolicyDamageDealt,
                string.Equals(
                    left.Reading.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
                    right.Reading.DecisionHash.ToString("X16", CultureInfo.InvariantCulture),
                    StringComparison.Ordinal),
                right.Reading.Principle,
                left.Reading.Principle);
        });

        var challengerPrinciples = default(PrincipleReading);
        var opponentPrinciples = default(PrincipleReading);
        foreach (var row in deltas)
        {
            challengerPrinciples += row.ChallengerPrinciple;
            opponentPrinciples += row.OpponentPrinciple;
        }

        return new SearchEval(
            set,
            deltas.Length,
            PairedDelta.Of(deltas.Select(row => row.DeltaRatio).ToList()),
            PairedDelta.Of(deltas.Select(row => row.DeltaPotency).ToList()),
            PairedDelta.Of(deltas.Select(row => row.DeltaDamage).ToList()),
            deltas.Count(row => !row.SameDecision),
            deltas
                .Select(row => new ReplicaDelta(row.Rank, row.DeltaRatio, row.DeltaPotency, row.DeltaDamage, row.SameDecision))
                .OrderBy(row => row.Rank)
                .ToList(),
            challengerPrinciples,
            opponentPrinciples);
    }

    /// <summary>一个副本的配对差；`SameDecision` 为真表示两侧决策哈希逐位相同。</summary>
    private readonly record struct DeltaRow(
        int Rank,
        double DeltaRatio,
        double DeltaPotency,
        double DeltaDamage,
        bool SameDecision,
        PrincipleReading ChallengerPrinciple,
        PrincipleReading OpponentPrinciple);
}
