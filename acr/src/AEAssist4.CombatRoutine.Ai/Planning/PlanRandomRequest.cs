namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一次随机判定的分布声明：纯机制说"我需要一个什么样的结果"，世界负责掷。
///
/// <para>
/// 不能只给"一个概率数字"：今天的诗心判定是"每 5 次里给 4 次"的固定节拍，不是每跳独立 80%——
/// 两者均值相同、方差与相邻相关完全不同，用同一个 <c>0.8f</c> 表示会让"这是当前实现"和"这是我们要换成的采样"
/// 看起来一样。所以分布要有 <see cref="PlanRandomDistribution"/> 这一档，把"节拍"与"独立同分布"分开记。
/// 键也是语义的（接缝 + 绝对时刻），不是调用序号：候选多打一发就整体平移的配对方式会让两条候选拿错运气。
/// </para>
/// </summary>
public readonly record struct PlanRandomRequest
{
    /// <summary>没有待裁决的判定：本次转移不需要外部随机。</summary>
    public static PlanRandomRequest None { get; } = default;

    /// <summary>构造一个分布声明。</summary>
    /// <param name="key">语义键（见 <see cref="PlanRandomKey"/>）。</param>
    /// <param name="distribution">分布形状。</param>
    /// <param name="numerator">分子（伯努利是成功概率的千分比，节拍是成功次数）。</param>
    /// <param name="denominator">分母（节拍是周期长度；伯努利为 <see cref="BernoulliScale"/>）。</param>
    public PlanRandomRequest(in PlanRandomKey key, PlanRandomDistribution distribution, int numerator, int denominator)
    {
        Key = key;
        Distribution = distribution;
        Numerator = numerator;
        Denominator = denominator;
    }

    /// <summary>建一个伯努利声明（千分比）。<paramref name="permille"/> 是成功率，例如 800 = 80%。</summary>
    public static PlanRandomRequest Bernoulli(in PlanRandomKey key, int permille) =>
        new(key, PlanRandomDistribution.Bernoulli, permille, BernoulliScale);

    /// <summary>伯努利分布的千分比分母：<see cref="Numerator"/> 是"千分之几"。</summary>
    public const int BernoulliScale = 1_000;

    /// <summary>语义键。</summary>
    public PlanRandomKey Key { get; }

    /// <summary>分布形状。</summary>
    public PlanRandomDistribution Distribution { get; }

    /// <summary>分子：<see cref="PlanRandomDistribution.Bernoulli"/> 是千分比概率，节拍是成功次数。</summary>
    public int Numerator { get; }

    /// <summary>分母：<see cref="PlanRandomDistribution.Bernoulli"/> 恒为 <see cref="BernoulliScale"/>，节拍是周期长度。</summary>
    public int Denominator { get; }

    /// <summary>判定时刻（就是 <see cref="Key"/> 的时刻，备一份给不拆键的调用方）。</summary>
    public long AtMs => Key.AtMs;

    /// <summary>是否声明了一个待裁决的判定。</summary>
    public bool IsDeclared => Distribution != PlanRandomDistribution.None;

    /// <summary>诊断用的短串（英文，符合 AEAS0001）。</summary>
    public override string ToString() =>
        IsDeclared ? $"{Key} {Distribution}({Numerator}/{Denominator})" : "none";
}

/// <summary>随机分布的形状。两档的差别不是精度，是"相邻判定是否独立"——它决定期望值之外的一切（方差、连击长度）。</summary>
public enum PlanRandomDistribution : byte
{
    /// <summary>没有待裁决的判定。</summary>
    None = 0,

    /// <summary>独立同分布：每次判定各自掷一次，互不影响。契约要求的形状。</summary>
    Bernoulli = 1,

    /// <summary>
    /// 固定节拍：每 <c>Denominator</c> 次判定里给 <c>Numerator</c> 次，顺序也固定。
    /// 这一档不是生产实现（生产用 <see cref="Bernoulli"/>），保留它是因为"世界走了哪条路"必须能在产物里读出来，
    /// 而不是让固定节拍的统计口径被静默算成独立采样。裁决器对它会抛。
    /// </summary>
    CycleOfTrials = 2
}
