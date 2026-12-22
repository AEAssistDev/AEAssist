using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// 踩塔机制静态优先级职能序号（标准高难顺时针/优先级序列 MT &gt; ST &gt; H1 &gt; H2 &gt; D1 &gt; D2 &gt; D3 &gt; D4）。
/// </summary>
public enum TowerRoleSlot : byte
{
    /// <summary>主坦克。</summary>
    Mt = 0,

    /// <summary>副坦克。</summary>
    St = 1,

    /// <summary>主治疗。</summary>
    H1 = 2,

    /// <summary>副治疗。</summary>
    H2 = 3,

    /// <summary>近战 1。</summary>
    D1 = 4,

    /// <summary>近战 2。</summary>
    D2 = 5,

    /// <summary>远敏。</summary>
    D3 = 6,

    /// <summary>法系。</summary>
    D4 = 7
}

/// <summary>
/// 单个待踩塔定义（值类型）。
/// </summary>
public readonly struct TowerSpec
{
    /// <summary>塔唯一标识。</summary>
    public uint TowerId { get; init; }

    /// <summary>塔圆心（X, Z）。</summary>
    public Vector2 Center { get; init; }

    /// <summary>塔生效半径（yalms）。</summary>
    public float RadiusYalms { get; init; }

    /// <summary>所需人数（默认 1 人塔）。</summary>
    public int RequiredCount { get; init; }
}

/// <summary>
/// 踩塔分配结果（纯值类型）。
/// </summary>
public readonly struct TowerAssignment
{
    /// <summary>是否成功分配到待踩塔。</summary>
    public bool HasAssignment { get; init; }

    /// <summary>分配给己方的塔 ID。</summary>
    public uint AssignedTowerId { get; init; }

    /// <summary>目标塔圆心。</summary>
    public Vector2 TargetCenter { get; init; }

    /// <summary>目标塔有效半径。</summary>
    public float TargetRadiusYalms { get; init; }

    /// <summary>该塔是否已由己方占用锁定。</summary>
    public bool IsLockedBySelf { get; init; }

    /// <summary>可直接传入求解器的踩塔圆盘规约。</summary>
    public GoalSpec Goal => HasAssignment
        ? GoalSpec.CreateSoakDisk(TargetCenter, MathF.Max(0.25f, TargetRadiusYalms - 0.25f))
        : GoalSpec.None();
}

/// <summary>
/// 踩塔静态优先级 + 占用锁定追踪器（零 GC 分配）。
/// 规则：当某队友在塔内持续停留 &gt; 0.4s 且移动速度 &lt; 0.5y/s 时锁定该塔归属，其余人按静态优先级自动补空塔，
/// 消除多人抢塔或反复换塔漏空。
/// </summary>
public sealed class TowerOccupancyTracker
{
    /// <summary>最大追踪塔数。</summary>
    public const int MaxTowers = 8;

    /// <summary>最大追踪队员数。</summary>
    public const int MaxMembers = 8;

    /// <summary>判定占用锁定的最短停留秒数（默认 0.4s）。</summary>
    public const float DefaultLockDwellSec = 0.4f;

    /// <summary>判定占用锁定的最大允许移速（默认 0.5y/s）。</summary>
    public const float DefaultLockMaxSpeedYalmsPerSec = 0.5f;

    private readonly OccupancySlot[] _occupancy = new OccupancySlot[MaxTowers * MaxMembers];
    private readonly float _lockDwellSec;
    private readonly float _lockMaxSpeed;

    /// <summary>构造踩塔占用追踪器。</summary>
    public TowerOccupancyTracker(
        float lockDwellSec = DefaultLockDwellSec,
        float lockMaxSpeedYalmsPerSec = DefaultLockMaxSpeedYalmsPerSec)
    {
        _lockDwellSec = MathF.Max(0.05f, lockDwellSec);
        _lockMaxSpeed = MathF.Max(0.05f, lockMaxSpeedYalmsPerSec);
    }

    /// <summary>清空全部占用停留历史。</summary>
    public void Reset() => Array.Clear(_occupancy);

