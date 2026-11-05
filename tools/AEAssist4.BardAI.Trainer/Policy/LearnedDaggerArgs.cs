using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-d 专属参数：<c>--round=N</c>（当前只认 1）、<c>--states-per-parse=N</c>（默认 300）、<c>--seeds=M</c>（默认 8，≥2）、
/// <c>--epsilon=e</c>（默认 0.1，须为整百分比）。这些键在 <see cref="CliOptions"/> 里要么不存在要么含义不同，所以先剥离；其余原样交给 CliOptions。
/// </summary>
/// <param name="Round">DAgger 轮次。</param>
/// <param name="StatesPerParse">每份 parse 的切点上限（与 P2-b 一致）。</param>
/// <param name="Seeds">每候选的 CRN 续跑种子数 M。</param>
/// <param name="EpsilonPercent">ε 的整百分比（10 = 0.1）。</param>
/// <param name="Remaining">交给 CliOptions 的其余参数。</param>
public sealed record LearnedDaggerArgs(int Round, int StatesPerParse, int Seeds, int EpsilonPercent, string[] Remaining)
{
    private const string RoundKey = "--round=";
    private const string StatesKey = "--states-per-parse=";
    private const string SeedsKey = "--seeds=";
    private const string EpsilonKey = "--epsilon=";

    /// <summary>剥离 P2-d 参数；非法值抛 <see cref="ArgumentException"/>（入口退出码 2）。</summary>
    public static LearnedDaggerArgs Split(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var round = LearnedDaggerConstants.DefaultRound;
        var states = LearnedLabelConstants.DefaultStatesPerParse;
        var seeds = LearnedLabelConstants.DefaultSeeds;
        var epsilonPercent = LearnedDaggerConstants.DefaultEpsilonPercent;
        var remaining = new List<string>(args.Length);
        foreach (var arg in args)
        {
            if (arg.StartsWith(RoundKey, StringComparison.Ordinal))
                round = ParsePositive(arg[RoundKey.Length..], "--round");
            else if (arg.StartsWith(StatesKey, StringComparison.Ordinal))
                states = ParsePositive(arg[StatesKey.Length..], "--states-per-parse");
            else if (arg.StartsWith(SeedsKey, StringComparison.Ordinal))
                seeds = ParsePositive(arg[SeedsKey.Length..], "--seeds");
            else if (arg.StartsWith(EpsilonKey, StringComparison.Ordinal))
                epsilonPercent = ParseEpsilonPercent(arg[EpsilonKey.Length..]);
            else
                remaining.Add(arg);
        }

        if (seeds < 2)
            throw new ArgumentException("--seeds must be at least 2 (regret SE needs M-1 ≥ 1).");
        return new LearnedDaggerArgs(round, states, seeds, epsilonPercent, remaining.ToArray());
    }

    // 正整数：不可解析或 ≤ 0 都是用法错误。
    private static int ParsePositive(string text, string key)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new ArgumentException($"{key} must be a positive integer (got '{text}').");
        return value;
    }

    // ε 以小数给出，但必须是整百分比（0..1 之间），否则 ε 抽样的整数阈值无法精确表达。
    private static int ParseEpsilonPercent(string text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var epsilon)
            || !double.IsFinite(epsilon) || epsilon < 0d || epsilon > 1d)
            throw new ArgumentException($"--epsilon must be in [0,1] (got '{text}').");
        var percent = epsilon * 100d;
        if (Math.Abs(percent - Math.Round(percent)) > 1e-9)
            throw new ArgumentException($"--epsilon must be a whole percent (got '{text}').");
        return (int)Math.Round(percent);
    }
}
