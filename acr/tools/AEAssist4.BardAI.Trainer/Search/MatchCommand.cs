using System.Globalization;
using System.Text.Json;

using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// `search match`：一次显式的自对弈匹配——候选对某个对手，同一批副本上配对，
/// 打印 G1（威力不劣）、G2（窗伤害更好）与 G3（原则账不劣）；给了 `--hard-set` 时再加 G4。
///
/// <para>
/// 它不写冠军、不改联赛，只把"这一对到底谁赢"摊开；`matches.jsonl` 由搜索循环（`--self-play=on`）写。
/// 用法：
/// <code>
/// search match --challenger=artifacts/search/champion.json --opponent=artifacts/self-play/default/league/&lt;hash&gt;.json
///              --set=reference [--copies=20] [--landscape=auto] [--constraint-profile=all] [--threads=8]
///              [--candidate-profile=&lt;档&gt;] [--hard-set=artifacts/self-play/default/hard-set.json]
/// </code>
/// 退出码：0 跑完（不管判接受还是拒绝）；2 参数错误 / 文件读不动 / 数据缺失。
/// </para>
/// </summary>
internal static class MatchCommand
{
    /// <summary>入口。</summary>
    /// <param name="args">完整命令行（`search match …`）。</param>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        try
        {
            var request = Request.Parse(args[2..]);
            var challenger = LoadAssembly(request.ChallengerPath);
            var opponent = LoadAssembly(request.OpponentPath);
            var dataRoot = RepositoryPath.Resolve(ScenarioConstants.DataRoot);

            var match = SelfPlayJudge.Evaluate(
                dataRoot,
                request.Set,
                request.Copies,
                request.Landscape,
                challenger,
                opponent,
                request.Profile,
                request.Threads,
                request.CandidateProfile);

            IReadOnlyList<HardSetObservation>? hardRows = null;
            if (request.HardSetPath is not null)
            {
                var hardSet = HardSetStore.Load(request.HardSetPath);
                hardRows = SelfPlayJudge.EvaluateHardSet(
                    dataRoot,
                    hardSet,
                    request.Landscape,
                    challenger,
                    opponent,
                    request.Profile,
                    request.Threads,
                    candidateProfile: request.CandidateProfile);
                match = match with { HardSet = SelfPlayJudge.JudgeHardSet(hardRows) };
            }

            Console.WriteLine($"match challenger={match.Challenger}");
            Console.WriteLine($"match opponent={match.Opponent}");
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"match set={match.Eval.Set} n={match.Eval.Copies} landscape={request.Landscape} "
                + $"profile={request.Profile} candidateProfile={request.CandidateProfile ?? request.Profile} "
                + $"decisionChanges={match.Eval.DecisionChanges}"));

            PrintGate("g1", match.Potency);
            PrintGate("g2", match.Damage);
            PrintGate("g3", match.Principles);
            if (match.HardSet is not null)
            {
                PrintGate("g4", match.HardSet);
                foreach (var row in hardRows!)
                {
                    Console.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"match hard {row.Entry.Set}#{row.Entry.Rank} {row.Entry.Category}/{row.Entry.Lane}[{row.Entry.LaneIndex}] "
                        + $"at={row.Entry.AtMs} dPotency={row.DeltaPotency:0.###}"));
                }
            }

            // 逐副本明细：与 `eval scenario` 的逐副本读数同源（同一条 RunOne 路径），
            // 只是这里两侧都跑策略、参考侧只用来钉住同一个世界。
            foreach (var replica in match.Eval.Replicas)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"match replica rank={replica.Rank} dRatio={replica.DeltaRatio:0.#####} "
                    + $"dPotency={replica.DeltaPotency:0.###} dDamage={replica.DeltaDamage:0.###} "
                    + $"sameDecision={(replica.SameDecision ? "yes" : "no")}"));
            }

            Console.WriteLine($"match verdict {(match.Accepted ? "accept" : "reject")}");
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static void PrintGate(string gate, GateVerdict verdict) =>
        Console.WriteLine($"match gate {gate} {(verdict.Passed ? "pass" : "fail")} {verdict.Detail}");

    /// <summary>
    /// 读一份装配：既接受 `paired-assembly-v1` 快照 / `scenario-v1` 报告，也接受联赛成员
    /// （`self-play-league-v1`，装配嵌在 `policy` 段里）。
    /// </summary>
    private static PolicyAssembly LoadAssembly(string path)
    {
        var target = RepositoryPath.Resolve(path);
        if (!File.Exists(target))
            throw new InvalidDataException($"assembly file not found: '{path}'.");

        var json = File.ReadAllText(target);
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("schema", out var schema)
                && schema.ValueKind == JsonValueKind.String
                && string.Equals(schema.GetString(), LeagueSnapshot.SchemaVersion, StringComparison.Ordinal))
            {
                return LeagueStore.Parse(json, path).Assembly;
            }
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"'{path}' is not valid JSON: {exception.Message}");
        }

        return PolicySnapshot.Parse(json, path);
    }

    /// <summary>命令行请求。</summary>
    private sealed record Request(
        string ChallengerPath,
        string OpponentPath,
        string Set,
        int Copies,
        string Landscape,
        BardConstraintProfile Profile,
        int Threads,
        string? HardSetPath,
        BardConstraintProfile? CandidateProfile = null)
    {
        public static Request Parse(string[] args)
        {
            string? challenger = null;
            string? opponent = null;
            string? hardSet = null;
            var set = ScenarioConstants.TrainSets[0];
            var copies = 20;
            var landscape = "auto";
            var profile = BardConstraintProfile.Default;
            BardConstraintProfile? candidateProfile = null;
            var threads = 8;

            foreach (var arg in args)
            {
                if (TryValue(arg, "--challenger", out var challengerValue))
                    challenger = challengerValue;
                else if (TryValue(arg, "--opponent", out var opponentValue))
                    opponent = opponentValue;
                else if (TryValue(arg, "--set", out var setValue))
                    set = setValue;
                else if (TryValue(arg, "--copies", out var copiesValue))
                    copies = ParseInt(copiesValue, "--copies");
                else if (TryValue(arg, "--landscape", out var landscapeValue))
                    landscape = landscapeValue;
                else if (TryValue(arg, "--constraint-profile", out var profileValue))
                {
                    if (!BardConstraintProfile.TryParse(profileValue, out profile))
                        throw new ArgumentException($"--constraint-profile '{profileValue}' is not a known profile.");
                }
                else if (TryValue(arg, "--candidate-profile", out var candidateValue))
                {
                    if (!BardConstraintProfile.TryParse(candidateValue, out var parsedCandidate))
                        throw new ArgumentException($"--candidate-profile '{candidateValue}' is not a known profile.");
                    candidateProfile = parsedCandidate;
                }
                else if (TryValue(arg, "--threads", out var threadsValue))
                    threads = ParseInt(threadsValue, "--threads");
                else if (TryValue(arg, "--hard-set", out var hardSetValue))
                    hardSet = hardSetValue;
                else
                    throw new ArgumentException($"unknown option '{arg}' for 'search match'.");
            }

            if (string.IsNullOrWhiteSpace(challenger))
                throw new ArgumentException("--challenger=<snapshot path> is required.");
            if (string.IsNullOrWhiteSpace(opponent))
                throw new ArgumentException("--opponent=<snapshot path> is required.");
            if (copies < 1)
                throw new ArgumentException("--copies must be at least 1.");
            if (threads < 1)
                throw new ArgumentException("--threads must be at least 1.");

            return new Request(challenger, opponent, set, copies, landscape, profile, threads, hardSet, candidateProfile);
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
