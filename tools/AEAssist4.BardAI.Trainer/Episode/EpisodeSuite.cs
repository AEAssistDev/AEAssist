using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>一次 seeded episode 的结果：场景、读数、以及它属于哪个分区/种子。</summary>
public readonly record struct EpisodeSuiteResult(
    EpisodeRunOptions Options,
    EpisodeScenario Scenario,
    EpisodeResult Episode)
{
    /// <summary>`split:seed`：跨文件唯一。</summary>
    public string EpisodeId => $"{Options.Split.ToString().ToLowerInvariant()}:{Options.Seed}";

    /// <summary>与 `EpisodeResult.ObjectiveValue` 同一个口径。</summary>
    public double Objective => Episode.ObjectiveValue;
}

/// <summary>
/// 通用 episode runner：seed 是确定性场景变体 id，不是随机数。世界没有随机源，
/// 同一个 `(seed, weights, EpisodeOptions)` 两次跑出来必须逐位相同。
/// <para>
/// 分区只决定"这个 seed 属于哪一组"，不改变世界；`sealed` / `stress` 在 `tuning: true`
/// 的入口上直接拒绝，避免"顺手拿留出集调一下参"。
/// </para>
/// </summary>
public static class EpisodeSuite
{
    /// <summary>跑一个 seed。`weights` 与 `policy` 二选一（给了 policy 就复用它的对象）。</summary>
    public static EpisodeSuiteResult Run(EpisodeRunOptions options, float[]? weights = null, BardPolicy? policy = null)
    {
        if (weights is null && policy is null)
            throw new ArgumentException("EpisodeSuite.Run needs either weights or a policy.", nameof(weights));

        var split = EpisodeSplits.Of(options.Seed);
        if (options.Split != split)
        {
            throw new ArgumentException(
                $"seed {options.Seed} belongs to split {split}, not {options.Split}.", nameof(options));
        }

        var scenario = EpisodeScenarios.ForSeed(options.Seed, options.Episode.DurationMs);
        var chosen = policy ?? BardPolicy.Create(options.Episode.ToPolicyOptions(weights));
        // 扰动的 GCD 余量在建世界之前就要落地（rolling 跑道会按这个值铺第一发 GCD 的复唱）；
        // `BardEpisodeRunner.Run` 再用同一个纯函数补齐 DoT 相位 / 队友窗 / 目标寿命。
        // 不开扰动时这里是 null，一行都不走。
        var perturbation = options.Episode.PerturbSeed is { } perturbSeed
            ? TrainingPerturbation.For(perturbSeed, scenario)
            : (TrainingPerturbation?)null;
        var episode = new BardEpisodeRunner(chosen, options.Episode.OpenerPlanKey, options.Episode.PullReady,
                gcdDurationMs: perturbation?.GcdDurationMs)
            .Run(options.Episode, scenario);

        var result = new EpisodeSuiteResult(options, scenario, episode);
        if (options.TracePath is { } path)
            WriteTrace(result, path);
        return result;
    }

    /// <summary>
    /// 跑一段连续的 seed。`tuning: true` 时拒绝 sealed/stress（它们是"只看一次"的读数）。
    /// 多 seed 时不接受单文件轨迹（每场一份，避免混在一起）。
    /// </summary>
    public static EpisodeSuiteResult[] RunRange(
        int fromSeed,
        int toSeedExclusive,
        EpisodeOptions episode,
        float[] weights,
        string? tracePath = null,
        bool tuning = false)
    {
        ArgumentNullException.ThrowIfNull(weights);
        if (toSeedExclusive <= fromSeed)
            throw new ArgumentOutOfRangeException(nameof(toSeedExclusive));
        if (tracePath is not null && toSeedExclusive - fromSeed > 1)
            throw new ArgumentException("A trace file holds one episode; run seeds one at a time when tracing.", nameof(tracePath));

        var results = new List<EpisodeSuiteResult>(toSeedExclusive - fromSeed);
        for (var seed = fromSeed; seed < toSeedExclusive; seed++)
        {
            var split = EpisodeSplits.Of(seed);
            if (tuning && !EpisodeSplits.IsTuningAllowed(split))
            {
                throw new InvalidOperationException(
                    $"Split {split} is sealed for tuning; seed {seed} cannot be used to train or tune.");
            }

            results.Add(Run(new EpisodeRunOptions(seed, split, episode, tracePath), weights));
        }

        return [.. results];
    }

    /// <summary>折算视界：120 秒。所有场景的目标值都先折算到它上面再加权。</summary>
    public const int ReferenceDurationMs = 120_000;

    /// <summary>
    /// 场次族的聚合分：`Σ weight_i × objective_i / Σ weight_i`。
    ///
    /// <see cref="EpisodeResult.ObjectiveValue"/> 本身已经是「每 120 秒的原始总威力」（改造方案
    /// §5.1 北极星），这里只按场景权重加权平均，**不再乘 (120000 / duration)**——否则会把一个
    /// 已经是率的量再归一一次。这是唯一实现（每代 fitness 与固定选择集共用同一个函数）。
    /// </summary>
    public static double Aggregate(IReadOnlyList<EpisodeScenario> scenarios, IReadOnlyList<EpisodeResult> results)
    {
        ArgumentNullException.ThrowIfNull(scenarios);
        ArgumentNullException.ThrowIfNull(results);
        if (scenarios.Count != results.Count)
            throw new ArgumentException("scenarios and results must have the same length.", nameof(results));

        var weighted = 0d;
        for (var index = 0; index < scenarios.Count; index++)
            weighted += EpisodeScenarios.Weight(scenarios[index]) * results[index].ObjectiveValue;

        return weighted / EpisodeScenarios.TotalWeight(scenarios);
    }

    private static void WriteTrace(EpisodeSuiteResult result, string path)
    {
        var options = result.Options;
        var split = options.Split.ToString().ToLowerInvariant();
        var profileHash = MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults);

        using var writer = new EpisodeTraceWriter(path);
        writer.Write(new EpisodeTraceRecord(
            result.EpisodeId, profileHash, "ai", result.Scenario.Name, options.Seed, split,
            AtMs: null, Event: "start", Action: null, Window: null, Resources: null, Damage: null, Pending: null));

        foreach (var entry in result.Episode.Trace)
        {
            writer.Write(new EpisodeTraceRecord(
                result.EpisodeId, profileHash, "ai", result.Scenario.Name, options.Seed, split,
                entry.AtMs, "action", entry.ActionId, entry.IsGcd ? "gcd" : "ogcd", null, null, null));
        }

        writer.Write(new EpisodeTraceRecord(
            result.EpisodeId, profileHash, "ai", result.Scenario.Name, options.Seed, split,
            result.Episode.DurationMs, "end", null, null,
            $"gcd={result.Episode.GcdSubmissions};ogcd={result.Episode.OgcdSubmissions}",
            result.Episode.ExpectedDamage, null));
    }
}

