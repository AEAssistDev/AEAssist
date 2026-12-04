namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze dot-ledger` 的参数面（只读诊断）：跑哪几场、Δ 的视界多长、控制台最多打几拍。
/// <para>只解析，不碰任何生产开关；不改世界、不改策略、不写文件。</para>
/// </summary>
internal sealed class DotLedgerOptions
{
    /// <summary>研究闸：与其它 analyze 命令同一条规矩，必须显式给。</summary>
    internal bool AllowResearch { get; private set; }

    /// <summary>要跑的场景名；默认三场全跑（free / lindwurm / real-shape）。</summary>
    internal IReadOnlyList<string> Scenarios { get; private set; } = DotRefreshScenarios.Names;

    /// <summary>Δ 的视界（毫秒）：两条时间线都只在这个窗口里计价。</summary>
    internal long HorizonMs { get; private set; } = 90_000;

    /// <summary>控制台最多打几拍；0 = 全打。</summary>
    internal int MaxBeats { get; private set; } = 200;

    /// <summary>解析 `analyze dot-ledger` 之后的参数（args[0] = analyze，args[1] = dot-ledger）。</summary>
    internal static DotLedgerOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var options = new DotLedgerOptions();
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
                case "scenario":
                    options.Scenarios = SplitList(Required(value, key));
                    break;
                case "horizon-ms":
                    options.HorizonMs = Positive(Required(value, key), key);
                    break;
                case "max-beats":
                    options.MaxBeats = NonNegative(Required(value, key), key);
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

    private static long Positive(string value, string key) =>
        long.TryParse(value, out var parsed) && parsed > 0
            ? parsed
            : throw new ArgumentException($"'--{key}' must be a positive integer.");

    private static int NonNegative(string value, string key) =>
        int.TryParse(value, out var parsed) && parsed >= 0
            ? parsed
            : throw new ArgumentException($"'--{key}' must be a non-negative integer.");
}
