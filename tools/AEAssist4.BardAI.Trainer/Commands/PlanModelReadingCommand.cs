using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **端到端读数**：同一批种子、同一个世界，把"装上候选模型"与"退回闭式估值"各跑一遍，
/// 产出 `plan-model.reading.json`——凭据门 <c>WorseThanBaseline</c> 那一档的唯一证据来源。
///
/// <para>
/// 为什么它必须是独立的进程与独立的命令：
/// </para>
/// <list type="bullet">
/// <item><description>
/// <b>它是一个对照实验，不是训练的一部分。</b>训练优化的是标签上的误差；这里问的是
/// "装上去到底打得多不多"。两者可以背离——2026-11-02 那次 48 / 1 780 / 19 415 掉到
/// 31 / 0 / 12 840 就是标签误差看起来还行、端到端明显更差。
/// </description></item>
/// <item><description>
/// <b>两条臂必须逐位可比。</b>同一个 seed 序列、同一份 <see cref="EpisodeOptions"/>、
/// 同一份权重，只换 <see cref="BardPolicyOptions.ValueModel"/>；读数取总和而不是平均，
/// 因为两臂的场面完全相同，取平均只是把同一个数除以同一个常数。
/// </description></item>
/// </list>
/// <para>
/// <b>种子只允许来自可调分区。</b>认证读数会写进凭据，而凭据会决定生产装不装这份模型；
/// 拿 sealed 集去量一个还要反复迭代的中间产物，等于把那批种子烧在一次调整上。
/// </para>
/// </summary>
internal static class PlanModelReadingCommand
{
    // 默认测五场：够看出方向，又不会让一次读数跑上几分钟。要更稳就显式给 `--seeds`。
    private const int DefaultEpisodes = 5;

    // 默认从验证区间的第一个种子开始——它既不参与训练，也不属于"只看一次"的封存集。
    private const int DefaultFirstSeed = 10_000;

    internal static int Run(CliOptions options)
    {
        if (options.ModelPath is not { } modelPath)
            throw new ArgumentException("plan-model-reading needs --model=<path> (the candidate bundle to measure).");

        if (!File.Exists(modelPath))
            throw new InvalidDataException($"model bundle not found: {modelPath}");

        var bundle = PlanModelBundleSerializer.LoadFile(modelPath);

        // **装载走的是生产入口那条路**（`PlanModelIdentity` 给的两个哈希 + 装载器的十段判据）。
        // 这里若放行一份生产会拒绝的产物，量出来的读数就不描述任何能上线的东西。
        var kernel = new BardPlanningKernel(long.MaxValue);
        var environment = PlanModelIdentity.Environment(kernel.CreateStart());
        var verdict = PlanModelBundleLoader.Inspect(bundle, in environment);
        if (!verdict.IsAccepted)
        {
            throw new InvalidDataException(
                $"the candidate bundle cannot be loaded in this build ({verdict.Rejection}: {verdict.Detail}); "
                + "measure only what production would accept");
        }

        var model = PlanModelBundleLoader.Load(bundle, in environment);

        var from = options.SeedFrom ?? DefaultFirstSeed;
        var to = options.SeedTo ?? (from + DefaultEpisodes);
        if (to <= from)
            throw new ArgumentException("--seeds must be from:to with to > from.");

        var weights = GenomeLoader.LoadWeightsOrPrior(options);

        var frames = 0;
        var potency = 0f;
        var baselinePotency = 0f;
        var dotPotency = 0f;
        var baselineDotPotency = 0f;
        var gcdCount = 0;
        var baselineGcdCount = 0;

        for (var seed = from; seed < to; seed++)
        {
            var split = EpisodeSplits.Of(seed);
            if (!EpisodeSplits.IsTuningAllowed(split))
            {
                throw new ArgumentException(
                    $"seed {seed} is in {split}; a certification reading measures a model that is still being "
                    + "iterated on, and spending the sealed/stress seeds on it burns the only clean read.");
            }

            var episode = options.Episode;
            // **每场一份新 policy**：策略跨场没有要保留的状态，但两臂必须各自新建，
            // 否则第一场留下的规划缓存会让第二场的两条臂从不同的起点出发。
            var candidate = BardPolicy.Create(episode.ToPolicyOptions(weights, model));
            var baseline = BardPolicy.Create(episode.ToPolicyOptions(weights));

            var candidateRun = EpisodeSuite.Run(new EpisodeRunOptions(seed, split, episode), policy: candidate);
            var baselineRun = EpisodeSuite.Run(new EpisodeRunOptions(seed, split, episode), policy: baseline);

            var candidateEpisode = candidateRun.Episode;
            var baselineEpisode = baselineRun.Episode;

            frames += (int)(episode.DurationMs / episode.StepMs);
            potency += candidateEpisode.TotalPotency;
            baselinePotency += baselineEpisode.TotalPotency;
            dotPotency += candidateEpisode.DotPotency;
            baselineDotPotency += baselineEpisode.DotPotency;
            gcdCount += candidateEpisode.GcdSubmissions;
            baselineGcdCount += baselineEpisode.GcdSubmissions;

            Console.WriteLine(
                $"{split.ToString().ToLowerInvariant()} seed={seed} "
                + $"model={candidateEpisode.TotalPotency:0} baseline={baselineEpisode.TotalPotency:0} "
                + $"delta={candidateEpisode.TotalPotency - baselineEpisode.TotalPotency:+0;-0;0} "
                + $"gcd={candidateEpisode.GcdSubmissions}/{baselineEpisode.GcdSubmissions}");
        }

        var reading = new PlanProductionReading(
            PlanProductionReading.CurrentVersion,
            PlanProductionReading.TrainerInstrument,
            model.Bundle.Hash,
            frames,
            potency,
            baselinePotency,
            gcdCount,
            baselineGcdCount,
            dotPotency,
            baselineDotPotency);

        Console.WriteLine($"plan-model-reading: {reading.Describe()}");

        var output = options.OutputPath ?? Path.Combine("artifacts", "planner", "dev", "plan-model.reading.json");
        var directory = Path.GetDirectoryName(Path.GetFullPath(output))!;
        Directory.CreateDirectory(directory);
        PlanModelEvidenceSerializer.Save(PlanModelEvidenceSerializer.ToJson(reading), output);
        Console.WriteLine($"plan-model-reading: out={output}");

        // **候选打不过基线就当场判红。** 这不是"结论不够好"，而是凭据门一定会拒的那一档
        // （`WorseThanBaseline`）；在这里判红能让"去调模型"与"去跑认证"在同一秒分清。
        if (potency < baselinePotency)
        {
            Console.Error.WriteLine(
                $"plan-model-reading: the candidate scores {potency:0} against a closed-form baseline of "
                + $"{baselinePotency:0}; it cannot be certified.");
            return 1;
        }

        return 0;
    }
}
