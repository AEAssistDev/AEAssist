using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze gene-miner` 的参数面：门槛、模式条数上限、候选上限、ledger 回放口径、视野对照档、
/// 诊断档条数、扰动种子与报告落点。
///
/// <para>
/// 三个默认值是验收口径，不是调参旋钮：支持度门 5 条、平均悔值门 0（只要正的）、模式表 20 行。
/// 报告表头把实际生效的值逐条写出来——换了参数的报告与验收报告一眼能分开。
/// </para>
/// <para>
/// 视野对照（`--horizon-check`）与诊断档（`--diagnostic-candidates`）都不是判据，是**证据**：
/// 前者回答"这批模式在长视野下还在不在"，后者回答"weave-order 包装器真的会改口吗"。
/// 两个默认值都写进报告表头，跑一次就有，不用额外参数。
/// </para>
/// </summary>
internal sealed class GeneMinerOptions
{
    /// <summary>默认报告落盘位置。</summary>
    public const string DefaultOutputPath = "artifacts/analysis/gene-miner.md";

    /// <summary>主回放的视野长度（与 `analyze priority-model` 的默认同一档）。</summary>
    public const int MainHorizon = 8;

    /// <summary>研究门：这条命令会跑 ledger 回放 + 每个候选六场配对，没有它不许跑。</summary>
    public bool AllowResearch { get; set; }

    /// <summary>支持度门（可评条目数）。</summary>
    public int MinSupport { get; set; } = 5;

    /// <summary>平均悔值门（默认 0 = 只要正的）。</summary>
    public double MinMeanRegret { get; set; }

    /// <summary>模式表最多打几行。</summary>
    public int TopPatterns { get; set; } = 20;

    /// <summary>最多验证几个候选（按总悔值排序后截断）。</summary>
    public int MaxCandidates { get; set; } = 8;

    /// <summary>诊断档最多强制几个 `weave-order` 候选（0 = 不跑诊断档）。</summary>
    public int DiagnosticCandidates { get; set; } = 4;

    /// <summary>视野对照的档位（主视野恒在第一位）。</summary>
    public int[] HorizonCheck { get; set; } = [MainHorizon, 16, 24];

    /// <summary>配对时的扰动种子；null = 关（与评估路径同口径）。</summary>
    public int? PerturbSeed { get; set; }

    /// <summary>ledger 回放用哪个参考集。</summary>
    public string Set { get; set; } = "reference-101";

    /// <summary>集里第几条副本（按 Rank，1 起）。</summary>
    public int Rank { get; set; } = 1;

    /// <summary>轴选择：自由轴 `free` / 自动 `auto` / 具体 bossId。</summary>
    public string Landscape { get; set; } = "auto";

    /// <summary>世界推进步长（毫秒）；0 = 生产口径。</summary>
    public int StepMs { get; set; }

    /// <summary>报告落盘位置。</summary>
    public string OutputPath { get; set; } = "";

    /// <summary>实际生效的视野档（去重、升序，主视野恒在）。</summary>
    public IReadOnlyList<int> Horizons
    {
        get
        {
            var list = new SortedSet<int> { MainHorizon };
            foreach (var horizon in HorizonCheck)
                list.Add(horizon);
            return [.. list];
        }
    }

    /// <summary>
    /// ledger 回放的参数：车道固定 `Gcd+Ogcd`（只有这一档记账），续打固定 1（主判据那一档）。
    /// 关掉 beam 续打那一次回放只是为了省一遍世界——它不改主 ledger 一条读数。
    /// </summary>
    /// <param name="horizon">视野长度（默认主视野 8）。</param>
    public PriorityModelOptions ToPriorityModelOptions(int horizon = MainHorizon) => new()
    {
        Set = Set,
        Rank = Rank,
        Landscape = Landscape,
        StepMs = StepMs,
        AllowResearch = true,
        Horizon = horizon,
        RolloutBeam = 1,
        RolloutLanes = PriorityRolloutLanes.GcdAndOgcd
    };

    /// <summary>
    /// 解析参数（args[0] = `analyze`，args[1] = `gene-miner`）。未知选项、缺值、越界一律抛
    /// <see cref="ArgumentException"/>；调用方把它翻成退出码 2。
    /// </summary>
    /// <param name="args">命令行。</param>
    public static GeneMinerOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var options = new GeneMinerOptions();
        for (var index = 2; index < args.Length; index++)
        {
            var argument = args[index];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"unexpected argument '{argument}'.");

            var separator = argument.IndexOf('=');
            var key = separator < 0 ? argument[2..] : argument[2..separator];
            var inline = separator < 0 ? null : argument[(separator + 1)..];
            switch (key)
            {
                case "allow-research":
                    options.AllowResearch = true;
                    break;
                case "min-support":
                    options.MinSupport = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "min-mean-regret":
                    options.MinMeanRegret = Number(Value(args, ref index, key, inline), key);
                    break;
                case "top":
                    options.TopPatterns = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "max-candidates":
                    options.MaxCandidates = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "diagnostic-candidates":
                    options.DiagnosticCandidates = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "horizon-check":
                    options.HorizonCheck = HorizonList(Value(args, ref index, key, inline), key);
                    break;
                case "perturb":
                    options.PerturbSeed = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "set":
                    options.Set = Value(args, ref index, key, inline);
                    break;
                case "rank":
                    options.Rank = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "landscape":
                    options.Landscape = Value(args, ref index, key, inline);
                    break;
                case "step-ms":
                    options.StepMs = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "out":
                case "md":
                case "output":
                    options.OutputPath = Value(args, ref index, key, inline);
                    break;
                default:
                    throw new ArgumentException($"Unknown option '--{key}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(options.Set))
            throw new ArgumentException("--set must not be empty.");
        if (string.IsNullOrWhiteSpace(options.Landscape))
            throw new ArgumentException("--landscape must not be empty.");
        return options;
    }

    // 取选项值：有内联值就用内联，否则吃下一个参数。
    private static string Value(string[] args, ref int index, string key, string? inline)
    {
        if (inline is not null)
            return inline;
        if (index + 1 >= args.Length)
            throw new ArgumentException($"--{key} requires a value.");
        return args[++index];
    }

    // 视野档：逗号分隔的正整数，`none` = 只跑主视野。主视野恒在，重复档自动合并。
    private static int[] HorizonList(string value, string key)
    {
        if (string.Equals(value, "none", StringComparison.OrdinalIgnoreCase))
            return [MainHorizon];

        var parsed = new List<int>(4);
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            parsed.Add(Positive(part, key));
        if (parsed.Count == 0)
            throw new ArgumentException($"--{key} must list at least one horizon (or 'none').");
        return [.. parsed];
    }

    private static int Positive(string value, string key)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
            throw new ArgumentException($"--{key} must be a positive integer, got '{value}'.");
        return parsed;
    }

    private static int NonNegative(string value, string key)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            throw new ArgumentException($"--{key} must be a non-negative integer, got '{value}'.");
        return parsed;
    }

    private static double Number(string value, string key)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            || double.IsNaN(parsed) || double.IsInfinity(parsed))
            throw new ArgumentException($"--{key} must be a finite number, got '{value}'.");
        return parsed;
    }
}
