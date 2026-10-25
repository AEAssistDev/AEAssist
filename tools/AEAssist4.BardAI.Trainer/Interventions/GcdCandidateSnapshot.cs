using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个 GCD 决策点的**候选面**快照（E2 §6.1 的观测面）：策略当时评分的**全部**候选与分数，
/// 而且**包含 chosen**（展开时第一支就是策略原本会打的那一发）。
///
/// 取值时机在策略刚做完选择、W1 的两个钩子之后：帧在回调返回后即失效，所以这里只留纯值。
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
    IReadOnlyList<BardCandidateScore> Candidates);
