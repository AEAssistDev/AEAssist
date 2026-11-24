namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次 DoT 施加（apply / refresh）的覆盖段 + 它自己的快照增伤倍率。
/// 倍率取自这段 DoT 的跳伤事件（`damage` 的 `multiplier`）：实测段内恒定、切段点与 `applydebuff` 对齐，口径与世界的 `BardDamageModel.CurrentMultiplier` 同类。
/// </summary>
/// <param name="Span">覆盖区间（同一目标上可重叠：刷新重叠旧段，不做合并）。</param>
/// <param name="SnapshotMultiplier">这段的快照倍率（取不到时回落 1.0，并计入回落次数）。</param>
internal readonly record struct BardReferenceKpiDotSpan(BardReferenceKpiSpan Span, float SnapshotMultiplier);
