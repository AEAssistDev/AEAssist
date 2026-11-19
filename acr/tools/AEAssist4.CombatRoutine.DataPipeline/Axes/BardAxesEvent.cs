namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// 一条已解码的 v2 事件。轴推导只需要五类事实：可选中状态、诗人身份、施法/读条/伤害活动，
/// 以及（分类用）非 boss 单位的可选中变化；`data buffs` 另读 ability 名字与 duration。
/// 其他字段一律不读。
/// </summary>
public readonly record struct BardAxesEvent(
    long Timestamp,
    string Type,
    long? SourceId,
    long? TargetId,
    long? Targetable,
    uint AbilityId,
    int Order,
    string AbilityName = "",
    long? DurationMs = null);

/// <summary>`targetabilityupdate` / `cast` / `begincast` / `damage` 的类型常量。</summary>
public static class BardAxesEventType
{
    /// <summary>可选中状态切换。</summary>
    public const string TargetabilityUpdate = "targetabilityupdate";

    /// <summary>瞬发/读条后的落地施法。</summary>
    public const string Cast = "cast";

    /// <summary>读条开始（不落地时只有这一条）。</summary>
    public const string BeginCast = "begincast";

    /// <summary>伤害事件；`calculateddamage` 不算（与 `facts` 同口径）。</summary>
    public const string Damage = "damage";
}

