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
/// <item><description>
/// <b>判据是总贡献增益，不是原始威力。</b><see cref="EpisodeResult.ObjectiveValue"/> 是
/// `ExpectedDamage + PartyBuffDamage`：每一发每一跳都乘过当时的增伤与发动率期望（对相位不敏感，
/// 不引入随机性），再加上玩家团辅给队友带来的<b>增量</b>伤害。原始威力（`TotalPotency`）
/// 不含这些倍率，所以"把爆发对齐队友窗口""让 DoT 快照吃满增益"在它上面恒为 0 收益——
/// 用它当判据，等于拿一本读不出差别的账去判"这套策略值不值得上线"。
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

        // **判据是总贡献增益，不是原始威力。**
        // 原始威力（`TotalPotency`）不含增伤、不含暴击/直击期望，所以"把三个 GCD 挪进猛者 +
        // 战斗之声窗口""让 DoT 快照吃满增益"这两类改动在它上面一分都不动——而这恰好是五原则
        // 第 1 条与第 3 条要求的东西。用一本读不出差别的账去判"模型值不值得上线"，
        // 结论只能是"看起来打平"。原始威力仍然记，但降级成诊断。
        var gain = 0d;
        var baselineGain = 0d;
        var potency = 0f;
        var baselinePotency = 0f;
        var dotPotency = 0f;
        var baselineDotPotency = 0f;
        var gcdCount = 0;
        var baselineGcdCount = 0;

        // **三档估值计数的累计**（计划 §P3 采纳门的第一条：`ModelledHits > 0` 且三档和 == `Calls`）。
        // 这三个数原本只有 `eval e2e` 会打，于是"模型接进去了但一次没被问到"这种情形
        // 在端到端读数上完全看不出来：增益照样是某个数，只是它描述的是闭式估值。
        var calls = 0L;
        var terminalHits = 0L;
        var modelledHits = 0L;
        var closedFormHits = 0L;
        var baselineCalls = 0L;

        // 两条臂的轨迹签名是否逐场不同（采纳门第四条：打乱权重必须改变签名）。
        // 全同说明模型没改变任何一发动作——那时增益差异只可能来自别的地方。
        var identicalSignatures = 0;

        // **逐动作计数**（五原则第 4 条：用细项指标而不是全局期望）。
        //
        // 缺口只报成一个总数时，"模型差 17 %"无法落到任何一条要改的地方上：可能是爆发窗口
        // 没对齐、可能是某条 DoT 少刷了、也可能只是收尾多打了一发低威力填充。三者在总分上
        // 同形，在逐动作表上完全不同形。所以两条臂各累计一份 `UsedActions`，最后并排印出来。
        var candidateActions = new Dictionary<uint, int>();
        var baselineActions = new Dictionary<uint, int>();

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
            gain += candidateEpisode.ObjectiveValue;
            baselineGain += baselineEpisode.ObjectiveValue;
            potency += candidateEpisode.TotalPotency;
            baselinePotency += baselineEpisode.TotalPotency;
            dotPotency += candidateEpisode.DotPotency;
            baselineDotPotency += baselineEpisode.DotPotency;
            gcdCount += candidateEpisode.GcdSubmissions;
            baselineGcdCount += baselineEpisode.GcdSubmissions;
            Accumulate(candidateActions, candidateEpisode.UsedActions);
            Accumulate(baselineActions, baselineEpisode.UsedActions);

            var tiers = candidate.ValueTierCounters;
            calls += tiers.Calls;
            terminalHits += tiers.Terminal;
            modelledHits += tiers.Modelled;
            closedFormHits += tiers.ClosedForm;
            baselineCalls += baseline.ValueTierCounters.Calls;
            if (Signature(candidateEpisode) == Signature(baselineEpisode))
                identicalSignatures++;

            Console.WriteLine(
                $"{split.ToString().ToLowerInvariant()} seed={seed} "
                + $"gain={candidateEpisode.ObjectiveValue:F0}/{baselineEpisode.ObjectiveValue:F0} "
                + $"delta={candidateEpisode.ObjectiveValue - baselineEpisode.ObjectiveValue:+0;-0;0} "
                + $"potency={candidateEpisode.TotalPotency:0}/{baselineEpisode.TotalPotency:0} "
                + $"gcd={candidateEpisode.GcdSubmissions}/{baselineEpisode.GcdSubmissions}");
        }

        var reading = new PlanProductionReading(
            PlanProductionReading.CurrentVersion,
            PlanProductionReading.TrainerInstrument,
            model.Bundle.Hash,
            frames,
            gain,
            baselineGain,
            gcdCount,
            baselineGcdCount,
            potency,
            baselinePotency,
            dotPotency,
            baselineDotPotency);

        Console.WriteLine($"plan-model-reading: {reading.Describe()}");

        // 采纳门读数（计划 §P3）。**三档和必须等于 Calls**：和小于 Calls 说明有调用没被计入，
        // 那时"模型命中率"这个比例的分子分母来自两个不同的总体，读出来的百分比没有意义。
        var tiersClosed = terminalHits + modelledHits + closedFormHits == calls;
        Console.WriteLine(
            $"plan-model-reading: tiers calls={calls} terminal={terminalHits} modelled={modelledHits} "
            + $"closedForm={closedFormHits} sum==calls={(tiersClosed ? "yes" : "NO")} "
            + $"baselineCalls={baselineCalls} identicalSignatures={identicalSignatures}");
        WriteActionTable(candidateActions, baselineActions);

        var output = options.OutputPath ?? Path.Combine("artifacts", "planner", "dev", "plan-model.reading.json");
        var directory = Path.GetDirectoryName(Path.GetFullPath(output))!;
        Directory.CreateDirectory(directory);
        PlanModelEvidenceSerializer.Save(PlanModelEvidenceSerializer.ToJson(reading), output);
        Console.WriteLine($"plan-model-reading: out={output}");

        // **候选打不过基线就当场判红。** 这不是"结论不够好"，而是凭据门一定会拒的那一档
        // （`WorseThanBaseline`）；在这里判红能让"去调模型"与"去跑认证"在同一秒分清。
        if (gain < baselineGain)
        {
            Console.Error.WriteLine(
                $"plan-model-reading: the candidate earns {gain:F1} of contribution against a closed-form "
                + $"baseline of {baselineGain:F1}; it cannot be certified.");
            return 1;
        }

        return 0;
    }

    /// <summary>把一份逐场 `UsedActions` 累加进总表。</summary>
    // 轨迹签名：逐发 `(时刻, 动作, 是否 GCD)` 的 SHA-256 前 12 位十六进制。
    //
    // 与 `eval e2e` 里那份是同一个口径，但**不能共用**：那个在 `E2eCommand` 里是 private，
    // 而这里要判"模型有没有改变任何一发动作"。口径不同会让"签名不同"变成一个假阳性。
    private static string Signature(EpisodeResult result)
    {
        var builder = new System.Text.StringBuilder(result.Trace.Count * 12);
        foreach (var entry in result.Trace)
        {
            builder.Append(entry.AtMs).Append(':').Append(entry.ActionId);
            builder.Append(entry.IsGcd ? "g;" : "o;");
        }

        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hash.AsSpan(0, 6)).ToLowerInvariant();
    }

    private static void Accumulate(Dictionary<uint, int> destination, IReadOnlyDictionary<uint, int> source)
    {
        foreach (var pair in source)
            destination[pair.Key] = destination.TryGetValue(pair.Key, out var seen) ? seen + pair.Value : pair.Value;
    }

    /// <summary>
    /// **逐动作并排印两条臂**，只印差额不为零的那些，按差额绝对值从大到小。
    ///
    /// <para>
    /// 只印有差额的：全表会有二三十行，其中大多数两臂相同，那些行对"该改哪里"没有信息。
    /// 按差额排序而不是按 id：要找的是"最大的那几处差在哪"，id 顺序把爆发开关拆散在中间。
    /// </para>
    /// </summary>
    private static void WriteActionTable(
        IReadOnlyDictionary<uint, int> candidate, IReadOnlyDictionary<uint, int> baseline)
    {
        var ids = new SortedSet<uint>(candidate.Keys);
        ids.UnionWith(baseline.Keys);

        var rows = new List<(uint Id, int Candidate, int Baseline)>();
        foreach (var id in ids)
        {
            candidate.TryGetValue(id, out var mine);
            baseline.TryGetValue(id, out var theirs);
            if (mine != theirs)
                rows.Add((id, mine, theirs));
        }

        if (rows.Count == 0)
        {
            Console.WriteLine("plan-model-reading: actions identical on both arms");
            return;
        }

        rows.Sort((left, right) => Math.Abs(right.Candidate - right.Baseline)
            .CompareTo(Math.Abs(left.Candidate - left.Baseline)));

        foreach (var row in rows)
        {
            var delta = row.Candidate - row.Baseline;
            Console.WriteLine(
                $"plan-model-reading: action {EpisodeResult.ActionName(row.Id),-20} id={row.Id,-6} "
                + $"candidate={row.Candidate,4} baseline={row.Baseline,4} delta={delta:+0;-0;0}");
        }
    }
}
