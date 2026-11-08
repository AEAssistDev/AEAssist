using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>一个 (集合, 组, 蓄力时长) 格子的配对读数。</summary>
public sealed record WindowOptionCell(
    string Set,
    string Group,
    int HorizonMs,
    int Pairs,
    double MedianDelta,
    double MeanDelta,
    double PositiveShare,
    double MeanGainWhenPositive);

/// <summary>`eval window-option` 的报告。</summary>
public sealed record WindowOptionReport(
    string Schema,
    string Question,
    string ModelHash,
    int Copies,
    IReadOnlyList<int> HorizonsMs,
    double NoiseLine,
    IReadOnlyList<WindowOptionCell> Cells,
    IReadOnlyList<WindowOptionCell> PerGroupOverSets,
    double OracleMeanDelta,
    string Verdict);

/// <summary>
/// `eval window-option`（P2a 离线标定，不写线上代码）：量“把某个 Release 组按到下一次队伍窗口开始再放行”相对基线的整场 ΔR。
///
/// <para>
/// 做法：对每条 parse 先用入包（或 --model）位策略跑一遍基线并记快照；对每个队伍窗口开始时刻 W、
/// 每个蓄力时长 h，取 [W−h, W) 里的第一个决策点，把某组强制为 Hold 直到 W（同种子 CRN 复跑，其余沿用模型），
/// 记 ΔR = R(hold) − R(base)。与 negative-results §91 的区别：这里不改候选域、不删动作，只量“等”的价值。
/// </para>
/// <para>
/// 判据（见 docs/ai-acr/window-hold-plan.md §3 P2a）：任一组的 ΔR 中位数 &lt; 0.3% 的噪声线，且“逐点取最优等待”的
/// 上界（oracle）也不超过噪声线 → 关闭 P2；留出集不为正 → 关闭。
/// </para>
/// </summary>
internal static class WindowOptionCommand
{
    private const string DefaultReportPath = "artifacts/reports/two-layer/window-option-report.json";
    private const string DefaultModelPath = "src/AEAssist.ACR.BardAI/Resources/directive-policy.txt";
    private const long PartyStartMs = 5_000;
    private const long PartyCycleMs = 120_000;
    private const double NoiseLine = 0.003;

