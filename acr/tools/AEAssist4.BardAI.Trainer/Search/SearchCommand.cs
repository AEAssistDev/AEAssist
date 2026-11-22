using System.Globalization;
using System.Text;
using System.Text.Json;

using AEAssist.ACR.BardAI.Decision;

using AEAssist4.BardAI.Trainer.Genome;
using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// `search run`：自己和自己比的自主探索入口。
///
/// <para>
/// 它不读 FFLogs 参考序列的任何读数——参考侧只在同一个世界里重放一遍，用来保证两侧分母相同。
/// 因此参考数据丢了也照跑：这正是"数据一丢就没有尺子"那个脆弱点的补丁。
/// </para>
/// <para>
/// 用法：
/// <code>
/// search run --space=acr/config/search-space.json --generated-on=&lt;date&gt;
///            [--champion=artifacts/search/champion.json]   # 从上一轮冠军继续，缺省 = 出厂装配
///            [--fit=reference] [--select=reference-101]    # 拟合 / 确认两集，封存集一律拒绝
///            [--verify=reference-102]                      # 事后核对：一条循环没读过的轴，只报告不回灌
///            [--league=artifacts/self-play/default/league] # 把冠军连同相对起点的读数入册（只增不改）
///            [--tag=default]                               # 联赛批次标签
///            [--self-play=on|off]                          # off（缺省）= 现搜索行为逐位不变
///            [--self-play-matches=3]                       # 自对弈这一轮最多打几场（预算按场计）
///            [--self-play-dir=artifacts/self-play/default] # ledger 与报告落点，缺省按 tag 推出
///            [--hard-set=artifacts/self-play/default/hard-set.json]  # 给了才跑 G4
///            [--copies=20] [--landscape=auto] [--constraint-profile=all]
///            [--threads=8] [--budget=200] [--max-rounds=3]
///            [--log=artifacts/search/champion-log.jsonl] [--champion-out=artifacts/search/champion.json]
///            [--verbose]
/// </code>
/// 退出码：0 跑完（不管有没有接受任何一项）；2 参数错误 / 数据缺失 / 装配读不动。
/// </para>
/// </summary>
internal static class SearchCommand
{
    /// <summary>账目默认落点（JSONL，一行一次尝试）。</summary>
    public const string DefaultLogPath = "artifacts/search/champion-log.jsonl";

    /// <summary>冠军默认落点（`PolicySnapshot` 格式，可直接喂给 `eval scenario --paired`）。</summary>
    public const string DefaultChampionPath = "artifacts/search/champion.json";

    /// <summary>一轮自对弈默认挑几个联赛成员当对手。</summary>
    public const int PfspOpponents = 3;

