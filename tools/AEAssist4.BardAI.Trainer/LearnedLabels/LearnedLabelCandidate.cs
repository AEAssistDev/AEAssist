namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 标签的一个候选：动作 id（或 NONE = 0），目标（<c>boss</c>/<c>boss2</c>/空），时机偏移（毫秒，≥0）。
/// 候选与 P0.5 的 <see cref="LearnedCeilingCandidateKind"/> 一一对应，只是把"怎么造出来的"收成一个值对象。
/// </summary>
/// <param name="Kind">候选类别（参考 / NONE / 延后 / 换目标 / 时机）。</param>
/// <param name="ActionId">候选动作 id；NONE 时为 0。</param>
/// <param name="Target">目标标签；无换目标时为 null。</param>
/// <param name="TimingOffsetMs">时机后移毫秒数（0..<see cref="LearnedCeilingVariants.MaxTimingShiftMs"/>）。</param>
public sealed record LearnedLabelCandidate(
    LearnedCeilingCandidateKind Kind,
    long ActionId,
    string? Target,
    long TimingOffsetMs);
