using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze death-loss` 的参数面：报告落点、表长、判定门槛与研究门。
///
/// <para>
/// 这条命令是 T10 的**兜底损失归因**，不是 regret：它在 T9 的死亡网格上逐格跑 `BardPolicy`
/// 与同轴无死亡孪生，按 `(相位 × 是否维持 × 首曲)` 分组比较 `lossVsTwin`。报告首段与表头都会
/// 明写这一句，JSON 的类型字段是 `loss-attribution`，全部字段名带 `Loss` 而不是 `Regret`——
/// 两把尺子的区别写进产物本身，不靠读者记。
/// </para>
/// </summary>
internal sealed class DeathLossOptions
{
    /// <summary>默认报告目录（与 `death-recovery` 并列，互不覆盖）。</summary>
    internal const string DefaultOutputDirectory = "artifacts/reports/death-loss";

    /// <summary>默认 top 条数。</summary>
    internal const int DefaultTop = 10;

    /// <summary>判定门槛（威力/120s）：两侧均值差在这个数以内就写 within-noise，不给建议。</summary>
    internal const double DefaultVerdictMargin = 1d;

    /// <summary>研究门：这条命令跑死亡网格与孪生，没有它不许跑。</summary>
    internal bool AllowResearch { get; set; }

    /// <summary>输出目录（markdown + JSON 都落在这里）。</summary>
    internal string OutputDirectory { get; set; } = DefaultOutputDirectory;

    /// <summary>top 条数。</summary>
    internal int Top { get; set; } = DefaultTop;

    /// <summary>判定门槛。</summary>
    internal double VerdictMargin { get; set; } = DefaultVerdictMargin;

    /// <summary>
    /// 起手 plan（`--opener=none|2g100|3g100|4g100`）。默认 `none`：与 `eval --suite=death`
    /// 的 CLI 默认同一个口径，两份读数的孪生才对得上（矩阵用的是 `3g100`，那是它自己的口径）。
    /// </summary>
    internal string OpenerName { get; set; } = "none";

    /// <summary>把命令行原样写进报告表头，同一条命令的报告才可比。</summary>
    internal string CommandLine { get; set; } = string.Empty;

    /// <summary>
    /// 解析参数（args[0] = `analyze`，args[1] = `death-loss`）。未知选项、缺值、越界一律抛
    /// <see cref="ArgumentException"/>；调用方把它翻成退出码 2。
    /// </summary>
    /// <param name="args">命令行。</param>
    internal static DeathLossOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var options = new DeathLossOptions { CommandLine = string.Join(' ', args) };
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
                case "top":
                    options.Top = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "verdict-margin":
                    options.VerdictMargin = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "out":
                case "output":
                    options.OutputDirectory = Value(args, ref index, key, inline);
                    break;
                case "opener":
                    options.OpenerName = Value(args, ref index, key, inline);
                    break;
                default:
                    throw new ArgumentException($"Unknown option '--{key}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(options.OutputDirectory))
            throw new ArgumentException("--out must not be empty.");
        return options;
    }

    private static string Value(string[] args, ref int index, string key, string? inline)
    {
        if (inline is not null)
            return inline;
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

    private static double NonNegative(string value, string key)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            || double.IsNaN(parsed) || double.IsInfinity(parsed) || parsed < 0d)
            throw new ArgumentException($"--{key} must be a non-negative finite number, got '{value}'.");
        return parsed;
    }
}
