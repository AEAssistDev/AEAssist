namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>rollout 参与重解的车道：默认只有 GCD，<see cref="GcdAndOgcd"/> 才把能力技与切歌也拿进重解。</summary>
internal enum PriorityRolloutLanes
{
    /// <summary>只有 GCD 车道重解，oGCD 车道直接退宿主贪心。</summary>
    Gcd,

    /// <summary>GCD 与 oGCD 两条车道都重解。</summary>
    GcdAndOgcd
}

/// <summary><c>--rollout-lanes</c> 的文本口径与解析：命令行、报告与控制台共用同一个写法。</summary>
internal static class PriorityRolloutLanesText
{
    public const string Gcd = "Gcd";

    public const string GcdAndOgcd = "Gcd+Ogcd";

    /// <summary>解析参数值；不认识的写法返回 false（报错文案由调用方给）。</summary>
    public static bool TryParse(string? text, out PriorityRolloutLanes lanes)
    {
        lanes = PriorityRolloutLanes.Gcd;
        if (string.Equals(text, Gcd, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.Equals(text, GcdAndOgcd, StringComparison.OrdinalIgnoreCase))
            return false;

        lanes = PriorityRolloutLanes.GcdAndOgcd;
        return true;
    }

    /// <summary>枚举回写成参数值。</summary>
    public static string Of(PriorityRolloutLanes lanes) =>
        lanes == PriorityRolloutLanes.GcdAndOgcd ? GcdAndOgcd : Gcd;
}
