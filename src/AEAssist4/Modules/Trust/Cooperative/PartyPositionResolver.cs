using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// 用户显式小队标位覆盖表（优先于自动职业推导；支持按全局一致的实体 ObjectId 或本地 1-based 槽位锁定）。
/// </summary>
public sealed class PartyPositionOverrideTable
{
    /// <summary>按成员实体 ObjectId 显式锁定队内站位（跨客户端 100% 一致）。</summary>
    public Dictionary<ulong, PartyPosition> ExplicitRosterByEntityId { get; } = [];

    /// <summary>按小队槽位（1..8）显式锁定队内站位。</summary>
    public Dictionary<byte, PartyPosition> ExplicitRosterBySlot { get; } = [];

    /// <summary>清空全部显式覆盖项。</summary>
    public void Clear()
    {
        ExplicitRosterByEntityId.Clear();
        ExplicitRosterBySlot.Clear();
    }
}

/// <summary>
/// 8 人无碰撞双射小队名册中的单名成员条目（纯值类型）。
/// </summary>
public readonly struct PartyRosterEntry
{
    /// <summary>成员实体 ObjectId。</summary>
    public ulong EntityId { get; init; }

    /// <summary>确定性解析后的队内站位标记（MT..D4）。</summary>
    public PartyPosition PartyPosition { get; init; }

    /// <summary>有效战斗职能。</summary>
    public JobRole Role { get; init; }

    /// <summary>职业 ID（可选）。</summary>
    public JobId? JobId { get; init; }

    /// <summary>来源 1-based 小队槽位（未知时为 0）。</summary>
    public byte Slot { get; init; }

    /// <summary>是否为本机玩家。</summary>
    public bool IsSelf { get; init; }
}

/// <summary>8 名小队成员条目的定长内联值类型缓冲（零堆分配）。</summary>
[InlineArray(8)]
public struct PartyRosterEntryBuffer8
{
    private PartyRosterEntry _element0;
}

/// <summary>按 <see cref="PartyPosition"/> 枚举值（0..8）索引的实体 ID 查找表（零堆分配）。</summary>
[InlineArray(9)]
public struct PartyPositionEntityMap9
{
    private ulong _element0;
}

