using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 专属参数：`--states-per-parse=N`、`--seeds=M`。
/// `--seeds` 在 <see cref="CliOptions"/> 里已被占用（`from:to` 语义），所以在交给 CliOptions 之前剥离。
/// 其余参数原样留给 <see cref="CliOptions.Parse"/>（`--sets`、`--out`、`--limit`、`--allow-research` 等）。
/// </summary>
public sealed record LearnedLabelArgs(int StatesPerParse, int Seeds, string[] Remaining)
{
    private const string StatesKey = "--states-per-parse=";
    private const string SeedsKey = "--seeds=";

    /// <summary>剥离 P2 参数；非法值抛 <see cref="ArgumentException"/>（入口退出码 2）。</summary>
    public static LearnedLabelArgs Split(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var states = LearnedLabelConstants.DefaultStatesPerParse;
        var seeds = LearnedLabelConstants.DefaultSeeds;
        var remaining = new List<string>(args.Length);
        foreach (var arg in args)
        {
            if (arg.StartsWith(StatesKey, StringComparison.Ordinal))
                states = ParsePositive(arg[StatesKey.Length..], "--states-per-parse");
            else if (arg.StartsWith(SeedsKey, StringComparison.Ordinal))
                seeds = ParsePositive(arg[SeedsKey.Length..], "--seeds");
            else
                remaining.Add(arg);
        }

        if (seeds < 2)
            throw new ArgumentException("--seeds must be at least 2 (regret SE needs M-1 ≥ 1).");
        return new LearnedLabelArgs(states, seeds, remaining.ToArray());
    }

    // 正整数解析：不可解析或 ≤ 0 都是用法错误。
    private static int ParsePositive(string text, string key)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new ArgumentException($"{key} must be a positive integer (got '{text}').");
        return value;
    }
}