    /// <summary>
    /// 更新各塔占用停留时间并计算己方的确定性踩塔分配（零堆分配）。
    /// </summary>
    public TowerAssignment UpdateAndAssign(
        ReadOnlySpan<TowerSpec> towers,
        ReadOnlySpan<AllySnapshot> partyMembers,
        ReadOnlySpan<TowerRoleSlot> memberSlots,
        AllyKinematicsTracker kinematicsTracker,
        ulong selfEntityId,
        float nowSec)
    {
        var towerCount = Math.Min(towers.Length, MaxTowers);
        var memberCount = Math.Min(Math.Min(partyMembers.Length, memberSlots.Length), MaxMembers);
        if (towerCount == 0 || memberCount == 0)
            return default;

        Span<int> remainingCap = stackalloc int[towerCount];
        Span<bool> memberLocked = stackalloc bool[memberCount];
        Span<int> memberAssignedTower = stackalloc int[memberCount];
        memberAssignedTower.Fill(-1);

        var selfMemberIdx = -1;
        for (var m = 0; m < memberCount; m++)
        {
            if (partyMembers[m].EntityId == selfEntityId)
                selfMemberIdx = m;
        }

        if (selfMemberIdx < 0)
            return default;

        // 1. 更新占用状态，识别所有满足「停留 > 0.4s 且速度 < 0.5y/s」的已锁定成员。
        for (var t = 0; t < towerCount; t++)
        {
            ref readonly var tower = ref towers[t];
            remainingCap[t] = Math.Max(1, tower.RequiredCount);
            var radiusSq = tower.RadiusYalms * tower.RadiusYalms;

            for (var m = 0; m < memberCount; m++)
            {
                ref readonly var member = ref partyMembers[m];
                var slotIdx = (t * MaxMembers) + m;
                ref var occ = ref _occupancy[slotIdx];

                var alive = (member.StatusFlags & AllyStatusFlags.Dead) == 0;
                var inside = alive && Vector2.DistanceSquared(member.Position, tower.Center) <= radiusSq;
                var speed = kinematicsTracker.TryGetKinematics(member.EntityId, out var kin) ? kin.Speed : 0f;
                var stationary = speed < _lockMaxSpeed;

                if (inside && stationary)
                {
                    if (occ.TowerId != tower.TowerId || occ.MemberEntityId != member.EntityId || !occ.Active)
                    {
                        occ = new OccupancySlot
                        {
                            Active = true,
                            TowerId = tower.TowerId,
                            MemberEntityId = member.EntityId,
                            EnteredAtSec = nowSec
                        };
                    }

                    if ((nowSec - occ.EnteredAtSec) >= _lockDwellSec && !memberLocked[m] && remainingCap[t] > 0)
                    {
                        memberLocked[m] = true;
                        memberAssignedTower[m] = t;
                        remainingCap[t]--;
                    }
                }
                else
                {
                    occ.Active = false;
                }
            }
        }

        // 若己方本身已锁定某座塔，直接坚守该塔！
        if (memberLocked[selfMemberIdx])
        {
            var myTower = towers[memberAssignedTower[selfMemberIdx]];
            return new TowerAssignment
            {
                HasAssignment = true,
                AssignedTowerId = myTower.TowerId,
                TargetCenter = myTower.Center,
                TargetRadiusYalms = myTower.RadiusYalms,
                IsLockedBySelf = true
            };
        }

        // 2. 未锁定的存活队员按静态优先级（MT > ST > H1 > H2 > D1 > D2 > D3 > D4）顺序补齐剩余未满空塔。
        Span<int> sortedMembers = stackalloc int[memberCount];
        var unlockedCount = 0;
        for (var m = 0; m < memberCount; m++)
        {
            if (!memberLocked[m] && (partyMembers[m].StatusFlags & AllyStatusFlags.Dead) == 0)
                sortedMembers[unlockedCount++] = m;
        }

        // 插入排序按 TowerRoleSlot 升序（零分配）。
        for (var i = 1; i < unlockedCount; i++)
        {
            var key = sortedMembers[i];
            var keySlot = memberSlots[key];
            var j = i - 1;
            while (j >= 0 && memberSlots[sortedMembers[j]] > keySlot)
            {
                sortedMembers[j + 1] = sortedMembers[j];
                j--;
            }

            sortedMembers[j + 1] = key;
        }

        var memberCursor = 0;
        for (var t = 0; t < towerCount && memberCursor < unlockedCount; t++)
        {
            while (remainingCap[t] > 0 && memberCursor < unlockedCount)
            {
                var mIdx = sortedMembers[memberCursor++];
                memberAssignedTower[mIdx] = t;
                remainingCap[t]--;
            }
        }

        var assignedIdx = memberAssignedTower[selfMemberIdx];
        if (assignedIdx < 0)
            return default;

        var chosenTower = towers[assignedIdx];
        return new TowerAssignment
        {
            HasAssignment = true,
            AssignedTowerId = chosenTower.TowerId,
            TargetCenter = chosenTower.Center,
            TargetRadiusYalms = chosenTower.RadiusYalms,
            IsLockedBySelf = false
        };
    }

    /// <summary>查询某座塔当前是否已被指定实体占用锁定。</summary>
    public bool IsLockedBy(uint towerId, ulong entityId, float nowSec)
    {
        for (var i = 0; i < _occupancy.Length; i++)
        {
            ref readonly var occ = ref _occupancy[i];
            if (occ.Active
                && occ.TowerId == towerId
                && occ.MemberEntityId == entityId
                && (nowSec - occ.EnteredAtSec) >= _lockDwellSec)
            {
                return true;
            }
        }

        return false;
    }

    private struct OccupancySlot
    {
        public bool Active;
        public uint TowerId;
        public ulong MemberEntityId;
        public float EnteredAtSec;
    }
}