/// <summary>
/// 全队最多 8 人的无碰撞双射站位快照（<c>EntityId ↔ PartyPosition</c>，纯值类型，热路径 0 B 堆分配）。
/// </summary>
public readonly struct PartyRosterSnapshot
{
    /// <summary>标准 8 人小队最大人数。</summary>
    public const int MaxPartySize = 8;

    private readonly PartyRosterEntryBuffer8 _entries;
    private readonly PartyPositionEntityMap9 _entityByPosition;

    internal PartyRosterSnapshot(
        PartyRosterEntryBuffer8 entries,
        PartyPositionEntityMap9 entityByPosition,
        int count,
        ulong selfEntityId,
        PartyPosition selfPosition,
        PartyPositionMask assignedPositionMask,
        bool isCollisionFree)
    {
        _entries = entries;
        _entityByPosition = entityByPosition;
        Count = count;
        SelfEntityId = selfEntityId;
        SelfPosition = selfPosition;
        AssignedPositionMask = assignedPositionMask;
        IsCollisionFree = isCollisionFree;
    }

    /// <summary>已解析的有效小队成员数量（0..8）。</summary>
    public int Count { get; }

    /// <summary>本机玩家实体 ObjectId（未登录时为 0）。</summary>
    public ulong SelfEntityId { get; }

    /// <summary>本机玩家解析后的队内站位标记。</summary>
    public PartyPosition SelfPosition { get; }

    /// <summary>当前已分配的全部队内站位位掩码。</summary>
    public PartyPositionMask AssignedPositionMask { get; }

    /// <summary>名册是否构成严格无碰撞双射（无重复实体、无重复站位）。</summary>
    public bool IsCollisionFree { get; }

    /// <summary>按规范顺序（MT..D4 升序）读取第 <paramref name="index"/> 条成员记录。</summary>
    public PartyRosterEntry GetEntry(int index) =>
        (uint)index < (uint)Count ? _entries[index] : default;

    /// <summary>按实体 ObjectId 查询解析站位标记（未找到返回 <see cref="PartyPosition.None"/>，0 B 分配）。</summary>
    public PartyPosition GetPosition(ulong entityId) =>
        TryGetPosition(entityId, out var pos) ? pos : PartyPosition.None;

    /// <summary>尝试按实体 ObjectId 查询解析站位标记（0 B 分配）。</summary>
    public bool TryGetPosition(ulong entityId, out PartyPosition position)
    {
        if (entityId != 0UL)
        {
            for (var i = 0; i < Count; i++)
            {
                if (_entries[i].EntityId == entityId)
                {
                    position = _entries[i].PartyPosition;
                    return position != PartyPosition.None;
                }
            }
        }

        position = PartyPosition.None;
        return false;
    }

    /// <summary>按队内站位标记 O(1) 反向查询对应实体 ObjectId（0 B 分配）。</summary>
    public bool TryGetEntityId(PartyPosition position, out ulong entityId)
    {
        var idx = (int)position;
        if (position is >= PartyPosition.MT and <= PartyPosition.D4 && (uint)idx < 9u)
        {
            var found = _entityByPosition[idx];
            if (found != 0UL)
            {
                entityId = found;
                return true;
            }
        }

        entityId = 0UL;
        return false;
    }

    /// <summary>按实体 ObjectId 查询完整名册条目（0 B 分配）。</summary>
    public bool TryGetEntry(ulong entityId, out PartyRosterEntry entry)
    {
        if (entityId != 0UL)
        {
            for (var i = 0; i < Count; i++)
            {
                if (_entries[i].EntityId == entityId)
                {
                    entry = _entries[i];
                    return true;
                }
            }
        }

        entry = default;
        return false;
    }

    /// <summary>按队内站位标记查询完整名册条目（0 B 分配）。</summary>
    public bool TryGetEntry(PartyPosition position, out PartyRosterEntry entry)
    {
        if (position is >= PartyPosition.MT and <= PartyPosition.D4)
        {
            for (var i = 0; i < Count; i++)
            {
                if (_entries[i].PartyPosition == position)
                {
                    entry = _entries[i];
                    return true;
                }
            }
        }

        entry = default;
        return false;
    }

    /// <summary>将解析结果原地回填到 <see cref="PartyMemberSnapshot"/> 切片的 <c>ResolvedPartyPosition</c>（0 B 分配）。</summary>
    public void ApplyTo(Span<PartyMemberSnapshot> members)
    {
        for (var i = 0; i < members.Length; i++)
        {
            if (TryGetPosition(members[i].ObjectId, out var pos))
                members[i] = members[i] with { ResolvedPartyPosition = pos };
        }
    }
}

/// <summary>
/// 全队 8 人确定性 <see cref="PartyPosition"/> 解析器（严格 0 B 堆分配，多客户端同脚本零冲突）。
/// <para>
/// 算法不依赖各自客户端不同的 PartyList 局部排序：先按 <c>EntityId</c> 规范化全队成员，再扣除显式覆盖与锁定位置，
/// 其余同桶双人严格按确定性键 <c>(JobSortRank, EntityId)</c> 分配剩余站位，确保同一队伍中 8 台不同客户端
/// 推导出的全队 <c>MT/ST/H1/H2/D1/D2/D3/D4</c> 映射 100% 完全一致、零抢位冲突。
/// </para>
/// </summary>
public sealed class PartyPositionResolver
{
    private struct MemberDraft
    {
        public ulong EntityId;
        public JobId? JobId;
        public JobRole Role;
        public byte Slot;
        public bool IsSelf;
        public PartyPosition PreResolvedPosition;
        public PartyPosition AssignedPosition;
        public int JobSortRank;
    }

    [InlineArray(8)]
    private struct MemberDraftBuffer8
    {
        private MemberDraft _element0;
    }

    [InlineArray(8)]
    private struct IntBuffer8
    {
        private int _element0;
    }

    private static ReadOnlySpan<PartyPosition> TankPrimary => [PartyPosition.MT, PartyPosition.ST];
    private static ReadOnlySpan<PartyPosition> HealerPrimary => [PartyPosition.H1, PartyPosition.H2];
    private static ReadOnlySpan<PartyPosition> MeleePrimary => [PartyPosition.D1, PartyPosition.D2];
    private static ReadOnlySpan<PartyPosition> RangedPrimary => [PartyPosition.D3];
    private static ReadOnlySpan<PartyPosition> CasterPrimary => [PartyPosition.D4];

