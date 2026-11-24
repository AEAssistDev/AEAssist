using System.Globalization;

using AEAssist.ACR.BardAI.Decision;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `search table` 的参数面：用哪几条 dev 副本、多少预算、报告与表落在哪。默认值就是验收口径（dev 三条各取第 1 条、
/// 预算 300 次重放、三轴各 20 副本），它们决定"同一张表"能否被第二个人复现，所以都进报告头部。
/// 注意 dev 含 `reference-102`（登记为封存集），这张表在它上面的读数是样本内的，不能再当封存集证据用。
/// </summary>
internal sealed class PriorityTableOptions
{
    /// <summary>默认报告落盘位置。</summary>
    public const string DefaultOutputPath = "artifacts/analysis/priority-table.md";

    /// <summary>
    /// 默认表落盘位置。落在 `artifacts/` 而不是 `acr/config/`：研究命令默认不往配置树里写东西，只有显式给 `--table=` 时才往那边落。
    /// </summary>
    public const string DefaultTablePath = "artifacts/analysis/priority-table.json";

    /// <summary>默认 hard set（G4）；文件不存在就报 skipped。</summary>
    public const string DefaultHardSetPath = "artifacts/self-play/default/hard-set.json";

    /// <summary>默认 dev 三条（集名:rank）。</summary>
    public const string DefaultDev = "reference-101:1,reference:1,reference-102:1";

    /// <summary>默认三轴集名。</summary>
    public const string DefaultSets = "reference,reference-101,reference-102";

    /// <summary>dev 副本的原始写法（进报告头部，便于复核）。</summary>
    public string Dev { get; set; } = DefaultDev;

    /// <summary>解析后的 dev 副本。</summary>
    public IReadOnlyList<PriorityDevCopy> DevCopies { get; set; } = ParseDev(DefaultDev);

    /// <summary>
    /// `--dev-copies=<N>`：每条 dev 集取 rank 1..N（默认 1 = 只用 <see cref="Dev"/> 写的那几条）。
    /// 单副本上一个交换的 +0.2 % 可能只是相位巧合；N 条之后判据变成"每一条副本都 Δ≥0"。
    /// N &gt; 1 时 `--dev` 里各集后面的 `:rank` 不参与，重复出现的集只展开一次（按 `--dev` 出现次序）。
    /// </summary>
    public int DevCopyCount { get; set; } = 1;

    /// <summary>预算：计 <see cref="ScenarioRunner"/> 的单次重放（每条候选副本一次；每轮两侧基线另各记一次）。</summary>
    public int Budget { get; set; } = 300;

    /// <summary>坐标上升最多几轮（默认给到预算先耗尽的轮数，让 300 次重放真的被用满）。</summary>
    public int MaxRounds { get; set; } = 6;

    /// <summary>每轮最多试几个热点 (桶, 车道)。</summary>
    public int Hot { get; set; } = 12;

    /// <summary>
    /// 每轮给每个窗距离档保底几个热点；0 = 关（默认，按决策次数全局取前 <see cref="Hot"/> 个）。
    /// 关掉时 `gt3gcd` 一档就能占掉 80 % 的决策、把窗前两档挤出窗口，档命中分布也就不代表它该代表的东西。
    /// </summary>
    public int HotPerTier { get; set; }

    /// <summary>换序深度：候选里第 2..(depth+1) 名都允许提到第 1 名（默认 2）；深度加大能表达"用填充技顶掉高权 GCD"，代价是提议数线性增长。</summary>
    public int PromoteDepth { get; set; } = 2;

    /// <summary>是否生成「扣住」提议（把某个 oGCD 桶的整条车道清空）；只对 oGCD 生成——GCD 空闲等于少打一拍。默认关，保持历史读数可比。</summary>
    public bool HoldMoves { get; set; }

    /// <summary>验收每集取前几个副本。</summary>
    public int Copies { get; set; } = 20;

    /// <summary>验收三轴集名（逗号分隔）。</summary>
    public string Sets { get; set; } = DefaultSets;

    /// <summary>轴选择：自由轴 `free` / 自动 `auto` / 具体 bossId。</summary>
    public string Landscape { get; set; } = "auto";

    /// <summary>基线侧（生产贪心）的约束档。</summary>
    public BardConstraintProfile Profile { get; set; } = BardConstraintProfile.Default;

