using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk;

/// <summary>
/// 单帧只读战斗世界视图（<c>readonly ref struct</c>，直接借用宿主预分配切片，零堆分配）。
/// </summary>
public readonly ref struct EncounterWorldView
{
    /// <summary>当前战斗时间基准（秒）。</summary>
    public float NowSec { get; init; }

    /// <summary>距离上一帧的增量秒数。</summary>
    public float DeltaSec { get; init; }

    /// <summary>当前副本区域 TerritoryId。</summary>
    public uint TerritoryId { get; init; }

    /// <summary>当前状态机阶段 ID。</summary>
    public string PhaseId { get; init; }

    /// <summary>当前阶段已持续秒数。</summary>
    public float PhaseElapsedSec { get; init; }

    /// <summary>本地玩家快照。</summary>
    public EncounterActor Player { get; init; }

    /// <summary>本地玩家在 <see cref="Party"/> 中的 0-based 槽位（未知时为 -1）。</summary>
    public int PlayerSlot { get; init; }

    /// <summary>主 Boss 快照（若存在）。</summary>
    public EncounterActor PrimaryBoss { get; init; }

    /// <summary>当前帧是否观测到有效主 Boss。</summary>
    public bool HasPrimaryBoss { get; init; }

    /// <summary>小队成员切片（含本地玩家与队友/亲信 NPC）。</summary>
    public ReadOnlySpan<EncounterActor> Party { get; init; }

    /// <summary>场内观测到的实体切片（敌对、机关、场地物件等）。</summary>
    public ReadOnlySpan<EncounterActor> Actors { get; init; }

    /// <summary>当前帧状态效果切片。</summary>
    public ReadOnlySpan<EncounterStatus> Statuses { get; init; }

    /// <summary>当前活跃场地边界。</summary>
    public SdkArenaBounds Arena { get; init; }

    /// <summary>Pull 级跨阶段黑板。</summary>
    public EncounterBlackboard Blackboard { get; init; }

    /// <summary>按 ObjectId 在小队与场内实体中查找实体（零堆分配）。</summary>
    public bool TryFindActor(ulong entityId, out EncounterActor actor)
    {
        if (entityId == 0UL)
        {
            actor = default;
            return false;
        }

        if (Player.EntityId == entityId)
        {
            actor = Player;
            return true;
        }

        if (HasPrimaryBoss && PrimaryBoss.EntityId == entityId)
        {
            actor = PrimaryBoss;
            return true;
        }

        for (var i = 0; i < Party.Length; i++)
        {
            if (Party[i].EntityId == entityId)
            {
                actor = Party[i];
                return true;
            }
        }

        for (var i = 0; i < Actors.Length; i++)
        {
            if (Actors[i].EntityId == entityId)
            {
                actor = Actors[i];
                return true;
            }
        }

        actor = default;
        return false;
    }

    /// <summary>按 ObjectId 查找其在小队中的 0-based 槽位。</summary>
    public bool TryFindPartySlot(ulong entityId, out int slot)
    {
        if (entityId != 0UL)
        {
            for (var i = 0; i < Party.Length; i++)
            {
                if (Party[i].EntityId == entityId)
                {
                    slot = Party[i].PartySlot >= 0 ? Party[i].PartySlot : i;
                    return true;
                }
            }
        }
        slot = -1;
        return false;
    }

    /// <summary>按 0-based 槽位获取小队成员。</summary>
    public bool TryGetPartyMember(int slot, out EncounterActor member)
    {
        if ((uint)slot < (uint)Party.Length)
        {
            var candidate = Party[slot];
            if (candidate.PartySlot < 0 || candidate.PartySlot == slot)
            {
                member = candidate;
                return true;
            }
        }

        for (var i = 0; i < Party.Length; i++)
        {
            if (Party[i].PartySlot == slot)
            {
                member = Party[i];
                return true;
            }
        }

        member = default;
        return false;
    }

    /// <summary>按 0-based 队内槽位查询成员的解析站位标记（MT..D4，零堆分配）。</summary>
    public PartyPosition GetPartyPosition(int slot) =>
        TryGetPartyMember(slot, out var member) ? member.PartyPosition : PartyPosition.None;

    /// <summary>按实体 ObjectId 查询其解析站位标记（MT..D4，零堆分配）。</summary>
    public PartyPosition GetEntityPartyPosition(ulong entityId)
    {
        if (entityId == 0UL)
            return PartyPosition.None;

        if (Player.EntityId == entityId && Player.PartyPosition != PartyPosition.None)
            return Player.PartyPosition;

        for (var i = 0; i < Party.Length; i++)
        {
            if (Party[i].EntityId == entityId)
                return Party[i].PartyPosition;
        }

        return Player.EntityId == entityId ? Player.PartyPosition : PartyPosition.None;
    }

    /// <summary>按队内站位标记（MT..D4）反向查找对应成员实体 ObjectId（零堆分配）。</summary>
    public bool TryFindEntityByPartyPosition(PartyPosition pos, out ulong entityId)
    {
        if (pos != PartyPosition.None)
        {
            for (var i = 0; i < Party.Length; i++)
            {
                if (Party[i].PartyPosition == pos && Party[i].EntityId != 0UL)
                {
                    entityId = Party[i].EntityId;
                    return true;
                }
            }

            if (Player.PartyPosition == pos && Player.EntityId != 0UL)
            {
                entityId = Player.EntityId;
                return true;
            }
        }

        entityId = 0UL;
        return false;
    }

    /// <summary>判断指定实体是否持有某个 StatusId。</summary>
    public bool HasStatus(ulong entityId, uint statusId) =>
        TryGetStatus(entityId, statusId, out _);

    /// <summary>尝试查询指定实体上的某个状态快照。</summary>
    public bool TryGetStatus(ulong entityId, uint statusId, out EncounterStatus status)
    {
        if (entityId != 0UL && statusId != 0u)
        {
            for (var i = 0; i < Statuses.Length; i++)
            {
                var s = Statuses[i];
                if (s.TargetEntityId == entityId && s.StatusId == statusId)
                {
                    status = s;
                    return true;
                }
            }
        }
        status = default;
        return false;
    }

    /// <summary>按 DataId 批量查找场内实体写入调用方缓冲，返回命中数（零堆分配）。</summary>
    public int FindActorsByDataId(uint dataId, Span<EncounterActor> buffer)
    {
        var count = 0;
        for (var i = 0; i < Actors.Length && count < buffer.Length; i++)
        {
            if (Actors[i].DataId == dataId)
                buffer[count++] = Actors[i];
        }
        return count;
    }

    /// <summary>判断指定实体当前是否持有任一标准防击退免疫状态（1209/160/2663/1722/2345）。</summary>
    public bool HasKnockbackImmunity(ulong entityId, float minRemainingSec = 0f)
    {
        if (entityId == 0UL)
            return false;

        for (var i = 0; i < Statuses.Length; i++)
        {
            var s = Statuses[i];
            if (s.TargetEntityId != entityId || s.RemainingSec < minRemainingSec)
                continue;

            if (s.StatusId is 1209u or 160u or 2663u or 1722u or 2345u)
                return true;
        }
        return false;
    }
}