    private static ReadOnlySpan<PartyPosition> RangedOverflow => [PartyPosition.D3, PartyPosition.D4, PartyPosition.D2, PartyPosition.D1];
    private static ReadOnlySpan<PartyPosition> CasterOverflow => [PartyPosition.D4, PartyPosition.D3, PartyPosition.D2, PartyPosition.D1];
    private static ReadOnlySpan<PartyPosition> MeleeOverflow => [PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4];
    private static ReadOnlySpan<PartyPosition> TankOverflow =>
    [
        PartyPosition.MT, PartyPosition.ST, PartyPosition.D1, PartyPosition.D2,
        PartyPosition.D3, PartyPosition.D4, PartyPosition.H1, PartyPosition.H2
    ];
    private static ReadOnlySpan<PartyPosition> HealerOverflow =>
    [
        PartyPosition.H1, PartyPosition.H2, PartyPosition.D4, PartyPosition.D3,
        PartyPosition.D2, PartyPosition.D1, PartyPosition.ST, PartyPosition.MT
    ];
    private static ReadOnlySpan<PartyPosition> AllPositionsOrdered =>
    [
        PartyPosition.MT, PartyPosition.ST, PartyPosition.H1, PartyPosition.H2,
        PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4
    ];

    /// <summary>从单帧快照与可选显式覆盖表解析全队 8 人无碰撞确定性站位名册（0 B 堆分配）。</summary>
    public PartyRosterSnapshot Resolve(in CombatFrame frame, PartyPositionOverrideTable? overrides = null) =>
        ResolveDeterministic(in frame, overrides);

    /// <summary>无状态静态入口：从单帧快照与可选显式覆盖表解析全队 8 人无碰撞确定性站位名册（0 B 堆分配）。</summary>
    public static PartyRosterSnapshot ResolveDeterministic(
        in CombatFrame frame,
        PartyPositionOverrideTable? overrides = null)
    {
        var drafts = default(MemberDraftBuffer8);
        var count = CollectUniqueMembers(in frame, ref drafts);
        if (count == 0)
            return default;

        // 1. 立即按 EntityId 升序规范化成员顺序，彻底消除各客户端 PartyList 局部排序差异。
        SortDraftsByEntityId(ref drafts, count);

        var usedMask = PartyPositionMask.None;

        // 2. 应用显式覆盖与锁定位置（优先级：ExplicitByEntityId > ExplicitBySlot > Player.PartyPosition > Snapshot.ResolvedPartyPosition）。
        if (overrides is not null && overrides.ExplicitRosterByEntityId.Count > 0)
        {
            for (var i = 0; i < count; i++)
            {
                if (overrides.ExplicitRosterByEntityId.TryGetValue(drafts[i].EntityId, out var pos))
                    TryAssignPosition(ref drafts[i], pos, ref usedMask);
            }
        }

        if (overrides is not null && overrides.ExplicitRosterBySlot.Count > 0)
        {
            for (var i = 0; i < count; i++)
            {
                if (drafts[i].AssignedPosition != PartyPosition.None || drafts[i].Slot == 0)
                    continue;

                if (overrides.ExplicitRosterBySlot.TryGetValue(drafts[i].Slot, out var pos))
                    TryAssignPosition(ref drafts[i], pos, ref usedMask);
            }
        }

        if (frame.Player.PartyPosition != PartyPosition.None)
        {
            for (var i = 0; i < count; i++)
            {
                if (drafts[i].IsSelf)
                {
                    TryAssignPosition(ref drafts[i], frame.Player.PartyPosition, ref usedMask);
                    break;
                }
            }
        }

        for (var i = 0; i < count; i++)
        {
            if (drafts[i].AssignedPosition == PartyPosition.None && drafts[i].PreResolvedPosition != PartyPosition.None)
                TryAssignPosition(ref drafts[i], drafts[i].PreResolvedPosition, ref usedMask);
        }

        // 3. 主职能桶分配：同桶严格按 (JobSortRank, EntityId) 分配，保证 8 台客户端推导完全一致。
        AssignRoleBucket(ref drafts, count, JobRole.Tank, TankPrimary, ref usedMask);
        AssignRoleBucket(ref drafts, count, JobRole.Healer, HealerPrimary, ref usedMask);
        AssignRoleBucket(ref drafts, count, JobRole.MeleeDps, MeleePrimary, ref usedMask);
        AssignRoleBucket(ref drafts, count, JobRole.RangedDps, RangedPrimary, ref usedMask);
        AssignRoleBucket(ref drafts, count, JobRole.MagicDps, CasterPrimary, ref usedMask);

        // 4. 非标阵容二次职能族溢出分配（如双法系、双远敏、三近战、三坦克）。
        AssignRoleBucket(ref drafts, count, JobRole.RangedDps, RangedOverflow, ref usedMask);
        AssignRoleBucket(ref drafts, count, JobRole.MagicDps, CasterOverflow, ref usedMask);
        AssignRoleBucket(ref drafts, count, JobRole.MeleeDps, MeleeOverflow, ref usedMask);
        AssignRoleBucket(ref drafts, count, JobRole.Tank, TankOverflow, ref usedMask);
        AssignRoleBucket(ref drafts, count, JobRole.Healer, HealerOverflow, ref usedMask);

        // 5. 最终兜底：为未知职能或极端编队按 (JobSortRank, EntityId) 分配剩余空位，确保无碰撞双射。
        AssignRemaining(ref drafts, count, AllPositionsOrdered, ref usedMask);

        // 6. 按 PartyPosition (MT..D4) 升序打包结果，确保快照顺序在全部客户端完全一致。
        SortDraftsByAssignedPosition(ref drafts, count);

        var entries = default(PartyRosterEntryBuffer8);
        var entityByPos = default(PartyPositionEntityMap9);
        var selfEntityId = frame.Player.ObjectId;
        var selfPosition = PartyPosition.None;
        var seenPositions = PartyPositionMask.None;
        var isCollisionFree = true;

        for (var i = 0; i < count; i++)
        {
            ref readonly var d = ref drafts[i];
            var pos = d.AssignedPosition;
            var posMask = pos.ToMask();
            if (posMask == PartyPositionMask.None || (seenPositions & posMask) != PartyPositionMask.None)
                isCollisionFree = false;
            else
                seenPositions |= posMask;

            if (pos is >= PartyPosition.MT and <= PartyPosition.D4)
                entityByPos[(int)pos] = d.EntityId;

            if (d.IsSelf)
                selfPosition = pos;

            entries[i] = new PartyRosterEntry
            {
                EntityId = d.EntityId,
                PartyPosition = pos,
                Role = d.Role,
                JobId = d.JobId,
                Slot = d.Slot,
                IsSelf = d.IsSelf
            };
        }

        return new PartyRosterSnapshot(
            entries,
            entityByPos,
            count,
            selfEntityId,
            selfPosition,
            seenPositions,
            isCollisionFree);
    }

