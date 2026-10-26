using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个 GCD 决策点的**候选面**快照（E2 §6.1 的观测面）：策略当时评分的**全部**候选与分数，
/// 而且**包含 chosen**（展开时第一支就是策略原本会打的那一发）。
///
/// 取值时机在策略刚做完选择之后：帧在回调返回后即失效，所以这里只留纯值。
/// 同一帧求值两次会得到两条快照（两次的 <see cref="AtMs"/> 相同），**去重是驱动侧的事**：
/// 消费方按 <see cref="AtMs"/> 取第一条。
///
/// <see cref="Candidates"/> 已排序：分数降序，平手按动作枚举序号升序——与 `BardPolicy.Select` 的
/// 扫描顺序（严格大于才替换）逐位一致，所以 `Candidates[0]` 就是那一帧的 argmax。
/// </summary>
/// <param name="AtMs">决策帧时刻（`CombatFrameHeader.SampledAtMs`）。</param>
/// <param name="Chosen">策略 argmax 选中的 GCD（就在 <paramref name="Candidates"/> 里）。</param>
/// <param name="Candidates">当时策略候选集里的全部动作与分数，已按分数降序 / 动作序号升序排好。</param>
public readonly record struct GcdCandidateSnapshot(
    long AtMs,
    BardAction Chosen,
    IReadOnlyList<BardCandidateScore> Candidates)
{
    /// <summary>
    /// 这一帧策略看到的状态（D4 采样用；默认 `default`）。**只读**：由 `PolicyRotationHost` 从策略
    /// 拷一份纯值，不改决策。没有装 D4 采样时它不会被读。
    /// </summary>
    public BardState State { get; init; }

    /// <summary>
    /// 这一帧的根 rollout（D4 特征/转移用；默认零值 = 没有）。数组引用归观测层，消费方只许读；
    /// 拟合器只读它、并在推进前自己 `Clone`。
    /// </summary>
    public BardRollout Root { get; init; }

    /// <summary>
    /// 这一帧搜索自己给的最优序列分（`BardSequenceDecision.Score` = 8 槽累计伤害 + 终端存量）。
    /// 它是 D4 的 **V_0 目标**（"现行搜索的价值"），不是原始 `LeafScore`。
    /// </summary>
    public double SearchScore { get; init; }
}