    /// <summary>入口。</summary>
    /// <param name="args">完整命令行（`search run …`）。</param>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length >= 2 && string.Equals(args[1], "match", StringComparison.OrdinalIgnoreCase))
            return MatchCommand.Run(args);
        if (args.Length >= 2 && string.Equals(args[1], "hard-set", StringComparison.OrdinalIgnoreCase))
            return HardSetCommand.Run(args);
        if (args.Length >= 2 && string.Equals(args[1], "genome", StringComparison.OrdinalIgnoreCase))
            return GenomeCommand.Run(args);
        if (args.Length < 2 || !string.Equals(args[1], "run", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("usage: search run --space=<path> --generated-on=<yyyy-mm-dd> [--champion=<path>] …");
            Console.Error.WriteLine("       search run … [--optimizer=coordinate|discrete|cmaes] [--generations=<n>] [--seed=<n>] [--max-points=<n>] [--genome-report=<path>]");
            Console.Error.WriteLine("       search match --challenger=<path> --opponent=<path> [--set=<name>] [--hard-set=<path>] …");
            Console.Error.WriteLine("       search hard-set --report=<deviation json> --generated-on=<yyyy-mm-dd> [--out=<path>] …");
            Console.Error.WriteLine("       search genome [--space=<path>] [--allow-research]");
            return 2;
        }

        try
        {
            var request = Request.Parse(args[2..]);

            // `search` 不走 `CliOptions`，机制档位（研究档）没有别处可配：显式给了就在这里生效。
            if (request.AllowResearch)
                TrainingWorld.Configure(true);

            return Execute(request);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static int Execute(Request request)
    {
        // 基因组模式先按「未接线维度」把 space 文件里那类名字单独拒掉：它们不是旋钮，
        // 交给空间解析器只会得到一句 `unknown knob`，与拼错字混在一起就是误导。
        if (request.Optimizer != GenomeOptimizer.Coordinate)
        {
            StrategyGenomeSpace.RejectPendingKnobNames(request.SpacePath, StrategyGenome.Default);
        }

        var space = SearchSpace.Load(request.SpacePath);
        var start = request.ChampionPath is { } championPath
            ? PolicySnapshot.Load(championPath)
            : PolicyAssembly.Default;

        // 结构基因搜索走自己的账目与适能（episode 聚合），坐标下降那条路一个字节都不变。
        if (request.Optimizer != GenomeOptimizer.Coordinate)
        {
            return GenomeSearchCommand.Execute(new GenomeSearchOptions(
                request.Optimizer,
                request.SpacePath,
                space,
                request.GeneratedOn,
                request.ChampionPath,
                request.FitSet,
                string.Equals(request.SelectSet, "none", StringComparison.Ordinal) ? null : request.SelectSet,
                request.VerifySet,
                request.Copies,
                request.Landscape,
                request.Profile,
                request.Threads,
                request.Seed,
                request.Generations,
                request.MaxPoints,
                request.LogPath,
                request.ChampionOutPath,
                request.GenomeReportPath));
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"search space={RepositoryPath.Display(RepositoryPath.Resolve(request.SpacePath))} "
            + $"knobs={space.Knobs.Count} maxRounds={space.MaxRounds} fit={request.FitSet} select={request.SelectSet} "
            + $"copies={request.Copies} budget={request.Budget} threads={request.Threads}"));
        Console.WriteLine($"search start {start.Describe()}");

        // 联赛名册与 PFSP 预览：还没有对阵账时胜率一律缺省 0.5、权重均匀；
        // 先把"下一轮会拿谁当对手"打出来，避免真正开打时才发现抽签口径不对。
        if (request.LeaguePath is { } leagueDirectory)
        {
            var members = LeagueStore.LoadAll(leagueDirectory);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"search league path={RepositoryPath.Display(RepositoryPath.Resolve(leagueDirectory))} members={members.Count}"));

            if (members.Count > 0)
            {
                var rates = new Dictionary<string, double>(StringComparer.Ordinal);
                var marginal = PfspSampler.Weights(members, rates);
                var weightOf = new Dictionary<string, double>(StringComparer.Ordinal);
                for (var i = 0; i < members.Count; i++)
                    weightOf[members[i].Fingerprint] = marginal[i];

                var picks = PfspSampler.Pick(members, rates, PfspOpponents, new Random(PfspSampler.SeedFor(request.Tag, 1)));
                foreach (var pick in picks)
                {
                    Console.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"search pfsp round=1 opponent={pick.Fingerprint} weight={weightOf[pick.Fingerprint]:0.####}"));
                }
            }
        }

        var dataRoot = RepositoryPath.Resolve(ScenarioConstants.DataRoot);

        // L1 提案：有就只用来排尝试顺序。它不否决旋钮、不给值，判据仍是两道闸。
        var regret = request.RegretPath is { } regretPath ? RegretProposal.Load(regretPath) : null;
        if (regret is not null)
            Console.WriteLine($"search regret {regret.Describe()}");

        var outcome = ChampionLoop.Run(
            dataRoot,
            space,
            start,
            request.FitSet,
            request.SelectSet,
            request.Copies,
            request.Landscape,
            request.Profile,
            request.Threads,
            request.Budget,
            line => Console.WriteLine(line),
            regret?.Priority);

        // 自对弈轮：只有显式 `--self-play=on` 才跑。off 时下面一个字节都不多写，
        // 这就是"`--self-play=off` 与不开自对弈的搜索逐位相同"的落点。
        SelfPlayRoundResult? selfPlay = null;
        if (request.SelfPlay)
        {
            if (request.LeaguePath is not { } leagueForSelfPlay)
                throw new ArgumentException("--self-play=on needs --league=<dir>: the opponents are its members.");

            var members = LeagueStore.LoadAll(leagueForSelfPlay);
            var hardSet = request.HardSetPath is { } hardSetPath ? HardSetStore.Load(hardSetPath) : null;
            selfPlay = SelfPlayRound.Run(
                dataRoot,
                new SelfPlayOptions(
                    request.SelfPlayDirectory ?? Path.Combine("artifacts", "self-play", request.Tag),
                    request.SelfPlayMatches,
                    request.HardSetPath,
                    null),
                request.GeneratedOn,
                request.Tag,
                outcome.Champion,
                start,
                members,
                hardSet,
                outcome.Trials,
                request.SelectSet,
                request.Copies,
                request.Landscape,
                request.Profile,
                request.Threads);

            if (!selfPlay.Promoted)
                outcome = outcome with { Champion = start };

            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"search self-play opponents={selfPlay.Opponents.Count} promoted={(selfPlay.Promoted ? "yes" : "no")} "
                + $"matches={selfPlay.Matches.Count}"));
            Console.WriteLine($"search self-play verdict {selfPlay.Reason}");
            foreach (var match in selfPlay.Matches)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"search self-play match opponent={match.Opponent[..Math.Min(12, match.Opponent.Length)]} "
                    + $"g1={(match.Potency.Passed ? "pass" : "fail")} g2={(match.Damage.Passed ? "pass" : "fail")} "
                    + $"g3={(match.Principles.Passed ? "pass" : "fail")} "
                    + $"g4={(match.HardSet is null ? "-" : match.HardSet.Passed ? "pass" : "fail")} "
                    + $"verdict={(match.Accepted ? "accept" : "reject")}"));
            }

            Console.WriteLine($"search self-play ledger={selfPlay.LedgerPath}");
            Console.WriteLine($"search self-play report={selfPlay.ReportPath}");
        }

        // 可选的**事后**核对：用一条循环从未看过的轴读一次冠军对起点的差。
        // 它只报告、不回灌——看见了负值也不许回去改空间，那等于把这条轴也烧成训练集。
        var verify = request.VerifySet is { } verifySet
            ? PairedEvaluator.Evaluate(
                dataRoot,
                verifySet,
                request.Copies,
                request.Landscape,
                start,
                outcome.Champion,
                request.Profile,
                request.Threads)
            : null;

        // 可选的联赛入册：把这一代冠军连同"相对起点"的读数写进只增不改的目录。
        // 读数在这里重算而不是从 trial 里捡——trial 记的是"那一项改动"，联赛要的是"整代冠军"。
        LeagueSnapshot? league = null;
        string? leagueFile = null;
        if (request.LeaguePath is { } leagueOut)
        {
            var fitReading = PairedEvaluator.Evaluate(
                dataRoot, request.FitSet, request.Copies, request.Landscape,
                start, outcome.Champion, request.Profile, request.Threads);
            var selectReading = PairedEvaluator.Evaluate(
                dataRoot, request.SelectSet, request.Copies, request.Landscape,
                start, outcome.Champion, request.Profile, request.Threads);

            league = LeagueSnapshot.Create(
                request.GeneratedOn,
                request.Tag,
                outcome.Champion,
                outcome.ChampionPoint,
                [fitReading, selectReading]);

            // 同一个指纹可能早就是成员了（搜索没进项、冠军=起点）。这时不重写：
            // 联赛只增不改，而"读数"会随尺子版本变化（例如加上 ΔDamage 中位之后），
            // 让同一成员因读数演进被拒会把正常重跑卡死。
            var members = LeagueStore.LoadAll(leagueOut);
            if (members.Any(member => string.Equals(member.Fingerprint, league.Fingerprint, StringComparison.Ordinal)))
            {
                leagueFile = Path.Combine(leagueOut, LeagueStore.FileNameFor(league.Fingerprint));
            }
            else
            {
                leagueFile = LeagueStore.Append(leagueOut, league);
            }
        }

        WriteLog(request, space, start, outcome, verify, regret, league);
        var outChampionPath = request.ChampionOutPath ?? DefaultChampionPath;
        var written = PolicySnapshot.Write(outcome.Champion, outChampionPath);

        if (verify is not null)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"search verify set={verify.Set} n={verify.RatioDelta.Count} "
                + $"median={verify.RatioDelta.Median:P3} p={verify.RatioDelta.SignTestPValue:0.####} "
                + $"pos={verify.RatioDelta.Positive} neg={verify.RatioDelta.Negative} "
                + $"decisionChanges={verify.DecisionChanges}"));
        }

        var accepted = outcome.Trials.Count(trial => trial.Decision == "accepted");
        var rejected = outcome.Trials.Count(trial => trial.Decision == "rejected");
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"search done accepted={accepted} rejected={rejected} evaluations={outcome.Evaluations} "
            + $"converged={(outcome.Converged ? "yes" : "no")} championHash={outcome.Champion.Hash}"));
        foreach (var skipped in outcome.SkippedKnobs)
            Console.WriteLine($"search skipped-knob {skipped}");
        Console.WriteLine($"search champion out={RepositoryPath.Display(written)}");
        if (league is not null && leagueFile is not null)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"search league tag={league.Tag} member={league.Fingerprint} out={RepositoryPath.Display(leagueFile)}"));
        }

        Console.WriteLine($"search log out={RepositoryPath.Display(RepositoryPath.Resolve(request.LogPath))}");
        return 0;
    }

    /// <summary>
    /// 写账目：一行一次尝试，末行是汇总。**不带时钟**——`generatedOn` 由命令行给，
    /// 这样同一份空间与同一批数据跑两次得到逐字节相同的日志（与数据管道的 `--generated-on=` 同一条纪律）。
    /// </summary>
    private static void WriteLog(
        Request request,
        SearchSpace space,
        PolicyAssembly start,
        SearchOutcome outcome,
        SearchEval? verify,
        RegretProposal? regret = null,
        LeagueSnapshot? league = null)
    {
        var path = RepositoryPath.Resolve(request.LogPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var builder = new StringBuilder();
        foreach (var trial in outcome.Trials)
        {
            builder.Append(JsonSerializer.Serialize(new
            {
                kind = "trial",
                generatedOn = request.GeneratedOn,
                round = trial.Round,
                phase = trial.Phase,
                knob = trial.Knob,
                value = trial.Value,
                fitMedian = Number(trial.FitMedian),
                fitPValue = Number(trial.FitPValue),
                fitNegative = trial.FitNegative,
                fitCount = trial.FitCount,
                selectMedian = Number(trial.SelectMedian),
                selectPValue = Number(trial.SelectPValue),
                selectNegative = trial.SelectNegative,
                decision = trial.Decision,
                reason = trial.Reason,
                candidateHash = trial.CandidateHash,
                championHash = trial.ChampionHash,
            })).Append('\n');
        }

        builder.Append(JsonSerializer.Serialize(new
        {
            kind = "summary",
            generatedOn = request.GeneratedOn,
            schema = SearchSpace.SchemaVersion,
            space = RepositoryPath.Display(RepositoryPath.Resolve(request.SpacePath)),
            fitSet = request.FitSet,
            selectSet = request.SelectSet,
            copies = request.Copies,
            landscape = request.Landscape,
            constraintProfile = request.Profile.ToString(),
            threads = request.Threads,
            budget = request.Budget,
            evaluations = outcome.Evaluations,
            converged = outcome.Converged,
            accepted = outcome.Trials.Count(trial => trial.Decision == "accepted"),
            rejected = outcome.Trials.Count(trial => trial.Decision == "rejected"),
            startHash = start.Hash,
            championHash = outcome.Champion.Hash,
            champion = outcome.ChampionPoint.Describe(),
            knobs = space.Knobs.Select(range => new
            {
                knob = SearchKnobs.Name(range.Knob),
                values = range.Values,
            }).ToArray(),
            skippedKnobs = outcome.SkippedKnobs,
            regret = regret is null
                ? null
                : new
                {
                    path = RepositoryPath.Display(RepositoryPath.Resolve(request.RegretPath!)),
                    schema = regret.Schema,
                    priority = regret.Hints.Select(hint => new
                    {
                        knob = SearchKnobs.Name(hint.Knob),
                        positive = hint.PositivePoints,
                        tests = hint.Tests,
                        maxDeltaPercent = Number(hint.MaxDeltaPercent),
                        actions = hint.Actions,
                    }).ToArray(),
                    unexplained = regret.Unexplained,
                },
            verify = verify is null
                ? null
                : new
                {
                    set = verify.Set,
                    count = verify.RatioDelta.Count,
                    median = Number(verify.RatioDelta.Median),
                    p = Number(verify.RatioDelta.SignTestPValue),
                    positive = verify.RatioDelta.Positive,
                    negative = verify.RatioDelta.Negative,
                    decisionChanges = verify.DecisionChanges,
                },
            league = league is null
                ? null
                : new
                {
                    tag = league.Tag,
                    fingerprint = league.Fingerprint,
                    path = RepositoryPath.Display(LeagueStore.FileNameFor(league.Fingerprint)),
                    readings = league.Readings.Select(row => new
                    {
                        set = row.Set,
                        copies = row.Copies,
                        medianRatio = Number(row.DeltaRatioMedian),
                        medianPotency = Number(row.DeltaPotencyMedian),
                        positive = row.RatioPositive,
                        negative = row.RatioNegative,
                        p = Number(row.RatioPValue),
                    }).ToArray(),
                },
        })).Append('\n');

        File.WriteAllText(path, builder.ToString());
    }

    /// <summary>NaN 不能进 JSON；写成 null，让"没跑到这一步"与"读数是 0"区分开。</summary>
    private static double? Number(double? value) =>
        value is { } number && !double.IsNaN(number) && !double.IsInfinity(number) ? number : null;

    /// <summary>命令行请求。</summary>
    private sealed record Request(
        string SpacePath,
        string GeneratedOn,
        string? ChampionPath,
        string FitSet,
        string SelectSet,
        int Copies,
        string Landscape,
        BardConstraintProfile Profile,
        int Threads,
        int Budget,
        string LogPath,
        string? ChampionOutPath,
        string? VerifySet,
        bool Verbose,
        string? RegretPath = null,
        string? LeaguePath = null,
        string Tag = "default",
        bool SelfPlay = false,
        string? HardSetPath = null,
        int SelfPlayMatches = PfspOpponents,
        string? SelfPlayDirectory = null,
        GenomeOptimizer Optimizer = GenomeOptimizer.Coordinate,
        int Generations = 3,
        ulong Seed = ScenarioConstants.ProcSeed,
        int MaxPoints = 100,
        string? GenomeReportPath = null,
        bool AllowResearch = false)
    {
        /// <summary>解析；未知开关一律报错（踩过"静默忽略 `--json=`"的坑）。</summary>
        public static Request Parse(string[] args)
        {
            string? space = null;
            string? generatedOn = null;
            string? champion = null;
            string? championOut = null;
            string? verify = null;
            string? regret = null;
            string? league = null;
            var tag = "default";
            var fit = ScenarioConstants.TrainSets[0];
            var select = ScenarioConstants.TrainSets[1];
            var copies = 20;
            var landscape = "auto";
            var profile = BardConstraintProfile.Default;
            var threads = 8;
            var budget = 200;
            var logPath = DefaultLogPath;
            var verbose = false;
            var selfPlay = false;
            string? hardSet = null;
            string? selfPlayDirectory = null;
            var selfPlayMatches = PfspOpponents;
            var optimizer = GenomeOptimizer.Coordinate;
            int? generations = null;
            ulong? seed = null;
            int? maxPoints = null;
            string? genomeReport = null;
            var allowResearch = false;

            foreach (var arg in args)
            {
                if (TryValue(arg, "--space", out var spaceValue))
                    space = spaceValue;
                else if (TryValue(arg, "--generated-on", out var generatedValue))
                    generatedOn = generatedValue;
                else if (TryValue(arg, "--champion", out var championValue))
                    champion = championValue;
                else if (TryValue(arg, "--champion-out", out var championOutValue))
                    championOut = championOutValue;
                else if (TryValue(arg, "--verify", out var verifyValue))
                    verify = verifyValue;
                else if (TryValue(arg, "--regret", out var regretValue))
                    regret = regretValue;
                else if (TryValue(arg, "--league", out var leagueValue))
                    league = leagueValue;
                else if (TryValue(arg, "--tag", out var tagValue))
                    tag = tagValue;
                else if (TryValue(arg, "--fit", out var fitValue))
                    fit = fitValue;
                else if (TryValue(arg, "--select", out var selectValue))
                    select = selectValue;
                else if (TryValue(arg, "--copies", out var copiesValue))
                    copies = ParseInt(copiesValue, "--copies");
                else if (TryValue(arg, "--landscape", out var landscapeValue))
                    landscape = landscapeValue;
                else if (TryValue(arg, "--constraint-profile", out var profileValue))
                {
                    if (!BardConstraintProfile.TryParse(profileValue, out profile))
                        throw new ArgumentException($"--constraint-profile '{profileValue}' is not a known profile.");
                }
                else if (TryValue(arg, "--threads", out var threadsValue))
                    threads = ParseInt(threadsValue, "--threads");
                else if (TryValue(arg, "--budget", out var budgetValue))
                    budget = ParseInt(budgetValue, "--budget");
                else if (TryValue(arg, "--log", out var logValue))
                    logPath = logValue;
                else if (TryValue(arg, "--self-play", out var selfPlayValue))
                {
                    selfPlay = selfPlayValue switch
                    {
                        "on" => true,
                        "off" => false,
                        _ => throw new ArgumentException($"--self-play expects on|off (got '{selfPlayValue}')."),
                    };
                }
                else if (TryValue(arg, "--hard-set", out var hardSetValue))
                    hardSet = hardSetValue;
                else if (TryValue(arg, "--self-play-matches", out var matchesValue))
                    selfPlayMatches = ParseInt(matchesValue, "--self-play-matches");
                else if (TryValue(arg, "--self-play-dir", out var selfPlayDirectoryValue))
                    selfPlayDirectory = selfPlayDirectoryValue;
                else if (TryValue(arg, "--optimizer", out var optimizerValue))
                {
                    optimizer = optimizerValue switch
                    {
                        "coordinate" => GenomeOptimizer.Coordinate,
                        "discrete" => GenomeOptimizer.Discrete,
                        "cmaes" => GenomeOptimizer.CmaEs,
                        _ => throw new ArgumentException(
                            $"--optimizer expects coordinate|discrete|cmaes (got '{optimizerValue}')."),
                    };
                }
                else if (TryValue(arg, "--generations", out var generationsValue))
                    generations = ParseInt(generationsValue, "--generations");
                else if (TryValue(arg, "--seed", out var seedValue))
                    seed = ParseSeed(seedValue);
                else if (TryValue(arg, "--max-points", out var maxPointsValue))
                    maxPoints = ParseInt(maxPointsValue, "--max-points");
                else if (TryValue(arg, "--genome-report", out var genomeReportValue))
                    genomeReport = genomeReportValue;
                else if (string.Equals(arg, "--allow-research", StringComparison.Ordinal))
                    allowResearch = true;
                else if (string.Equals(arg, "--verbose", StringComparison.Ordinal))
                    verbose = true;
                else
                    throw new ArgumentException($"unknown option '{arg}' for 'search run'.");
            }

            if (string.IsNullOrWhiteSpace(space))
                throw new ArgumentException("--space=<path> is required.");
            if (string.IsNullOrWhiteSpace(generatedOn))
                throw new ArgumentException("--generated-on=<yyyy-mm-dd> is required (no wall clock in the log).");
            if (copies < 1)
                throw new ArgumentException("--copies must be at least 1.");
            if (threads < 1)
                throw new ArgumentException("--threads must be at least 1.");
            if (budget < 1)
                throw new ArgumentException("--budget must be at least 1.");
            if (selfPlayMatches < 1)
                throw new ArgumentException("--self-play-matches must be at least 1.");
            if (generations is < 1)
                throw new ArgumentException("--generations must be at least 1.");
            if (maxPoints is < 1)
                throw new ArgumentException("--max-points must be at least 1.");
            if (optimizer == GenomeOptimizer.Coordinate)
            {
                // 坐标下降的 `--fit` 是数据集名，走成对评估；今天的默认行为逐位不变。
                GuardSet(fit, "--fit");
                if (generations is not null || seed is not null || maxPoints is not null || genomeReport is not null)
                {
                    throw new ArgumentException(
                        "--generations / --seed / --max-points / --genome-report need --optimizer=discrete|cmaes.");
                }
            }
            else
            {
                // 基因组模式的 `--fit` 是 episode 套餐名：两套口径同名不同物，读错就静默换尺子。
                GuardGenomeFitness(fit);
            }

            // 基因组模式可以显式放弃收尾的成对读数（`--select=none`）：账目仍然完整，
            // 只是少了「候选 vs 起点」那一次裁决；坐标下降没有这个口子，`none` 不是数据集名。
            var skipSelect = optimizer != GenomeOptimizer.Coordinate
                && string.Equals(select, "none", StringComparison.Ordinal);
            if (!skipSelect)
                GuardSet(select, "--select");
            if (verify is not null)
            {
                GuardVerify(verify);
                if (string.Equals(verify, fit, StringComparison.Ordinal)
                    || string.Equals(verify, select, StringComparison.Ordinal))
                {
                    throw new ArgumentException(
                        $"--verify={verify} must be a set the loop did not read (fit={fit}, select={select}).");
                }
            }

            return new Request(
                space, generatedOn, champion, fit, select, copies, landscape, profile, threads, budget,
                logPath, championOut, verify, verbose, regret, league, tag, selfPlay, hardSet, selfPlayMatches,
                selfPlayDirectory,
                optimizer,
                generations ?? (optimizer == GenomeOptimizer.Discrete ? 1 : 3),
                seed ?? ScenarioConstants.ProcSeed,
                maxPoints ?? 100,
                genomeReport,
                allowResearch);
        }

        /// <summary>
        /// 基因组模式的 `--fit` 只认 episode 套餐名（`eval --suite=` 那一套）：求解器用它当内部尺子，
        /// 收尾的成对读数仍由 `--select` 的数据集负责。
        /// </summary>
        private static void GuardGenomeFitness(string suite)
        {
            if (!GenomeFitness.Suites.Contains(suite, StringComparer.Ordinal))
            {
                throw new ArgumentException(
                    $"--fit={suite} is not an episode suite ({string.Join(", ", GenomeFitness.Suites)}); "
                    + $"with --optimizer=discrete|cmaes, --fit names an episode suite, not a data set.");
            }
        }

        private static ulong ParseSeed(string text) =>
            ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw new ArgumentException($"--seed expects an unsigned integer (got '{text}').");

        /// <summary>
        /// 只许开发集。封存集（`reference-102` 与 `heldout-*`）一旦被搜索看过就不再是封存集，
        /// 所以在这里硬拒，而不是靠人记得。
        /// </summary>
        private static void GuardSet(string set, string option)
        {
            var heldOut = string.Equals(set, ScenarioConstants.HeldOutSet, StringComparison.Ordinal)
                || set.StartsWith("heldout", StringComparison.OrdinalIgnoreCase);
            if (heldOut)
            {
                throw new ArgumentException(
                    $"{option}={set} is a held-out set: the search must never look at it.");
            }

            if (!ScenarioConstants.SolvableSets.Contains(set, StringComparer.Ordinal))
            {
                throw new ArgumentException(
                    $"{option}={set} is not a training set ({string.Join(", ", ScenarioConstants.SolvableSets)}).");
            }
        }

        /// <summary>
        /// `--verify` 是事后核对，允许碰开发集里那条"循环没读过"的轴（默认就是 `reference-102`），
        /// 但封存集（`heldout-*`）仍一律拒绝：那条只能由最终验收整体消费一次。
        /// </summary>
        private static void GuardVerify(string set)
        {
            if (set.StartsWith("heldout", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"--verify={set} is a sealed set: only the final acceptance may look at it.");
            }

            if (!ScenarioConstants.SolvableSets.Contains(set, StringComparer.Ordinal)
                && !string.Equals(set, ScenarioConstants.HeldOutSet, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"--verify={set} is not a known dev set "
                    + $"({string.Join(", ", ScenarioConstants.SolvableSets)}, {ScenarioConstants.HeldOutSet}).");
            }
        }

        private static bool TryValue(string arg, string name, out string value)
        {
            var prefix = name + "=";
            if (!arg.StartsWith(prefix, StringComparison.Ordinal))
            {
                value = string.Empty;
                return false;
            }

            value = arg[prefix.Length..].Trim();
            if (value.Length == 0)
                throw new ArgumentException($"{name} expects a value.");

            return true;
        }

        private static int ParseInt(string text, string name) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw new ArgumentException($"{name} expects an integer (got '{text}').");
    }
}