    /// <summary>根据职业与声明职能推导有效战斗职能（优先非 None 声明值，否则由 <see cref="JobId"/> 精确反推）。</summary>
    public static JobRole InferRole(JobId? jobId, JobRole? declaredRole)
    {
        if (declaredRole is { } r && r != JobRole.None)
            return r;

        if (jobId is not { } id)
            return JobRole.None;

        return id switch
        {
            JobId.Gladiator or JobId.Paladin or JobId.Marauder or JobId.Warrior
                or JobId.DarkKnight or JobId.Gunbreaker => JobRole.Tank,

            JobId.Conjurer or JobId.WhiteMage or JobId.Scholar
                or JobId.Astrologian or JobId.Sage => JobRole.Healer,

            JobId.Pugilist or JobId.Monk or JobId.Lancer or JobId.Dragoon
                or JobId.Rogue or JobId.Ninja or JobId.Samurai
                or JobId.Reaper or JobId.Viper => JobRole.MeleeDps,

            JobId.Archer or JobId.Bard or JobId.Machinist or JobId.Dancer => JobRole.RangedDps,

            JobId.Thaumaturge or JobId.BlackMage or JobId.Arcanist or JobId.Summoner
                or JobId.RedMage or JobId.BlueMage or JobId.Pictomancer => JobRole.MagicDps,

            _ => JobRole.None
        };
    }

