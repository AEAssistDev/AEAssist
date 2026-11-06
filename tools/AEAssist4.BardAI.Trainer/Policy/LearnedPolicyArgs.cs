using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// `eval p2-train` 的 P2 参数拆分结果：训练超参（<see cref="Config"/>）与其余交给 <see cref="CliOptions"/> 的参数。
/// 与 <see cref="LearnedLabelArgs"/> 同理：P2 参数（如 <c>--epochs=</c>）不是 CliOptions 的合法键，必须在 CliOptions 之前剥离。
/// </summary>
/// <param name="Config">训练超参（未给的键取默认值）。</param>
/// <param name="Remaining">剥离 P2 键后的参数，原序保留。</param>
internal sealed record LearnedPolicyArgs(LearnedPolicyTrainingConfig Config, string[] Remaining)
{
    /// <summary>拆分 args：识别 --epochs= --batch= --lr= --l2= --seed= --floor= --weight=，其余原样保留。非法值抛 <see cref="ArgumentException"/>。</summary>
    public static LearnedPolicyArgs Split(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var epochs = new LearnedPolicyTrainingConfig().Epochs;
        var batch = new LearnedPolicyTrainingConfig().BatchSize;
        var lr = new LearnedPolicyTrainingConfig().LearningRate;
        var l2 = new LearnedPolicyTrainingConfig().L2;
        var seed = new LearnedPolicyTrainingConfig().Seed;
        var floor = new LearnedPolicyTrainingConfig().WeightFloor;
        var weightMode = new LearnedPolicyTrainingConfig().WeightMode;
        var remaining = new List<string>();
        foreach (var arg in args)
        {
            if (arg.StartsWith("--epochs=", StringComparison.Ordinal))
                epochs = ParseInt(arg, "--epochs=");
            else if (arg.StartsWith("--batch=", StringComparison.Ordinal))
                batch = ParseInt(arg, "--batch=");
            else if (arg.StartsWith("--lr=", StringComparison.Ordinal))
                lr = ParseDouble(arg, "--lr=");
            else if (arg.StartsWith("--l2=", StringComparison.Ordinal))
                l2 = ParseDouble(arg, "--l2=");
            else if (arg.StartsWith("--floor=", StringComparison.Ordinal))
                floor = ParseDouble(arg, "--floor=");
            else if (arg.StartsWith("--seed=", StringComparison.Ordinal))
                seed = ParseSeed(arg["--seed=".Length..]);
            else if (arg.StartsWith("--weight=", StringComparison.Ordinal))
                weightMode = ParseWeightMode(arg["--weight=".Length..]);
            else
                remaining.Add(arg);
        }

        var config = new LearnedPolicyTrainingConfig
        {
            Epochs = epochs,
            BatchSize = batch,
            LearningRate = lr,
            L2 = l2,
            Seed = seed,
            WeightFloor = floor,
            WeightMode = weightMode,
        };
        config.Validate();
        return new LearnedPolicyArgs(config, remaining.ToArray());
    }

    private static int ParseInt(string arg, string key)
    {
        if (!int.TryParse(arg[key.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw new ArgumentException($"{key} expects an integer, got '{arg[key.Length..]}'.");
        return value;
    }

    private static double ParseDouble(string arg, string key)
    {
        if (!double.TryParse(arg[key.Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new ArgumentException($"{key} expects a number, got '{arg[key.Length..]}'.");
        return value;
    }

    // 权重模式：max-regret（默认，P2-c 口径）或 uniform（对照，恒为 1）。
    private static WeightMode ParseWeightMode(string text) => text switch
    {
        "max-regret" => WeightMode.MaxRegretFloor1,
        "uniform" => WeightMode.Uniform1,
        _ => throw new ArgumentException($"--weight expects max-regret|uniform, got '{text}'."),
    };

    // 种子支持 0x 十六进制或十进制。
    private static ulong ParseSeed(string text)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (ulong.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
                return hex;
            throw new ArgumentException($"--seed expects a hex value, got '{text}'.");
        }

        if (ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var decimalValue))
            return decimalValue;
        throw new ArgumentException($"--seed expects an unsigned integer, got '{text}'.");
    }
}