    /// <summary>
    /// 候选侧（表策略）的约束档；缺省 = <see cref="Profile"/>，两侧同档时结果与只给基线档时逐位相同。
    /// 基线侧永远跑生产档（换掉它 Δ 就不再是"表相对生产"）；候选侧才是被搜索的那一侧，给 `hard+order` 就关掉
    /// <see cref="BardConstraintProfile.HeuristicPrune"/>，表于是可能选到生产贪心看不到的动作——这条读数必须进报告。
    /// </summary>
    public BardConstraintProfile CandidateProfile { get; set; } = BardConstraintProfile.Default;

    /// <summary>验收时的副本间并行度（学习期固定串行，保证记录顺序确定）。</summary>
    public int Threads { get; set; } = 8;

    /// <summary>窗口（毫秒）；0 = 整场。</summary>
    public long WindowMs { get; set; }

    /// <summary>世界推进步长（毫秒）；0 = 生产口径。</summary>
    public int StepMs { get; set; }

    /// <summary>表落盘位置（同时是 `--resume` 的读取位置）。</summary>
    public string TablePath { get; set; } = DefaultTablePath;

    /// <summary>从 <see cref="TablePath"/> 已有的表接着爬（坐标上升可跨进程累积）；表不存在 = 空表起步，基线永远还是"空表 = 贪心"。</summary>
    public bool Resume { get; set; }

    /// <summary>报告头部的运行标签（`--run=`），用来区分同一套参数的多次正本重跑。</summary>
    public string Run { get; set; } = "priority-table-v2";

    /// <summary>报告落盘位置。</summary>
    public string OutputPath { get; set; } = DefaultOutputPath;

    /// <summary>hard set 路径（不存在 = G4 skipped）。</summary>
    public string HardSetPath { get; set; } = DefaultHardSetPath;

