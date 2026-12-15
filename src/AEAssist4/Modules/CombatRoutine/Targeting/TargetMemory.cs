using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 玩家最近选择的目标记忆（按敌对/小队/友好三类缓存，随 territory/session 切换而重置）。
public sealed class TargetMemory
{
    private uint _territoryId;
    private ulong _runtimeSessionId;
    private TargetMemoryEntry? _hostile, _party, _friendly;

    // 当前记忆的不可变快照（随帧发布）。
    public TargetMemorySnapshot Snapshot => new(_hostile, _party, _friendly);

    public void Observe(UserTargetObservation observation, uint territoryId, ulong runtimeSessionId)
    {
        EnsureSession(territoryId, runtimeSessionId);
        if (observation.Origin != TargetObservationOrigin.User || observation.ObjectId == 0 || observation.Category is not { } category)
            return;
        Remember(observation.ObjectId, category, observation.ObservedAtMs, observation.DataId);
    }

    // 仅测试用：绕开来源观察、直接拿实体快照写记忆的旁路。生产只认 `User` 来源的观测
    // （`Observe`）——给它加生产调用方等于让"目标记忆只认用户观测"这条契约失效。
    public void ObserveSelection(EntitySnapshot entity, long observedAtMs, uint territoryId, ulong runtimeSessionId)
    {
        EnsureSession(territoryId, runtimeSessionId);
        Remember(entity.ObjectId, entity.Category, observedAtMs, entity.DataId);
    }

    public void EnsureSession(uint territoryId, ulong runtimeSessionId)
    {
        if (_territoryId == territoryId && _runtimeSessionId == runtimeSessionId) return;
        _territoryId = territoryId;
        _runtimeSessionId = runtimeSessionId;
        _hostile = _party = _friendly = null;
    }

    // 当记录过非零 DataId 的 ObjectId 在当前帧实体表中变为不同 DataId 时，作废已回收的槽位（不按 DataId 顶替其他对象）。
    internal void InvalidateRecycledEntities(ReadOnlySpan<EntitySnapshot> entities, EntityIndex entityIndex = default)
    {
        if (_hostile is { DataId: > 0 } hostile && IsRecycled(entities, entityIndex, hostile))
            _hostile = null;
        if (_party is { DataId: > 0 } party && IsRecycled(entities, entityIndex, party))
            _party = null;
        if (_friendly is { DataId: > 0 } friendly && IsRecycled(entities, entityIndex, friendly))
            _friendly = null;
    }

    private static bool IsRecycled(ReadOnlySpan<EntitySnapshot> entities, EntityIndex entityIndex, in TargetMemoryEntry entry)
    {
        var slot = entityIndex.IndexOf(entities, entry.ObjectId);
        if (slot >= 0)
            return entities[slot].DataId != entry.DataId;
        if (!entityIndex.IsEmpty)
            return false;
        for (var i = 0; i < entities.Length; i++)
        {
            if (entities[i].ObjectId != entry.ObjectId)
                continue;
            return entities[i].DataId != entry.DataId;
        }
        return false;
    }

    // 按类别写入对应记忆槽；小队成员同时视作友好目标。
    private void Remember(ulong objectId, CombatEntityCategory category, long observedAtMs, uint dataId)
    {
        var entry = new TargetMemoryEntry(objectId, category, observedAtMs, _territoryId, _runtimeSessionId) { DataId = dataId };
        if (category == CombatEntityCategory.Hostile) _hostile = entry;
        if (category == CombatEntityCategory.PartyMember) { _party = entry; _friendly = entry; }
        if (category == CombatEntityCategory.Friendly) _friendly = entry;
    }
}