    /// <summary>
    /// 返回跨客户端一致的职业桶内排序权重（数值越小越优先分得靠前位置，如 WAR→MT、纯奶→H1、盾奶→H2）。
    /// </summary>
    public static int GetJobSortRank(JobId? jobId, JobRole role)
    {
        if (jobId is { } id)
        {
            return id switch
            {
                // Tanks: MT 偏好 WAR/DRK，ST 偏好 GNB/PLD
                JobId.Warrior or JobId.Marauder => 10,
                JobId.DarkKnight => 11,
                JobId.Gunbreaker => 12,
                JobId.Paladin or JobId.Gladiator => 13,

                // Healers: H1 纯奶（WHM/AST），H2 盾奶（SCH/SGE）
                JobId.WhiteMage or JobId.Conjurer => 20,
                JobId.Astrologian => 21,
                JobId.Scholar => 22,
                JobId.Sage => 23,

                // Melees: D1/D2 确定性职业偏序
                JobId.Samurai => 30,
                JobId.Monk or JobId.Pugilist => 31,
                JobId.Reaper => 32,
                JobId.Viper => 33,
                JobId.Dragoon or JobId.Lancer => 34,
                JobId.Ninja or JobId.Rogue => 35,

                // Physical Ranged: D3
                JobId.Bard or JobId.Archer => 40,
                JobId.Machinist => 41,
                JobId.Dancer => 42,

                // Magic Ranged (Caster): D4
                JobId.BlackMage or JobId.Thaumaturge => 50,
                JobId.Pictomancer => 51,
                JobId.Summoner or JobId.Arcanist => 52,
                JobId.RedMage => 53,
                JobId.BlueMage => 54,

                _ => 90 + ((int)id & 0xFF)
            };
        }

        return role switch
        {
            JobRole.Tank => 19,
            JobRole.Healer => 29,
            JobRole.MeleeDps => 39,
            JobRole.RangedDps => 49,
            JobRole.MagicDps => 59,
            _ => 999
        };
    }

    private static int CollectUniqueMembers(in CombatFrame frame, ref MemberDraftBuffer8 drafts)
    {
        var count = 0;

        if (frame.Player.ObjectId != 0UL)
        {
            var role = InferRole(frame.Player.JobId, frame.Player.Role);
            drafts[count++] = new MemberDraft
            {
                EntityId = frame.Player.ObjectId,
                JobId = frame.Player.JobId,
                Role = role,
                Slot = 1,
                IsSelf = true,
                PreResolvedPosition = PartyPosition.None,
                AssignedPosition = PartyPosition.None,
                JobSortRank = GetJobSortRank(frame.Player.JobId, role)
            };
        }

        var party = frame.Party.Span;
        for (var i = 0; i < party.Length; i++)
        {
            ref readonly var pm = ref party[i];
            if (pm.ObjectId == 0UL)
                continue;

            var existingIdx = -1;
            for (var j = 0; j < count; j++)
            {
                if (drafts[j].EntityId == pm.ObjectId)
                {
                    existingIdx = j;
                    break;
                }
            }

            if (existingIdx >= 0)
            {
                ref var existing = ref drafts[existingIdx];
                if (pm.Slot > 0)
                    existing.Slot = pm.Slot;
                if (!existing.JobId.HasValue && pm.JobId.HasValue)
                    existing.JobId = pm.JobId;
                if (existing.Role == JobRole.None)
                    existing.Role = InferRole(existing.JobId, pm.Role);
                existing.JobSortRank = GetJobSortRank(existing.JobId, existing.Role);
                if (existing.PreResolvedPosition == PartyPosition.None && pm.ResolvedPartyPosition != PartyPosition.None)
                    existing.PreResolvedPosition = pm.ResolvedPartyPosition;
                continue;
            }

            if (count >= PartyRosterSnapshot.MaxPartySize)
                break;

            var role = InferRole(pm.JobId, pm.Role);
            drafts[count++] = new MemberDraft
            {
                EntityId = pm.ObjectId,
                JobId = pm.JobId,
                Role = role,
                Slot = pm.Slot,
                IsSelf = false,
                PreResolvedPosition = pm.ResolvedPartyPosition,
                AssignedPosition = PartyPosition.None,
                JobSortRank = GetJobSortRank(pm.JobId, role)
            };
        }

        return count;
    }

    private static void SortDraftsByEntityId(ref MemberDraftBuffer8 drafts, int count)
    {
        for (var i = 1; i < count; i++)
        {
            var key = drafts[i];
            var j = i - 1;
            while (j >= 0 && drafts[j].EntityId > key.EntityId)
            {
                drafts[j + 1] = drafts[j];
                j--;
            }

            drafts[j + 1] = key;
        }
    }