    /// <summary>解析命令行（args[0] = `search`，args[1] = `table`）。</summary>
    /// <param name="args">完整命令行。</param>
    public static PriorityTableOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var options = new PriorityTableOptions();
        // `--candidate-profile` 的缺省依赖 `--constraint-profile` 的值，而两者在命令行上谁先谁后都可能，
        // 所以这里只记「有没有显式给过」，循环结束后再落缺省。
        var candidateProfileGiven = false;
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
                case "dev":
                    options.Dev = Value(args, ref index, key, inline);
                    options.DevCopies = ParseDev(options.Dev);
                    break;
                case "budget":
                    options.Budget = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "dev-copies":
                    options.DevCopyCount = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "max-rounds":
                    options.MaxRounds = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "hot":
                    options.Hot = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "hot-tiers":
                    options.HotPerTier = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "promote-depth":
                    options.PromoteDepth = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "moves":
                    var moves = Value(args, ref index, key, inline);
                    options.HoldMoves = moves switch
                    {
                        "promote" => false,
                        "promote+hold" => true,
                        _ => throw new ArgumentException($"--moves '{moves}' must be promote or promote+hold."),
                    };
                    break;
                case "judge":
                    // 判据只有一个：加权威力。这个分支只负责把 `--judge` 报成明确的参数错误，而不是静默忽略。
                    throw new ArgumentException(
                        "--judge has been removed: the learning judge is always weighted potency "
                        + "(`ScenarioReplicaReading.PolicyObjectiveValue`).");
                case "copies":
                    options.Copies = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "sets":
                    options.Sets = Value(args, ref index, key, inline);
                    break;
                case "landscape":
                    options.Landscape = Value(args, ref index, key, inline);
                    break;
                case "constraint-profile":
                    var profileText = Value(args, ref index, key, inline);
                    if (!BardConstraintProfile.TryParse(profileText, out var profile))
                        throw new ArgumentException($"--constraint-profile '{profileText}' is not a known profile.");
                    options.Profile = profile;
                    break;
                case "candidate-profile":
                    var candidateText = Value(args, ref index, key, inline);
                    if (!BardConstraintProfile.TryParse(candidateText, out var candidateProfile))
                        throw new ArgumentException($"--candidate-profile '{candidateText}' is not a known profile.");
                    options.CandidateProfile = candidateProfile;
                    candidateProfileGiven = true;
                    break;
                case "threads":
                    options.Threads = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "window":
                    options.WindowMs = NonNegative64(Value(args, ref index, key, inline), key);
                    break;
                case "step-ms":
                    options.StepMs = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "table":
                    options.TablePath = Value(args, ref index, key, inline);
                    break;
                case "resume":
                    options.Resume = inline is null || bool.Parse(inline);
                    break;
                case "run":
                    options.Run = Value(args, ref index, key, inline);
                    break;
                case "out":
                case "md":
                    options.OutputPath = Value(args, ref index, key, inline);
                    break;
                case "hard-set":
                    options.HardSetPath = Value(args, ref index, key, inline);
                    break;
                default:
                    throw new ArgumentException($"Unknown option '--{key}'.");
            }
        }

        // 候选侧缺省 = 基线侧：不给 `--candidate-profile` 时两侧同档。
        if (!candidateProfileGiven)
            options.CandidateProfile = options.Profile;

        options.ExpandDevCopies();

        if (string.IsNullOrWhiteSpace(options.Landscape))
            throw new ArgumentException("--landscape must not be empty.");
        if (string.IsNullOrWhiteSpace(options.TablePath))
            throw new ArgumentException("--table must not be empty.");
        if (string.IsNullOrWhiteSpace(options.OutputPath))
            throw new ArgumentException("--out must not be empty.");
        if (string.IsNullOrWhiteSpace(options.Run))
            throw new ArgumentException("--run must not be empty.");
        if (Split(options.Sets).Count == 0)
            throw new ArgumentException("--sets must name at least one set.");
        return options;
    }

    /// <summary>把 `--sets` 拆成集名列表（去空、保序）。</summary>
    public IReadOnlyList<string> SetNames() => Split(Sets);

    /// <summary>
    /// 按 <see cref="DevCopyCount"/> 展开 <see cref="DevCopies"/>。N = 1 时与 <see cref="ParseDev"/>
    /// 的结果逐条相同；N &gt; 1 时每条集取 rank 1..N。
    /// </summary>
    public void ExpandDevCopies()
    {
        if (DevCopyCount <= 1)
        {
            DevCopies = ParseDev(Dev);
            return;
        }

        var expanded = new List<PriorityDevCopy>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var copy in ParseDev(Dev))
        {
            if (!seen.Add(copy.Set))
                continue;

            for (var rank = 1; rank <= DevCopyCount; rank++)
                expanded.Add(new PriorityDevCopy(copy.Set, rank));
        }

        DevCopies = expanded;
    }

    /// <summary>只留非 0 的窗口与步长，交给重放。</summary>
    public long? WindowOrNull => WindowMs > 0 ? WindowMs : null;

    /// <summary>只留非 0 的步长。</summary>
    public int? StepOrNull => StepMs > 0 ? StepMs : null;

    /// <summary>dev 写法的解析：`set:rank`，逗号分隔；同一 (set, rank) 只能出现一次。</summary>
    public static IReadOnlyList<PriorityDevCopy> ParseDev(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var copies = new List<PriorityDevCopy>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf(':');
            if (separator <= 0 || separator == part.Length - 1)
                throw new ArgumentException($"--dev entry '{part}' is not 'set:rank'.");

            var set = part[..separator].Trim();
            var rankText = part[(separator + 1)..].Trim();
            if (!int.TryParse(rankText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rank) || rank < 1)
                throw new ArgumentException($"--dev entry '{part}' needs a positive rank.");

            var copy = new PriorityDevCopy(set, rank);
            if (copies.Contains(copy))
                throw new ArgumentException($"--dev repeats '{copy}'.");
            copies.Add(copy);
        }

        if (copies.Count == 0)
            throw new ArgumentException("--dev must name at least one copy.");
        return copies;
    }

    private static IReadOnlyList<string> Split(string text)
    {
        var names = new List<string>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!names.Contains(part, StringComparer.Ordinal))
                names.Add(part);
        }

        return names;
    }

    private static string Value(string[] args, ref int index, string key, string? inline)
    {
        if (inline is not null)
        {
            if (inline.Length == 0)
                throw new ArgumentException($"--{key} expects a value.");
            return inline;
        }

        if (index + 1 >= args.Length)
            throw new ArgumentException($"--{key} requires a value.");
        return args[++index];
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

    private static long NonNegative64(string value, string key)
    {
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            throw new ArgumentException($"--{key} must be a non-negative integer, got '{value}'.");
        return parsed;
    }
}
