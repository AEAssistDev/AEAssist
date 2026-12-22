using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk;

/// <summary>
/// 副本机制脚本可见的实体快照值类型（零堆分配，兼容现有 <see cref="EntitySnapshot"/> 并预留扩展底层字段）。
/// </summary>
public readonly struct EncounterActor
{
    /// <summary>实体 ObjectId。</summary>
    public ulong EntityId { get; init; }

    /// <summary>实体 DataId（BNpc/EventObj 类型标识）。</summary>
    public uint DataId { get; init; }

    /// <summary>阵营分类。</summary>
    public CombatEntityCategory Category { get; init; }

    /// <summary>三维世界坐标（雅尔姆）。</summary>
    public Vector3 PositionYalms { get; init; }

    /// <summary>XZ 平面二维坐标。</summary>
    public Vector2 PosXZ => new(PositionYalms.X, PositionYalms.Z);

    /// <summary>碰撞箱半径（雅尔姆）。</summary>
    public float HitboxRadius { get; init; }

    /// <summary>当前朝向弧度（游戏约定 <c>(sin f, cos f)</c>）。</summary>
    public float FacingRad { get; init; }

    /// <summary>是否可被选为目标。</summary>
    public bool IsTargetable { get; init; }

    /// <summary>是否敌对。</summary>
    public bool IsHostile { get; init; }

    /// <summary>是否死亡。</summary>
    public bool IsDead { get; init; }

    /// <summary>是否处于战斗状态。</summary>
    public bool InCombat { get; init; }

    /// <summary>当前 HP。</summary>
    public uint CurrentHp { get; init; }

    /// <summary>最大 HP。</summary>
    public uint MaxHp { get; init; }

    /// <summary>当前选中的目标 ObjectId。</summary>
    public ulong TargetId { get; init; }

    /// <summary>是否正在咏唱。</summary>
    public bool IsCasting { get; init; }

    /// <summary>正在咏唱的动作 ID。</summary>
    public uint CastActionId { get; init; }

    /// <summary>咏唱剩余秒数。</summary>
    public float CastRemainingSec { get; init; }

    /// <summary>咏唱总时长秒数（源自 <c>EntitySnapshot.CastTotalMs</c>）。</summary>
    public float CastTotalSec { get; init; }

    /// <summary>咏唱目标 ObjectId。</summary>
    public ulong CastTargetId { get; init; }

    /// <summary>咏唱目标地面 XZ 坐标。</summary>
    public Vector2 CastLocationXZ { get; init; }

    /// <summary>咏唱锁定朝向弧度。</summary>
    public float CastRotationRad { get; init; }

    /// <summary>当前咏唱是否可被打断。</summary>
    public bool IsCastInterruptible { get; init; }

    /// <summary>是否为玩家角色。</summary>
    public bool IsPlayer { get; init; }

    /// <summary>是否为亲信战友/剧情辅助 NPC。</summary>
    public bool IsNpcBuddy { get; init; }

    /// <summary>职业职能。</summary>
    public JobRole Role { get; init; }

    /// <summary>队内站位标记（MT..D4）。</summary>
    public PartyPosition PartyPosition { get; init; }

    /// <summary>0-based 队内槽位（非小队成员为 -1）。</summary>
    public int PartySlot { get; init; }

    /// <summary>原生对象类型编码（预留扩展参数，对应 EntityObjectKind）。</summary>
    public byte ObjectKind { get; init; }

    /// <summary>归属者 ObjectId（召唤物/机关所属实体）。</summary>
    public ulong OwnerObjectId { get; init; }

    /// <summary>对象事件状态字节（EventState）。</summary>
    public byte EventState { get; init; }

    /// <summary>对象模型状态（ModelState）。</summary>
    public ushort ModelState { get; init; }

    /// <summary>原生角色动画状态 1（AnimState1）。</summary>
    public byte AnimState1 { get; init; }

    /// <summary>原生角色动画状态 2（AnimState2）。</summary>
    public byte AnimState2 { get; init; }

    /// <summary>对象渲染标志位（RenderFlags）。</summary>
    public uint RenderFlags { get; init; }

    /// <summary>附加扩展参数（ExtraParam）。</summary>
    public uint ExtraParam { get; init; }

    /// <summary>是否存活且非零实体。</summary>
    public bool IsValid => EntityId != 0UL;

    /// <summary>是否存活。</summary>
    public bool IsAlive => EntityId != 0UL && !IsDead;

    /// <summary>
    /// 从宿主 <see cref="EntitySnapshot"/> 构造 <see cref="EncounterActor"/>，
    /// 直接读取原生扩展字段（<c>ObjectKind</c>/<c>OwnerObjectId</c>/<c>EventState</c>/<c>ModelState</c>/<c>AnimState1</c>/<c>AnimState2</c>/<c>RenderFlags</c>/<c>CastTotalMs</c>），
    /// 并保留显式非零覆盖入参以兼容单元测试。
    /// </summary>
    public EncounterActor(
        in EntitySnapshot snapshot,
        int partySlot = -1,
        PartyPosition partyPosition = PartyPosition.None,
        bool isNpcBuddy = false,
        byte objectKind = 0,
        ulong ownerObjectId = 0,
        byte eventState = 0,
        ushort modelState = 0,
        uint renderFlags = 0,
        uint extraParam = 0,
        byte animState1 = 0,
        byte animState2 = 0)
    {
        var pos = snapshot.PositionYalms ?? Vector3.Zero;
        var castLoc = snapshot.CastLocation ?? pos;
        EntityId = snapshot.ObjectId;
        DataId = snapshot.DataId;
        Category = snapshot.Category;
        PositionYalms = pos;
        HitboxRadius = snapshot.HitboxRadiusYalms ?? 0f;
        FacingRad = snapshot.FacingRadians ?? 0f;
        IsTargetable = snapshot.IsTargetable ?? false;
        IsHostile = snapshot.IsHostile ?? (snapshot.Category == CombatEntityCategory.Hostile);
        IsDead = snapshot.IsDead ?? false;
        InCombat = snapshot.InCombat ?? false;
        CurrentHp = snapshot.CurrentHp ?? 0u;
        MaxHp = snapshot.MaxHp ?? 0u;
        TargetId = snapshot.CurrentTargetObjectId ?? 0UL;
        IsCasting = snapshot.IsCasting ?? false;
        CastActionId = snapshot.CastActionId ?? 0u;
        CastRemainingSec = (snapshot.CastRemainingMs ?? 0L) * 0.001f;
        CastTotalSec = (snapshot.CastTotalMs ?? 0L) * 0.001f;
        CastTargetId = snapshot.CastTargetObjectId ?? 0UL;
        CastLocationXZ = new Vector2(castLoc.X, castLoc.Z);
        CastRotationRad = snapshot.CastRotation ?? (snapshot.FacingRadians ?? 0f);
        IsCastInterruptible = snapshot.IsCastInterruptible ?? false;
        IsPlayer = snapshot.IsPlayerCharacter ?? false;
        IsNpcBuddy = isNpcBuddy;
        Role = snapshot.Role ?? JobRole.None;
        PartyPosition = partyPosition;
        PartySlot = partySlot;
        ObjectKind = objectKind != 0 ? objectKind : (snapshot.ObjectKind is { } ok ? (byte)ok : (byte)0);
        OwnerObjectId = ownerObjectId != 0UL ? ownerObjectId : (snapshot.OwnerObjectId ?? 0UL);
        EventState = eventState != 0 ? eventState : (snapshot.EventState ?? (byte)0);
        ModelState = modelState != 0 ? modelState : (snapshot.ModelState ?? (ushort)0);
        AnimState1 = animState1 != 0 ? animState1 : (snapshot.AnimState1 ?? (byte)0);
        AnimState2 = animState2 != 0 ? animState2 : (snapshot.AnimState2 ?? (byte)0);
        RenderFlags = renderFlags != 0u ? renderFlags : unchecked((uint)(snapshot.RenderFlags ?? 0));
        ExtraParam = extraParam;
    }

    /// <summary>从本地玩家快照构造 <see cref="EncounterActor"/>。</summary>
    public static EncounterActor FromPlayer(in PlayerSnapshot player, int partySlot = 0)
    {
        var pos = player.PositionYalms ?? Vector3.Zero;
        return new EncounterActor
        {
            EntityId = player.ObjectId,
            DataId = 0u,
            Category = CombatEntityCategory.PartyMember,
            PositionYalms = pos,
            HitboxRadius = player.HitboxRadiusYalms ?? 0.5f,
            FacingRad = player.FacingRadians ?? 0f,
            IsTargetable = true,
            IsHostile = false,
            IsDead = player.IsDead ?? false,
            InCombat = player.InCombat ?? false,
            CurrentHp = player.CurrentHp ?? 0u,
            MaxHp = player.MaxHp ?? 0u,
            TargetId = player.CurrentTargetObjectId ?? 0UL,
            IsCasting = player.IsCasting ?? false,
            CastActionId = player.CastActionId ?? 0u,
            CastRemainingSec = (player.CastRemainingMs ?? 0L) * 0.001f,
            CastLocationXZ = new Vector2(pos.X, pos.Z),
            CastRotationRad = player.FacingRadians ?? 0f,
            IsPlayer = true,
            IsNpcBuddy = false,
            Role = player.Role ?? JobRole.None,
            PartyPosition = player.PartyPosition,
            PartySlot = partySlot
        };
    }

    /// <summary>从小队成员快照构造 <see cref="EncounterActor"/>。</summary>
    public static EncounterActor FromPartyMember(
        in PartyMemberSnapshot member,
        int partySlot,
        PartyPosition partyPosition = PartyPosition.None)
    {
        var pos = member.PositionYalms ?? Vector3.Zero;
        return new EncounterActor
        {
            EntityId = member.ObjectId,
            DataId = 0u,
            Category = CombatEntityCategory.PartyMember,
            PositionYalms = pos,
            HitboxRadius = member.HitboxRadiusYalms ?? 0.5f,
            FacingRad = member.FacingRadians ?? 0f,
            IsTargetable = member.IsTargetable ?? true,
            IsHostile = false,
            IsDead = member.IsDead ?? false,
            InCombat = true,
            CurrentHp = member.CurrentHp ?? 0u,
            MaxHp = member.MaxHp ?? 0u,
            IsCasting = member.IsCasting ?? false,
            CastActionId = member.CastActionId ?? 0u,
            CastRemainingSec = (member.CastRemainingMs ?? 0L) * 0.001f,
            CastLocationXZ = new Vector2(pos.X, pos.Z),
            CastRotationRad = member.FacingRadians ?? 0f,
            IsPlayer = !member.IsNpcBuddy,
            IsNpcBuddy = member.IsNpcBuddy,
            Role = member.Role ?? JobRole.None,
            PartyPosition = partyPosition,
            PartySlot = partySlot
        };
    }
}