    private static readonly BardDirectiveGroup[] ProbeGroups =
    [
        BardDirectiveGroup.Apex,
        // 第 8 位（原共鸣箭）已退休、没有成员，不再参与蓄力标定。
        BardDirectiveGroup.Bloodletter,
        BardDirectiveGroup.PitchPerfect,
        BardDirectiveGroup.Empyreal,
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>入口（args[0] = "eval"，args[1] = "window-option"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string[] sets = [LearnedPolicyConstants.HeldOutSet, .. LearnedPolicyConstants.TrainSets];
        var copies = 2;
        var horizons = new List<int> { 6_000, 8_000, 10_000 };
        string? modelOption = null;
        var sanity = false;
        var remaining = new List<string>();
        try
        {
            foreach (var arg in args.Skip(2))
            {
                if (arg.StartsWith("--sets=", StringComparison.Ordinal))
                    sets = arg["--sets=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                else if (arg.StartsWith("--copies=", StringComparison.Ordinal))
                    copies = ParsePositive(arg["--copies=".Length..], "--copies");
                else if (arg.StartsWith("--horizons=", StringComparison.Ordinal))
                    horizons = arg["--horizons=".Length..]
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(raw => ParsePositive(raw, "--horizons") * 1000)
                        .ToList();
                else if (arg.StartsWith("--model=", StringComparison.Ordinal))
                    modelOption = arg["--model=".Length..];
                else if (arg == "--sanity")
                    sanity = true;
                else
                    remaining.Add(arg);
            }

            if (sets.Length == 0 || horizons.Count == 0)
                throw new ArgumentException("--sets and --horizons need at least one value.");
            TrainingWorld.Configure(CliOptions.Parse(remaining.ToArray()).AllowResearch);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException
                                              or ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var modelPath = RepositoryPath.Resolve(modelOption, DefaultModelPath);
        if (!File.Exists(modelPath) || !DirectiveNet.TryParse(File.ReadAllText(modelPath), out var net) || net is null)
        {
            Console.Error.WriteLine($"model file missing or not a {DirectiveNet.FormatTag} document: {RepositoryPath.Display(modelPath)}");
            return 2;
        }

        var reportPath = RepositoryPath.Resolve(null, DefaultReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        var dataRoot = RepositoryPath.Resolve(PrefixCostCommand.DefaultDataRoot);

        if (sanity)
            return RunSanity(dataRoot, sets[0], net);

        // (set, group, horizon) → 每个窗口×副本一个 ΔR；oracle 按 (set, parse, window, horizon) 取各组最优（≥0）。
        var deltas = new Dictionary<(string Set, BardDirectiveGroup Group, int Horizon), List<double>>();
        var oracle = new List<double>();
        foreach (var set in sets)
        {
            var parses = LoadParses(dataRoot, set);
            if (parses.Count == 0)
            {
                Console.Error.WriteLine($"no parses for set '{set}' under {dataRoot}");
                return 2;
            }

            foreach (var parse in parses.Take(copies))
            {
                var baseProvider = new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net)
                {
                    Record = new List<DirectiveSnapshot>(),
                };
                var baseReading = TwoLayerReplicaRunner.Run(parse, set, baseProvider.For);
                if (double.IsNaN(baseReading.Ratio))
                    continue;

                var snapshots = baseProvider.Record!;
                var pairs = 0;
                for (var window = PartyStartMs; window < parse.DurationMs; window += PartyCycleMs)
                {
                    foreach (var horizon in horizons)
                    {
                        if (window - horizon < 0)
                            continue; // 开场窗口前没有可蓄的资源，也没有"提前"一说。
                        var start = FirstAtOrAfter(snapshots, window - horizon);
                        if (start is null || start.NowMs >= window)
                            continue;

                        var best = 0d;
                        foreach (var group in ProbeGroups)
                        {
                            if (!start.Directive.Has(group))
                                continue; // 基线已经在 Hold，没有可比的"等"。

                            var probe = new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net)
                            {
                                PatchStart = start.Index - 1,
                                PatchGroup = group,
                                PatchOn = false,
                                PatchHold = 0,
                                PatchUntilMs = window,
                            };
                            var reading = TwoLayerReplicaRunner.Run(parse, set, probe.For);
                            if (double.IsNaN(reading.Ratio))
                                continue;

                            var delta = reading.Ratio - baseReading.Ratio;
                            Console.WriteLine(string.Create(
                                CultureInfo.InvariantCulture,
                                $"  probe window={window} h={horizon} start={start.NowMs} group={group} changes={probe.PatchChanges} delta={delta:0.#####}"));
                            var key = (set, group, horizon);
                            if (!deltas.TryGetValue(key, out var list))
                                deltas[key] = list = [];
                            list.Add(delta);
                            best = Math.Max(best, delta);
                            pairs++;
                        }

                        oracle.Add(best);
                    }
                }

                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"window-option set={set} rank={parse.Rank} base={baseReading.Ratio:0.####} pairs={pairs}"));
            }
        }

        var cells = deltas
            .OrderBy(entry => entry.Key.Set, StringComparer.Ordinal)
            .ThenBy(entry => entry.Key.Group)
            .ThenBy(entry => entry.Key.Horizon)
            .Select(entry => Cell(entry.Key.Set, entry.Key.Group.ToString(), entry.Key.Horizon, entry.Value))
            .ToList();
        var perGroup = deltas
            .GroupBy(entry => entry.Key.Group)
            .OrderBy(group => group.Key)
            .Select(group => Cell("*", group.Key.ToString(), 0, group.SelectMany(entry => entry.Value).ToList()))
            .ToList();
        var oracleMean = oracle.Count == 0 ? 0 : oracle.Average();
        var verdict = Verdict(cells, perGroup, oracleMean);

