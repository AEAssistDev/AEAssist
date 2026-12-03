using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

// 敌对列表与视线声明：`SimulatedCombatWorld` 的这一部分。目标选择法则在模拟器/FFLogs 重放/机制轴里
// 与生产走同一份实现（`TargetSelection`），这里只负责把"谁在敌人列表里"和"谁的视线被挡住"喂给帧。
public sealed partial class SimulatedCombatWorld
{
    // 敌对列表容量。游戏侧只有 32 槽，这里留一倍余量给显式覆盖。
    public const int EnemyListCapacity = 64;

    private readonly EnemyListEntry[] _enemyListOverride = new EnemyListEntry[EnemyListCapacity];
    private int _enemyListOverrideCount;
    private bool _enemyListDeclared;
    // 被声明为视线阻挡的目标：真实环境里由 `ActionManager.GetActionInRangeOrLoS` 的 562 回答。
    private readonly ulong[] _lineOfSightBlocked = new ulong[FactCapacity];
    private int _lineOfSightBlockedCount;

    public bool SupportsEnemyList => true;

    public bool TryCopyEnemyList(Span<EnemyListEntry> destination, out int count)
    {
        count = 0;
        if (_sourceLost)
            return false;

        if (_enemyListDeclared)
        {
            for (var index = 0; index < _enemyListOverrideCount; index++)
            {
                if (count >= destination.Length)
                    return false;
                destination[count++] = _enemyListOverride[index];
            }

            return true;
        }

        // 默认规则：当前在场、敌对、未死的实体全部在列表里。时间轴目标因此自动入列——
        // 模拟器、FFLogs 重放、机制轴都不用再各写一份"谁算敌人"。
        // 世界没有仇恨值这个概念，一律报 0：规范排序里它退化成 ObjectId 决胜，仍是确定性的。
        for (var index = 0; index < _entityCount; index++)
        {
            var snapshot = _entities[index].Snapshot;
            if (snapshot.IsHostile != true || snapshot.IsDead == true)
                continue;
            if (count >= destination.Length)
                return false;
            destination[count++] = new EnemyListEntry(snapshot.ObjectId, 0);
        }

        return true;
    }

    /// <summary>显式声明敌对列表（空数组 = 真的没有敌人）。不调用时用"在场敌对存活实体"的默认规则。</summary>
    public void SetEnemyList(ReadOnlySpan<ulong> objectIds)
    {
        _enemyListOverrideCount = Math.Min(objectIds.Length, EnemyListCapacity);
        for (var index = 0; index < _enemyListOverrideCount; index++)
            _enemyListOverride[index] = new EnemyListEntry(objectIds[index], 0);
        _enemyListDeclared = true;
    }

    /// <summary>声明带逐只敌人仇恨读数的列表，用于重放游戏上报的仇恨变化。</summary>
    public void SetEnemyListEntries(ReadOnlySpan<EnemyListEntry> entries)
    {
        _enemyListOverrideCount = Math.Min(entries.Length, EnemyListCapacity);
        entries[.._enemyListOverrideCount].CopyTo(_enemyListOverride);
        _enemyListDeclared = true;
    }

    /// <summary>声明某个目标的视线是否被挡；被挡时 `CheckActionRange` 报 LineOfSightBlocked（与真机 562 同码）。</summary>
    public void DeclareLineOfSightBlocked(ulong targetObjectId, bool blocked)
    {
        var index = IndexOfLineOfSightBlocked(targetObjectId);
        if (blocked)
        {
            if (index >= 0 || _lineOfSightBlockedCount >= _lineOfSightBlocked.Length)
                return;
            _lineOfSightBlocked[_lineOfSightBlockedCount++] = targetObjectId;
            return;
        }

        if (index < 0)
            return;
        _lineOfSightBlocked[index] = _lineOfSightBlocked[--_lineOfSightBlockedCount];
    }

    // 视线声明是"这一场"的声明：`Reset` 时与其它窄口子事实一起清。
    private void ResetEnemyList()
    {
        _enemyListOverrideCount = 0;
        _enemyListDeclared = false;
        _lineOfSightBlockedCount = 0;
    }

    private bool IsLineOfSightBlocked(ulong targetObjectId) => IndexOfLineOfSightBlocked(targetObjectId) >= 0;

    private int IndexOfLineOfSightBlocked(ulong targetObjectId)
    {
        for (var index = 0; index < _lineOfSightBlockedCount; index++)
            if (_lineOfSightBlocked[index] == targetObjectId)
                return index;
        return -1;
    }
}
