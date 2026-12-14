using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;
// ─────────────────────────── 目标记忆 ───────────────────────────

/// <summary>目标记忆条目（来源：用户手动选中的最后对象）。</summary>
public readonly record struct TargetMemoryEntry(
    // 对象 ObjectId。
    ulong ObjectId,
    // 对象分类。
    CombatEntityCategory Category,
    // 观测时刻毫秒。
    long ObservedAtMs,
    // 观测时区域 TerritoryId。
    uint TerritoryId,
    // 观测时运行时会话号。
    ulong RuntimeSessionId)
{
    /// <summary>观测时记录的对象 DataId（0 表示未记录）；用于识别 ObjectId 槽位被回收复用的异种对象。</summary>
    public uint DataId { get; init; }
}

/// <summary>目标记忆：每类记住最近一次用户选中；条目为 null 表示当前会话/区域尚无记录。</summary>
public readonly record struct TargetMemorySnapshot(
    // 最近选中的敌对目标。
    TargetMemoryEntry? Hostile,
    // 最近选中的小队成员。
    TargetMemoryEntry? PartyMember,
    // 最近选中的友好目标。
    TargetMemoryEntry? Friendly);
