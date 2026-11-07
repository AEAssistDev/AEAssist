namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>对齐读数用的最小事件行：类型、时刻、来源、目标、技能/状态 id、倍率、数值与时长。</summary>
public readonly record struct AlignmentEvent(
    long Timestamp,
    string Type,
    int Source,
    ulong? Target,
    uint Guid,
    double? Multiplier,
    long? Amount,
    long? Duration,
    int Order);
