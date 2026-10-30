namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一次随机判定的**分布声明**：纯机制说"我需要一个什么样的结果"，世界负责掷
/// （<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.3）。
///
/// <para>
/// <b>为什么不是"一个概率数字"。</b>今天的诗心判定是"每 5 次里给 4 次"的<b>固定节拍</b>，
/// 而不是每跳独立 80%。两者均值相同、方差与相邻相关完全不同，用同一个
/// <c>0.8f</c> 表示会让"这是当前实现"和"这是我们要换成的采样"看起来一样——
/// 而 §4.3 明说"不沿用『可复现所以固定节拍正确』的推理"。所以分布要有
/// <see cref="PlanRandomDistribution"/> 这一档，把"节拍"与"独立同分布"分开记。
/// </para>
/// <para>
/// <b>键是语义的，不是调用序号的。</b> §4.3 点名"候选改变 RNG 调用数会错配事件"：
/// 若用"本次推演第 7 次随机调用"做配对，候选多打一发就会整体平移。
/// 所以 <see cref="Key"/> 描述的是<b>哪一次判定</b>（接缝 + 绝对时刻），
/// 与候选走了哪条分支无关。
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

    /// <summary>
    /// 建一个伯努利声明（千分比）。<paramref name="permille"/> 是成功率，例如 800 = 80%。
    /// </summary>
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

    /// <summary>
    /// 单次成功概率。**只有伯努利才有意义**：节拍分布没有"单次概率"这个量，
    /// 硬算出来（4/5 = 0.8）会把"每 5 次固定 4 次"伪装成"每跳独立 80%"。
    /// 节拍上读它会抛，而不是给一个像样的数。
    /// </summary>
    public float Probability => Distribution == PlanRandomDistribution.Bernoulli
        ? Numerator / (float)Denominator
        : throw new InvalidOperationException(
            $"A {Distribution} request has no per-trial probability; read Numerator/Denominator instead.");

    /// <summary>诊断用的短串（英文，符合 AEAS0001）。</summary>
    public override string ToString() =>
        IsDeclared ? $"{Key} {Distribution}({Numerator}/{Denominator})" : "none";
}

/// <summary>
/// 随机分布的**形状**。两档的差别不是精度，是"相邻判定是否独立"——
/// 它决定期望值之外的一切（方差、连击长度、"这一首歌拿了几层"的分布）。
/// </summary>
public enum PlanRandomDistribution : byte
{
    /// <summary>没有待裁决的判定。</summary>
    None = 0,

    /// <summary>独立同分布：每次判定各自掷一次，互不影响。§4.3 要求的形状。</summary>
    Bernoulli = 1,

    /// <summary>
    /// 固定节拍：每 <c>Denominator</c> 次判定里给 <c>Numerator</c> 次，**顺序也固定**。
    /// 它曾经是生产实现（每 5 次给前 4 次），R1.2 已换成 <see cref="Bernoulli"/>；
    /// 这一档留着是因为"世界走了哪条路"必须能在产物里读出来，而不是让旧的统计口径
    /// 被静默算成独立采样。裁决器对它会抛。
    /// </summary>
    CycleOfTrials = 2
}
