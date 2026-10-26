namespace AEAssist4.Simulation;

/// <summary>
/// B6 只读诊断：状态时间轴里的那一次变化。不是战斗状态，不参与任何判定。
/// </summary>
public enum DiagnosticStatusChange : byte
{
    /// <summary>新挂上（表里原本没有这个键）。</summary>
    Applied = 0,

    /// <summary>已经挂着，这次把它刷新了（时长/层数重写，不换键）。</summary>
    Refreshed = 1,

    /// <summary>被移除：到期、被消耗、死亡清空或宿主消失。</summary>
    Removed = 2,
}

/// <summary>
/// B6 只读诊断：一次状态施加/刷新/移除的**绝对时刻**、状态 id、宿主与剩余时长。
///
/// 它只在 <see cref="SimulatedCombatWorld.EnableStatusTimeline"/> 之后才被记录（默认关），
/// 记录本身不改世界的任何表；报告用它把"世界的 buff on/off 区间"与日志的
/// `applybuff`/`removebuff` 对齐。到期移除的时刻**精确到边界**（推进段的起点 + 剩余时长），
/// 不是"发现到期的那一步末尾"——否则 ±300 ms 的容差会在粗步长下被步长本身吃掉。
/// </summary>
public readonly record struct DiagnosticStatusEvent(
    // 绝对时刻（虚拟时钟毫秒）。
    long AtMs,
    // 状态 id。
    uint StatusId,
    // 挂载目标 object id。
    ulong TargetObjectId,
    // 这一次是施加 / 刷新 / 移除。
    DiagnosticStatusChange Change,
    // 变化之后的剩余时长；移除时为 null（已经不再有"还剩多久"）。
    long? RemainingMs);
