namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze dot-refresh` 的参数面（只读诊断）：跑哪几场、表格写到哪、控制台最多打多少行。
/// <para>只解析不改任何生产开关；三份输出（JSON / CSV / markdown）默认落在 `artifacts/reports/dot-refresh/`。</para>
/// </summary>
internal sealed class DotRefreshOptions
{
    internal const string DefaultOutputDirectory = "artifacts/reports/dot-refresh";

    internal const string DefaultJsonPath = DefaultOutputDirectory + "/dot-refresh.json";

    internal const string DefaultCsvPath = DefaultOutputDirectory + "/dot-refresh.csv";

    internal const string DefaultMarkdownPath = DefaultOutputDirectory + "/dot-refresh.md";

    /// <summary>研究闸：与其它 analyze 命令同一条规矩，必须显式给。</summary>
    internal bool AllowResearch { get; private set; }

    internal string OutputPath { get; private set; } = DefaultJsonPath;

    internal string CsvPath { get; private set; } = DefaultCsvPath;

    internal string MarkdownPath { get; private set; } = DefaultMarkdownPath;

    /// <summary>要跑的场景名；默认三场全跑（free / lindwurm / real-shape）。</summary>
    internal IReadOnlyList<string> Scenarios { get; private set; } = DotRefreshScenarios.Names;

    /// <summary>控制台每场最多打多少行；0 = 全打。表格文件永远是全量。</summary>
    internal int MaxRows { get; private set; } = 200;

    /// <summary>解析 `analyze dot-refresh` 之后的参数（args[0] = analyze，args[1] = dot-refresh）。</summary>
    internal static DotRefreshOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var options = new DotRefreshOptions();
        for (var index = 2; index < args.Length; index++)
        {
            var argument = args[index];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Unexpected argument '{argument}'.");

            var body = argument[2..];
            var separator = body.IndexOf('=');
            var key = separator >= 0 ? body[..separator] : body;
            var inline = separator >= 0 ? body[(separator + 1)..] : null;
            var value = inline ?? (index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal)
                ? args[++index]
                : null);

            switch (key.ToLowerInvariant())
            {
                case "allow-research":
                    options.AllowResearch = inline is null || bool.Parse(inline);
                    break;
                case "out":
                case "json":
                    options.OutputPath = Required(value, key);
                    break;
                case "csv":
                    options.CsvPath = Required(value, key);
                    break;
                case "md":
                case "markdown":
                    options.MarkdownPath = Required(value, key);
                    break;
                case "scenario":
                    options.Scenarios = SplitList(Required(value, key));
                    break;
                case "max-rows":
                    options.MaxRows = NonNegative(Required(value, key), key);
                    break;
                default:
                    throw new ArgumentException($"Unknown option '--{key}'.");
            }
        }

        foreach (var scenario in options.Scenarios)
            if (!DotRefreshScenarios.Names.Contains(scenario, StringComparer.Ordinal))
                throw new ArgumentException(
                    $"Unknown scenario '{scenario}'; expected one of {string.Join(", ", DotRefreshScenarios.Names)}.");

        return options;
    }

    private static string Required(string? value, string key) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException($"'--{key}' needs a value.") : value;

    private static string[] SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static int NonNegative(string value, string key) =>
        int.TryParse(value, out var parsed) && parsed >= 0
            ? parsed
            : throw new ArgumentException($"'--{key}' must be a non-negative integer.");
}
