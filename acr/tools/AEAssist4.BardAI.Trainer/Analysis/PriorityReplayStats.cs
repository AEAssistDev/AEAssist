namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条车道上"被问到多少格、按表打出多少、两种退法各多少次"的只读快照：
/// <see cref="PriorityStateLaneStats"/> 是重放内的可变累加器，每次重放结束抄成本 record 交给上层求和。
/// </summary>
/// <param name="Accepted">按表打出的次数。</param>
/// <param name="NoBucket">桶不在表里的次数。</param>
/// <param name="NoCandidate">桶在表里但列出的动作都不在当帧候选域里的次数。</param>
/// <param name="Held">表里显式要求这一拍扣住的次数。</param>
internal sealed record PriorityLaneTally(int Accepted, int NoBucket, int NoCandidate, int Held)
{
    public static PriorityLaneTally Empty { get; } = new(0, 0, 0, 0);

    /// <summary>被问到的格子数。</summary>
    public int Waits => Accepted + NoBucket + NoCandidate + Held;

    /// <summary>接受率：按表打出的占比。</summary>
    public double Acceptance => Waits == 0 ? 0 : (double)Accepted / Waits;

    public static PriorityLaneTally Of(PriorityStateLaneStats stats) =>
        new(stats.Accepted, stats.NoBucket, stats.NoCandidate, stats.Held);

    public static PriorityLaneTally operator +(PriorityLaneTally left, PriorityLaneTally right) =>
        new(left.Accepted + right.Accepted, left.NoBucket + right.NoBucket, left.NoCandidate + right.NoCandidate, left.Held + right.Held);
}

/// <summary>
/// 一次重放（或一个集）上表策略的执行账：两条车道各自命中多少、退了多少。
/// 它回答"表能不能被执行"，与"表好不好"（期望伤害 Δ）是两件事。
/// </summary>
/// <param name="Gcd">GCD 车道。</param>
/// <param name="Ogcd">oGCD 车道。</param>
internal sealed record PriorityReplayStats(PriorityLaneTally Gcd, PriorityLaneTally Ogcd)
{
    public static PriorityReplayStats Empty { get; } = new(PriorityLaneTally.Empty, PriorityLaneTally.Empty);

    /// <summary>两条车道合计的命中次数。</summary>
    public int Accepted => Gcd.Accepted + Ogcd.Accepted;

    /// <summary>两条车道合计的桶缺失次数。</summary>
    public int NoBucket => Gcd.NoBucket + Ogcd.NoBucket;

    /// <summary>两条车道合计的候选缺失次数。</summary>
    public int NoCandidate => Gcd.NoCandidate + Ogcd.NoCandidate;

    /// <summary>两条车道合计的扣住次数。</summary>
    public int Held => Gcd.Held + Ogcd.Held;

    /// <summary>两条车道合计被问到的格子数。</summary>
    public int Waits => Gcd.Waits + Ogcd.Waits;

    /// <summary>两条车道合计的接受率。</summary>
    public double Acceptance => Waits == 0 ? 0 : (double)Accepted / Waits;

    public static PriorityReplayStats operator +(PriorityReplayStats left, PriorityReplayStats right) =>
        new(left.Gcd + right.Gcd, left.Ogcd + right.Ogcd);
}