/// <summary>
/// 副本机制脚本可见的 Buff/Debuff 状态快照（零堆分配）。
/// </summary>
public readonly struct EncounterStatus
{
    /// <summary>挂载目标 ObjectId。</summary>
    public ulong TargetEntityId { get; init; }

    /// <summary>状态 StatusId。</summary>
    public uint StatusId { get; init; }

    /// <summary>施加来源 ObjectId。</summary>
    public ulong SourceEntityId { get; init; }

    /// <summary>剩余持续秒数。</summary>
    public float RemainingSec { get; init; }

    /// <summary>层数。</summary>
    public byte Stacks { get; init; }

    /// <summary>是否可被康复/驱散。</summary>
    public bool CanDispel { get; init; }

    /// <summary>附加状态参数（ExtraParam）。</summary>
    public ushort ExtraParam { get; init; }

    /// <summary>从宿主 <see cref="StatusSnapshot"/> 构造 <see cref="EncounterStatus"/>（优先读取原生 <c>ExtraParam</c>）。</summary>
    public static EncounterStatus FromSnapshot(in StatusSnapshot snapshot, ushort extraParam = 0) =>
        new()
        {
            TargetEntityId = snapshot.TargetObjectId,
            StatusId = snapshot.StatusId,
            SourceEntityId = snapshot.SourceObjectId ?? 0UL,
            RemainingSec = (snapshot.RemainingMs ?? 0L) * 0.001f,
            Stacks = snapshot.Stacks ?? 0,
            CanDispel = snapshot.CanDispel ?? false,
            ExtraParam = extraParam != 0 ? extraParam : (snapshot.ExtraParam ?? (ushort)0)
        };
}