    private static void SortDraftsByAssignedPosition(ref MemberDraftBuffer8 drafts, int count)
    {
        for (var i = 1; i < count; i++)
        {
            var key = drafts[i];
            var j = i - 1;
            while (j >= 0 && CompareByPosition(in drafts[j], in key) > 0)
            {
                drafts[j + 1] = drafts[j];
                j--;
            }

            drafts[j + 1] = key;
        }
    }

    private static int CompareByPosition(in MemberDraft a, in MemberDraft b)
    {
        var pa = a.AssignedPosition == PartyPosition.None ? 99 : (int)a.AssignedPosition;
        var pb = b.AssignedPosition == PartyPosition.None ? 99 : (int)b.AssignedPosition;
        var cmp = pa.CompareTo(pb);
        return cmp != 0 ? cmp : a.EntityId.CompareTo(b.EntityId);
    }

    private static bool TryAssignPosition(ref MemberDraft draft, PartyPosition pos, ref PartyPositionMask usedMask)
    {
        if (draft.AssignedPosition != PartyPosition.None)
            return false;

        if (pos is < PartyPosition.MT or > PartyPosition.D4)
            return false;

        var mask = pos.ToMask();
        if ((usedMask & mask) != PartyPositionMask.None)
            return false;

        draft.AssignedPosition = pos;
        usedMask |= mask;
        return true;
    }

    private static void AssignRoleBucket(
        ref MemberDraftBuffer8 drafts,
        int count,
        JobRole targetRole,
        ReadOnlySpan<PartyPosition> candidatePositions,
        ref PartyPositionMask usedMask)
    {
        var indices = default(IntBuffer8);
        var candidateCount = 0;

        for (var i = 0; i < count; i++)
        {
            if (drafts[i].AssignedPosition == PartyPosition.None && drafts[i].Role == targetRole)
                indices[candidateCount++] = i;
        }

        if (candidateCount == 0)
            return;

        SortBucketByJobRankAndEntityId(ref drafts, ref indices, candidateCount);
        AssignCandidatesToPositions(ref drafts, ref indices, candidateCount, candidatePositions, ref usedMask);
    }

    private static void AssignRemaining(
        ref MemberDraftBuffer8 drafts,
        int count,
        ReadOnlySpan<PartyPosition> candidatePositions,
        ref PartyPositionMask usedMask)
    {
        var indices = default(IntBuffer8);
        var candidateCount = 0;

        for (var i = 0; i < count; i++)
        {
            if (drafts[i].AssignedPosition == PartyPosition.None)
                indices[candidateCount++] = i;
        }

        if (candidateCount == 0)
            return;

        SortBucketByJobRankAndEntityId(ref drafts, ref indices, candidateCount);
        AssignCandidatesToPositions(ref drafts, ref indices, candidateCount, candidatePositions, ref usedMask);
    }

    private static void SortBucketByJobRankAndEntityId(
        ref MemberDraftBuffer8 drafts,
        ref IntBuffer8 indices,
        int candidateCount)
    {
        for (var i = 1; i < candidateCount; i++)
        {
            var keyIdx = indices[i];
            var keyRank = drafts[keyIdx].JobSortRank;
            var keyId = drafts[keyIdx].EntityId;
            var j = i - 1;
            while (j >= 0)
            {
                var prevIdx = indices[j];
                var prevRank = drafts[prevIdx].JobSortRank;
                var prevId = drafts[prevIdx].EntityId;
                if (prevRank > keyRank || (prevRank == keyRank && prevId > keyId))
                {
                    indices[j + 1] = prevIdx;
                    j--;
                }
                else
                {
                    break;
                }
            }

            indices[j + 1] = keyIdx;
        }
    }

    private static void AssignCandidatesToPositions(
        ref MemberDraftBuffer8 drafts,
        ref IntBuffer8 indices,
        int candidateCount,
        ReadOnlySpan<PartyPosition> candidatePositions,
        ref PartyPositionMask usedMask)
    {
        var posCursor = 0;
        for (var c = 0; c < candidateCount; c++)
        {
            while (posCursor < candidatePositions.Length
                   && (usedMask & candidatePositions[posCursor].ToMask()) != PartyPositionMask.None)
            {
                posCursor++;
            }

            if (posCursor >= candidatePositions.Length)
                break;

            TryAssignPosition(ref drafts[indices[c]], candidatePositions[posCursor], ref usedMask);
            posCursor++;
        }
    }
}
