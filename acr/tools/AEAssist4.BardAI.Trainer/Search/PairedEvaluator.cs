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
/// 三条守卫：每一轮都重新加载 parse（<c>ScenarioLandscape.Bind</c> 会就地回填落点，跨轮复用同一个对象
/// 等于让后一轮跑在前一轮改过的形状上）；同一 parse 的两侧必须给出逐位相同的参考侧威力（否则分母被换过，
/// 这一轮作废）；集与尺子走 `--landscape` 的同一套解析（<see cref="LandscapeSource.Resolve"/>），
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

        return Run(set, taken, landscape, baseline, candidate, profile, candidateProfile, threads, windowMs, stepMs, axisFile);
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

        return Run(set, taken, landscape, baseline, candidate, profile, candidateProfile, threads, windowMs, stepMs, axisFile);
    }

    // champion 侧在扫一个旋钮的整段取值时逐点重放同一份基线；按「集合 + 名额 + 装配指纹 +
    // 剖面 + 窗口/步长 + 轴文件」缓存，省掉一半重放。缓存只存纯函数结果，命中与否不影响读数。
    private static readonly ConcurrentDictionary<BaselineKey, PairedScenarioCommand.ReplicaRun> BaselineCache = new();

    private readonly record struct BaselineKey(
        string Set,
        int Rank,
        string AssemblyHash,
        BardConstraintProfile Profile,
        long? WindowMs,
        int? StepMs,
        string? AxisFile,
        string ScaleName);

    /// <summary>配对重放的主体：逐副本两侧各跑一遍，收成 <see cref="SearchEval"/>。</summary>
    private static SearchEval Run(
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
        // 指定了轴文件就两侧都用它：换装配的搜索本来就不该顺带换世界。
        var source = axisFile is null ? LandscapeSource.Resolve(set, landscape) : LandscapeSource.FromFile(axisFile);
        var freeScale = ScenarioLandscape.Free();

        var deltas = ReplicaReplay.Run(taken.Count, threads, index =>
        {
            var parse = taken[index];
            var scale = source.Schedule is null
                ? freeScale
                : ScenarioLandscape.Bind(parse, source.Name, source.Schedule, source.AxisFile, source.Hash, source.ResponsePlan);

            var key = new BaselineKey(set, parse.Rank, baseline.Hash, profile, windowMs, stepMs, axisFile, scale.Name);
            if (BaselineCache.Count > 8192)
                BaselineCache.Clear();
            var left = BaselineCache.GetOrAdd(
                key,
                _ => PairedScenarioCommand.RunOne(parse, set, scale, baseline, profile, windowMs, stepMs));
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
