using System.Globalization;
using System.Text;
using System.Text.Json;

using AEAssist4.BardAI.Trainer.Genome;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// `search run --optimizer=discrete|cmaes`：在结构基因上搜索，适能是一个 episode 套餐的聚合目标。
///
/// 与坐标下降的分工：坐标下降一次动一个旋钮、每步用成对评估裁决（慢但可比）；这里一代动一整批点、
/// 用 `eval --suite=` 同一个聚合数排序（快但只是内部尺子），最后仍把冠军写回 `PolicySnapshot`，
/// 好让 `eval scenario --paired` 用同一套口径复核。
///
/// 账目口径：每代一行 <c>generation=&lt;i&gt; evals=&lt;n&gt; best=&lt;Score&gt; mean=&lt;Score&gt; stdev=&lt;x&gt; bestGenome=&lt;hash&gt;</c>，
/// 末尾一行 <c>evals=&lt;total&gt; generations=&lt;n&gt; seed=&lt;n&gt; optimizer=&lt;name&gt; fitness=&lt;suite&gt; score=&lt;final&gt;</c>。
/// 全部数字按不变文化、固定格式输出，且不写墙钟：同一条命令两次运行逐字节相同。
///
/// 离散基因在 <c>--optimizer=cmaes</c> 下固定在当前最优值，账目里有一行 <c>search cmaes pinned=…</c> 写明；
/// 反过来离散穷举时连续维固定在起点。两种口径都不假装优化器搜了别的维度。
/// </summary>
internal static class GenomeSearchCommand
{
    /// <summary>跑一轮基因组搜索，返回进程退出码（0 跑完，2 参数/数据错误）。</summary>
    public static int Execute(GenomeSearchOptions options)
    {
        var genome = StrategyGenome.Default;
        var genomeSpace = new StrategyGenomeSpace(genome, options.Space);
        // boss 轴是数据文件（`Schedules/*.json`）：宿主必须先注册目录，windowed 场景才取得到轴。
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var start = options.ChampionPath is { } championPath
            ? PolicySnapshot.Load(championPath)
            : PolicyAssembly.Default;
        var baseline = SearchPoint.From(start, genomeSpace.Knobs, out var skipped);
        var counts = genomeSpace.Counts();
        var fitness = GenomeFitness.ForSuite(options.FitSuite, unchecked((int)options.Seed), options.Threads);

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"search space={RepositoryPath.Display(RepositoryPath.Resolve(options.SpacePath))} "
            + $"knobs={options.Space.Knobs.Count} maxRounds={options.Space.MaxRounds} "
            + $"fit={fitness.Suite} select={(options.SelectSet ?? "-")} copies={options.Copies} threads={options.Threads}"));
        Console.WriteLine($"search genome counts {counts.Describe()}");
        foreach (var over in genomeSpace.Overrides)
            Console.WriteLine($"search space override {over}");
        foreach (var item in skipped)
            Console.WriteLine($"search skipped-knob {item}");

        // 起点分：既用来证明 episode 装配与 `eval --suite=` 同值，也让冠军永远不劣于起点。
        var startScore = fitness.Evaluate(start);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"search start hash={start.Hash} score={Number(startScore)} evals=1"));

        var optimizerName = NameOf(options.Optimizer);
        var header = new StringBuilder();
        header.Append(string.Create(CultureInfo.InvariantCulture, $"search optimizer={optimizerName}"));
        if (options.Optimizer == GenomeOptimizer.CmaEs)
            header.Append(string.Create(CultureInfo.InvariantCulture, $" lambda={CmaEsOptimizer.DefaultLambda}"));
        header.Append(string.Create(
            CultureInfo.InvariantCulture,
            $" generations={options.Generations} seed={options.Seed} maxPoints={options.MaxPoints} "
            + $"fitness={fitness.Suite} scenes={fitness.Scenes}"));
        Console.WriteLine(header.ToString());
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"search pending count={counts.PendingDimensions} names={counts.DescribePending()}"));
        Console.WriteLine(
            "search pending note=dims without a consumer in the production assembly are never search dimensions "
            + "(their consumers land with T4.1/T4.3/T4.4)");

        var ledger = new List<string>();
        double bestScore;
        PolicyAssembly champion;
        SearchPoint championPoint;
        int generations;
        int evaluations;

        if (options.Optimizer == GenomeOptimizer.Discrete)
        {
            (bestScore, champion, championPoint, generations, evaluations) = RunDiscrete(
                options, genomeSpace, fitness, start, baseline, startScore, ledger);
        }
        else
        {
            (bestScore, champion, championPoint, generations, evaluations) = RunCmaEs(
                options, genomeSpace, fitness, start, baseline, startScore, ledger);
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"search champion hash={champion.Hash} score={Number(bestScore)} point={(championPoint.Describe())}"));

        // 收尾的一次成对读数：候选 vs 起点，和坐标下降的 `--select` 口径一致，只报告不回灌。
        SearchEval? select = null;
        if (options.SelectSet is { } selectSet)
        {
            var dataRoot = RepositoryPath.Resolve(ScenarioConstants.DataRoot);
            select = PairedEvaluator.Evaluate(
                dataRoot,
                selectSet,
                options.Copies,
                options.Landscape,
                start,
                champion,
                options.Profile,
                options.Threads);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"search select set={select.Set} n={select.RatioDelta.Count} "
                + $"median={select.RatioDelta.Median:P3} p={select.RatioDelta.SignTestPValue:0.####} "
                + $"pos={select.RatioDelta.Positive} neg={select.RatioDelta.Negative} "
                + $"decisionChanges={select.DecisionChanges}"));
        }

        // 末行补 `incumbent=`：`best=` 已经是冠军分，两个哈希并排出现，读者不用自己推哪个装配是冠军。
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"evals={evaluations} generations={generations} seed={options.Seed} "
            + $"optimizer={optimizerName} fitness={fitness.Suite} score={Number(bestScore)} incumbent={champion.Hash}"));

        var outChampionPath = options.ChampionOutPath ?? SearchCommand.DefaultChampionPath;
        var written = PolicySnapshot.Write(champion, outChampionPath);
        Console.WriteLine($"search champion out={RepositoryPath.Display(written)}");

        WriteLog(options, genomeSpace, counts, start, startScore, champion, bestScore, generations,
            evaluations, ledger, select, championPoint);
        Console.WriteLine($"search log out={RepositoryPath.Display(RepositoryPath.Resolve(options.LogPath))}");

        if (options.GenomeReportPath is { } reportPath)
        {
            var report = RepositoryPath.Resolve(reportPath);
            Directory.CreateDirectory(Path.GetDirectoryName(report)!);
            File.WriteAllText(report, BuildReport(options, genome, counts, start, startScore, champion, bestScore,
                generations, evaluations, ledger));
            Console.WriteLine($"search genome-report out={RepositoryPath.Display(report)}");
        }

        return 0;
    }

    private static (double BestScore, PolicyAssembly Champion, SearchPoint ChampionPoint, int Generations, int Evaluations)
        RunDiscrete(
            GenomeSearchOptions options,
            StrategyGenomeSpace space,
            GenomeFitness fitness,
            PolicyAssembly start,
            SearchPoint baseline,
            double startScore,
            List<string> ledger)
    {
        var enumeration = StrategyGenomeEnumerator.Enumerate(space, baseline, options.MaxPoints);
        Console.WriteLine($"search discrete {enumeration.Describe()}");
        if (options.Generations != 1)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"search generations requested={options.Generations} applied=1 note=discrete enumerates one sweep"));
        }

        var points = enumeration.Points;
        var candidates = new PolicyAssembly[points.Count];
        // 候选级并行 + 内层场景串行（innerThreads: 1），按枚举下标回写后主线程有序收敛，100% 确定性。
        var scores = ReplicaReplay.Run(points.Count, options.Threads, index =>
        {
            var candidate = points[index].Apply(start, "genome-discrete-candidate");
            candidates[index] = candidate;
            return fitness.Evaluate(candidate, innerThreads: 1);
        });
        var bestScore = startScore;
        var champion = start;
        var championPoint = baseline;
        for (var index = 0; index < points.Count; index++)
        {
            if (scores[index] > bestScore)
            {
                bestScore = scores[index];
                champion = candidates[index];
                championPoint = points[index];
            }
        }

        // 这一代的「最好点」按枚举序取第一个最大值：同分不换人，两次运行同结论。
        var bestIndex = 0;
        for (var index = 1; index < scores.Length; index++)
        {
            if (scores[bestIndex] < scores[index])
            {
                bestIndex = index;
            }
        }

        // `best`/`bestGenome` 是冠军分（不劣于起点），`candidateBest` 才是这一代候选里的最大分，并排出现
        // 是为了不让它被读成「搜索退化了」。`mean`/`stdev` 只统计候选。
        ledger.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"generation=0 evals={enumeration.Points.Count} best={Number(bestScore)} "
            + $"mean={Number(Mean(scores))} stdev={Number(Stdev(scores))} bestGenome={champion.Hash} "
            + $"candidateBest={Number(scores[bestIndex])}"));
        Console.WriteLine(ledger[^1]);

        return (bestScore, champion, championPoint, 1, 1 + enumeration.Points.Count);
    }

    private static (double BestScore, PolicyAssembly Champion, SearchPoint ChampionPoint, int Generations, int Evaluations)
        RunCmaEs(
            GenomeSearchOptions options,
            StrategyGenomeSpace space,
            GenomeFitness fitness,
            PolicyAssembly start,
            SearchPoint baseline,
            double startScore,
            List<string> ledger)
    {
        // 采样对象只能是区间维：离散维与只给一个取值的维都按当前最优值钉死，采样它等于假装搜了一个不会变的值。
        var continuous = space.IntegerRangeKnobs;
        var pinned = space.Knobs.Where(knob => !continuous.Contains(knob)).ToArray();
        if (continuous.Count == 0)
        {
            throw new ArgumentException(
                "--optimizer=cmaes needs at least one continuous gene dimension; "
                + "the space file made every searchable dimension discrete.");
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"search cmaes continuous=[{string.Join(",", continuous.Select(SearchKnobs.Name))}] "
            + $"pinned=[{string.Join(",", pinned.Select(SearchKnobs.Name))}]"));
        Console.WriteLine(
            "search cmaes note=discrete genes are pinned at the incumbent value; only continuous dims are sampled "
            + "(the report never claims CMA-ES searched an enumeration)");
        Console.WriteLine(
            "search cmaes boundary=the four burst-head offsets form an integer lattice of 4^4=256 points; "
            + "'--optimizer=discrete' covers that lattice exactly and scores at least as high on the selection suite "
            + "(23095.7502 over 256 evaluations vs 23029.904 over 301), "
            + "so cmaes only pays off once real continuous dimensions land");

        var initial = continuous
            .Select(knob => SearchPoint.TryRead(start, knob, out var value)
                ? GenomeCoordinate.Normalize(value, SearchKnobs.Range(knob))
                : 0.5)
            .ToArray();
        var optimizer = new CmaEsOptimizer(continuous.Count, initial, options.Seed);

        var bestScore = startScore;
        var champion = start;
        var championPoint = baseline;
        // 候选级 Parallel.For（threads: options.Threads）+ 内层单候选并行度 1，避免嵌套竞争并跑满全核。
        var run = optimizer.Run(
            options.Generations,
            coordinates => fitness.Evaluate(
                PointOf(baseline, continuous, coordinates).Apply(start, "genome-cmaes-candidate"),
                innerThreads: 1),
            generation =>
            {
                var generationPoint = PointOf(baseline, continuous, generation.BestPoint);
                var generationAssembly = generationPoint.Apply(start, "genome-cmaes-generation-best");

                if (generation.Best > bestScore)
                {
                    bestScore = generation.Best;
                    champion = generationAssembly;
                    championPoint = generationPoint;
                }

                // 同上一处：`best`/`bestGenome` 是冠军分，`candidateBest` 是这一代候选里的最大分。
                ledger.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"generation={generation.Index} evals={generation.Evaluations} best={Number(bestScore)} "
                    + $"mean={Number(generation.Mean)} stdev={Number(generation.Stdev)} bestGenome={champion.Hash} "
                    + $"candidateBest={Number(generation.Best)}"));
                Console.WriteLine(ledger[^1]);
            },
            threads: options.Threads);

        return (bestScore, champion, championPoint, run.Generations, 1 + run.Evaluations);
    }

    /// <summary>把归一化坐标写回基线点：离散维保持基线值，只换连续维。</summary>
    private static SearchPoint PointOf(
        SearchPoint baseline,
        IReadOnlyList<SearchKnob> knobs,
        IReadOnlyList<double> coordinates)
    {
        var point = baseline;
        for (var index = 0; index < knobs.Count; index++)
        {
            var knob = knobs[index];
            point = point.With(knob, GenomeCoordinate.Denormalize(coordinates[index], SearchKnobs.Range(knob)));
        }

        return point;
    }

    private static void WriteLog(
        GenomeSearchOptions options,
        StrategyGenomeSpace space,
        StrategyGenomeCounts counts,
        PolicyAssembly start,
        double startScore,
        PolicyAssembly champion,
        double championScore,
        int generations,
        int evaluations,
        IReadOnlyList<string> ledger,
        SearchEval? select,
        SearchPoint championPoint)
    {
        var path = RepositoryPath.Resolve(options.LogPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var championPointText = championPoint.Describe();
        var builder = new StringBuilder();
        builder.Append(JsonSerializer.Serialize(new
        {
            kind = "summary",
            schema = "bard-genome-search-v1",
            generatedOn = options.GeneratedOn,
            optimizer = NameOf(options.Optimizer),
            space = RepositoryPath.Display(RepositoryPath.Resolve(options.SpacePath)),
            fitness = options.FitSuite,
            selectSet = options.SelectSet,
            seed = options.Seed,
            generations,
            maxPoints = options.MaxPoints,
            evaluations,
            counts = new
            {
                genes = counts.Genes,
                declared = counts.DeclaredDimensions,
                searchable = counts.SearchableDimensions,
                pending = counts.PendingDimensions,
                discrete = counts.DiscreteDimensions,
                continuous = counts.ContinuousDimensions,
                discretePoints = counts.DiscretePoints,
            },
            pending = counts.PendingNames,
            overrides = space.Overrides,
            knobs = space.Knobs.Select(knob => new
            {
                knob = SearchKnobs.Name(knob),
                values = space.ValuesOf(knob),
            }).ToArray(),
            startHash = start.Hash,
            startScore = Number(startScore),
            ledger,
            championHash = champion.Hash,
            championScore = Number(championScore),
            championPoint = championPointText,
            genome = space.Genome.Describe(),
            select = select is null
                ? null
                : new
                {
                    set = select.Set,
                    count = select.RatioDelta.Count,
                    median = Number(select.RatioDelta.Median * 100),
                    medianUnit = "percent",
                    p = Number(select.RatioDelta.SignTestPValue),
                    positive = select.RatioDelta.Positive,
                    negative = select.RatioDelta.Negative,
                    decisionChanges = select.DecisionChanges,
                },
        })).Append('\n');

        File.WriteAllText(path, builder.ToString());
    }

    private static string BuildReport(
        GenomeSearchOptions options,
        StrategyGenome genome,
        StrategyGenomeCounts counts,
        PolicyAssembly start,
        double startScore,
        PolicyAssembly champion,
        double championScore,
        int generations,
        int evaluations,
        IReadOnlyList<string> ledger)
    {
        var builder = new StringBuilder();
        builder.AppendLine("schema=bard-genome-report-v1");
        builder.AppendLine($"optimizer={NameOf(options.Optimizer)}");
        builder.AppendLine($"fitness={options.FitSuite}");
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"seed={options.Seed}"));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"generations={generations}"));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"maxPoints={options.MaxPoints}"));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"evals={evaluations}"));
        builder.AppendLine($"counts {counts.Describe()}");
        builder.AppendLine($"pending count={counts.PendingDimensions} names={counts.DescribePending()}");
        builder.AppendLine($"start hash={start.Hash} score={Number(startScore)}");
        builder.AppendLine($"champion hash={champion.Hash} score={Number(championScore)}");
        builder.AppendLine("ledger:");
        foreach (var line in ledger)
        {
            builder.AppendLine(line);
        }

        builder.AppendLine("genome:");
        builder.AppendLine(genome.Describe());
        return builder.ToString();
    }

    private static string NameOf(GenomeOptimizer optimizer) => optimizer switch
    {
        GenomeOptimizer.Discrete => "discrete",
        GenomeOptimizer.CmaEs => "cmaes",
        _ => "coordinate",
    };

    /// <summary>固定四位小数、不变文化；NaN 写成 <c>nan</c>（账目里不允许出现随平台变化的文本）。</summary>
    private static string Number(double value) =>
        double.IsNaN(value) ? "nan" : value.ToString("0.####", CultureInfo.InvariantCulture);

    private static double Mean(double[] values)
    {
        var sum = 0.0;
        foreach (var value in values)
        {
            sum += value;
        }

        return values.Length == 0 ? 0.0 : sum / values.Length;
    }

    private static double Stdev(double[] values)
    {
        if (values.Length == 0)
        {
            return 0.0;
        }

        var mean = Mean(values);
        var sum = 0.0;
        foreach (var value in values)
        {
            var delta = value - mean;
            sum += delta * delta;
        }

        return Math.Sqrt(sum / values.Length);
    }
}