        var report = new WindowOptionReport(
            Schema: "window-option-v1",
            Question: "把某个 Release 组按到下一次队伍窗口开始再放行，整场 R 的配对变化是多少（正=等更好）。",
            ModelHash: Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(modelPath))),
            Copies: copies,
            HorizonsMs: horizons,
            NoiseLine: NoiseLine,
            Cells: cells,
            PerGroupOverSets: perGroup,
            OracleMeanDelta: oracleMean,
            Verdict: verdict);
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, JsonOptions));
        foreach (var cell in perGroup)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"group={cell.Group} pairs={cell.Pairs} median={cell.MedianDelta:0.#####} mean={cell.MeanDelta:0.#####} positive={cell.PositiveShare:0.##}"));
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"oracleMean={oracleMean:0.#####}"));
        Console.WriteLine($"verdict={verdict}");
        Console.WriteLine($"out={RepositoryPath.Display(reportPath)}");
        return 0;
    }

    // 自检：整场按住某组（探针必然改变行为）；若 ΔR 仍恒为 0，说明探针链路本身没生效，窗口读数不可信。
    private static int RunSanity(string dataRoot, string set, DirectiveNet net)
    {
        var parse = LoadParses(dataRoot, set).FirstOrDefault();
        if (parse is null)
        {
            Console.Error.WriteLine($"no parses for set '{set}'");
            return 2;
        }

        var baseReading = TwoLayerReplicaRunner.Run(parse, set, new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net).For);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"sanity base={baseReading.Ratio:0.#####}"));
        foreach (var group in ProbeGroups)
        {
            var probe = new ModelDirectiveProvider(new BardPlanningKernel(long.MaxValue), net)
            {
                PatchStart = 0,
                PatchGroup = group,
                PatchOn = false,
                PatchHold = 0,
            };
            var reading = TwoLayerReplicaRunner.Run(parse, set, probe.For);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"sanity hold-all {group} ratio={reading.Ratio:0.#####} delta={reading.Ratio - baseReading.Ratio:0.#####}"));
        }

        return 0;
    }

    // 判据：留出集与训练集分别看；任一组中位 ≥ 噪声线且留出集也为正才算"值得 P2b"。
    private static string Verdict(IReadOnlyList<WindowOptionCell> cells, IReadOnlyList<WindowOptionCell> perGroup, double oracleMean)
    {
        var bestMedian = perGroup.Count == 0 ? 0 : perGroup.Max(cell => cell.MedianDelta);
        var heldOut = cells.Where(cell => cell.Set == LearnedPolicyConstants.HeldOutSet).ToList();
        var heldOutBest = heldOut.Count == 0 ? double.NaN : heldOut.Max(cell => cell.MedianDelta);
        if (bestMedian < NoiseLine && oracleMean < NoiseLine)
            return "close: 所有组的配对中位数与逐点最优上界都低于 0.3% 噪声线";
        if (bestMedian < NoiseLine)
            return "close-median: 中位数低于噪声线，只有逐点最优（需要 oracle 信息）才超线，线上学不到";
        if (double.IsNaN(heldOutBest) || heldOutBest < NoiseLine)
            return "close-heldout: 训练集为正但留出集不过线";
        return "open: 中位数与留出集都过 0.3% 噪声线，值得进 P2b 设计";
    }

    private static DirectiveSnapshot? FirstAtOrAfter(List<DirectiveSnapshot> snapshots, long nowMs)
    {
        foreach (var snapshot in snapshots)
        {
            if (snapshot.NowMs >= nowMs)
                return snapshot;
        }

        return null;
    }

    private static WindowOptionCell Cell(string set, string group, int horizon, List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        var median = sorted.Length == 0
            ? 0
            : sorted.Length % 2 == 0 ? (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2 : sorted[sorted.Length / 2];
        var positives = values.Where(v => v > 0).ToList();
        return new WindowOptionCell(
            set,
            group,
            horizon,
            values.Count,
            median,
            values.Count == 0 ? 0 : values.Average(),
            values.Count == 0 ? 0 : (double)positives.Count / values.Count,
            positives.Count == 0 ? 0 : positives.Average());
    }

    private static int ParsePositive(string raw, string option)
    {
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new ArgumentException($"{option} expects a positive integer, got '{raw}'.");
        return value;
    }

    private static List<FflogsReferenceSequence> LoadParses(string dataRoot, string set)
    {
        var path = Path.Combine(dataRoot, set, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(path))
            return [];
        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        return sequences;
    }
}
