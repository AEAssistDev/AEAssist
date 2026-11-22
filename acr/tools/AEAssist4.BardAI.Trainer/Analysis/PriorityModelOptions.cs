using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze priority-model` 的参数面：选哪一条副本、beam 多宽、epoch 多长、报告落哪。
///
/// <para>
/// 默认值就是验收口径：m1s（`reference-101`）第 1 条、自动轴、beam 宽 32、epoch 取参考 GCD 中位数。
/// 参数只为复核留口子（换副本、换宽度、换 epoch），不作为调参通道——预测与回放都不许按报告回头改系数。
/// </para>
/// </summary>
internal sealed class PriorityModelOptions
{
    /// <summary>默认报告落盘位置。</summary>
    public const string DefaultOutputPath = "artifacts/analysis/priority-model.md";

    /// <summary>要跑哪个参考集（m1s 在 `reference-101` 里）。</summary>
    public string Set { get; set; } = "reference-101";

    /// <summary>集里第几条副本（按 Rank，1 起）。</summary>
    public int Rank { get; set; } = 1;

    /// <summary>轴选择：自由轴 `free` / 自动 `auto` / 具体 bossId。</summary>
    public string Landscape { get; set; } = "auto";

    /// <summary>beam 宽度。</summary>
    public int Beam { get; set; } = 32;

    /// <summary>epoch 长度（毫秒）；0 = 取参考轴 GCD 中位数。</summary>
    public int EpochMs { get; set; }

    /// <summary>世界推进步长（毫秒）；0 = 生产口径 <see cref="ScenarioConstants.StepMs"/>。</summary>
    public int StepMs { get; set; }

    /// <summary>研究门：这套东西会跑两次真实回放，没有它不许跑。</summary>
    public bool AllowResearch { get; set; }

    /// <summary>receding-horizon 前瞻的拍数（含当帧那一拍）。</summary>
    public int Horizon { get; set; } = 8;

    /// <summary>1 步前瞻不达标时，续打那一段的 beam 宽（0 = 不升档）。</summary>
    public int RolloutBeam { get; set; } = 16;

    /// <summary>哪些车道参与重解：默认 <see cref="PriorityRolloutLanes.Gcd"/>（今天的读数逐位不变）。</summary>
    public PriorityRolloutLanes RolloutLanes { get; set; } = PriorityRolloutLanes.Gcd;

    /// <summary>报告落盘位置。</summary>
    public string OutputPath { get; set; } = "";

    /// <summary>
    /// 解析参数（args[0] = `analyze`，args[1] = `priority-model`）。
    ///
    /// <para>未知选项、缺值、越界一律抛 <see cref="ArgumentException"/>；调用方把它翻成退出码 2。</para>
    /// </summary>
    /// <param name="args">命令行。</param>
    internal static PriorityModelOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var options = new PriorityModelOptions();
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
                case "set":
                    options.Set = Value(args, ref index, key, inline);
                    break;
                case "rank":
                    options.Rank = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "landscape":
                    options.Landscape = Value(args, ref index, key, inline);
                    break;
                case "beam":
                    options.Beam = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "epoch-ms":
                    options.EpochMs = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "step-ms":
                    options.StepMs = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "horizon":
                    options.Horizon = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "rollout-beam":
                    options.RolloutBeam = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "rollout-lanes":
                    options.RolloutLanes = Lanes(Value(args, ref index, key, inline), key);
                    break;
                case "out":
                case "md":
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

    // 正整数。
    private static int Positive(string value, string key)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
            throw new ArgumentException($"--{key} must be a positive integer, got '{value}'.");
        return parsed;
    }

    // 非负整数（0 = 用默认口径）。
    private static int NonNegative(string value, string key)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            throw new ArgumentException($"--{key} must be a non-negative integer, got '{value}'.");
        return parsed;
    }

    // 车道档位：只认 `Gcd` / `Gcd+Ogcd` 两种写法。
    private static PriorityRolloutLanes Lanes(string value, string key)
    {
        if (!PriorityRolloutLanesText.TryParse(value, out var lanes))
            throw new ArgumentException($"--{key} must be 'Gcd' or 'Gcd+Ogcd', got '{value}'.");
        return lanes;
    }
}
