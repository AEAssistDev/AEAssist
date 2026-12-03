using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;
/// <summary>帧头的稳定身份与采样信息。</summary>
public readonly record struct CombatFrameHeader(
    // 采样时刻（宿主单调时钟毫秒）。
    long SampledAtMs,
    // 当前区域 TerritoryId（uint，0 表示未知）。
    uint TerritoryId,
    // 运行时会话号；宿主重启/换号后变化，用于作废跨会话记忆。
    ulong RuntimeSessionId,
    // 动作采样配置 generation；配置变更后递增。
    long SamplerGeneration = 0);

// ─────────────────────────── 玩家与实体 ───────────────────────────

/// <summary>敌对目标分类。</summary>
public enum CombatEntityCategory : byte
{
    /// <summary>敌对单位。</summary>
    Hostile,
    /// <summary>小队成员。</summary>
    PartyMember,
    /// <summary>友好单位（非小队）。</summary>
    Friendly
}

/// <summary>
/// 本地玩家在采样时刻的快照；可空字段表示来源未能提供该值。
/// 新增事实加在下面的体属性里（具名 <c>init</c>），<b>不要动主构造器</b>——追加位置参数会改掉构造函数与
/// 生成的 <c>Deconstruct</c> 签名，让按旧契约编译的 ACR 在加载期炸成整目录失败。
/// </summary>
public readonly record struct PlayerSnapshot(
    // 玩家 ObjectId。
    ulong ObjectId,
    // 职业（ClassJob RowId，见 <see cref="JobId"/>）；null 表示未知。
    JobId? JobId,
    // 等级。
    byte? Level,
    // 位置（雅尔姆）。
    Vector3? PositionYalms,
    // 面向弧度（游戏约定：朝向 f 对应方向 (sin f, cos f)，可直接喂给 Geometry 的各形状判定）。
    float? FacingRadians,
    // 当前 HP。
    uint? CurrentHp,
    // 最大 HP。
    uint? MaxHp,
    // 当前 MP。
    uint? CurrentMp,
    // 最大 MP。
    uint? MaxMp,
    // 是否移动中（来源：AgentMap 的玩家移动标志）；读不到报 null。
    bool? IsMoving = null,
    // 是否在读条。
    bool? IsCasting = null,
    // 正在咏唱的动作 id。
    uint? CastActionId = null,
    // 读条剩余毫秒。
    long? CastRemainingMs = null,
    // 是否死亡。
    bool? IsDead = null,
    // 是否进入战斗状态。
    bool? InCombat = null,
    // 当前选中目标的 ObjectId。
    ulong? CurrentTargetObjectId = null)
{
    // 角色（游戏 ClassJob.Role，见 <see cref="JobRole"/>）；null 表示未知。策略（谁优先）留在 ACR。
    public JobRole? Role { get; init; }
    // 碰撞箱半径（雅尔姆）。
    public float? HitboxRadiusYalms { get; init; }
    // 游戏当前连击；null 表示读不到，空快照表示当前没有连击。
    public ComboSnapshot? Combo { get; init; }
}

/// <summary>当前有效连击的前一段动作 id 与剩余毫秒；没有连击时两个值均为 0。</summary>
public readonly record struct ComboSnapshot(uint LastActionId, long RemainingMs);

/// <summary>当前目标（玩家的 Target）快照。</summary>
public readonly record struct CurrentTargetSnapshot(
    // 目标 ObjectId；null 表示当前无目标或目标不可读。
    ulong? ObjectId);

/// <summary>
/// 小队成员快照（不含玩家自己）。新增事实加在下面的体属性里（具名 <c>init</c>），不要动主构造器。
/// </summary>
public readonly record struct PartyMemberSnapshot(
    // 小队槽位，**从 1 数起（1..8）**；单人时以玩家自身作为 1 号成员兜底。见 ActionTarget.ForPartySlot。
    byte Slot,
    // 成员 ObjectId。
    ulong ObjectId,
    // 职业（ClassJob RowId，见 <see cref="JobId"/>）；null 表示未知。
    JobId? JobId,
    // 等级。
    byte? Level,
    // 当前 HP。
    uint? CurrentHp,
    // 最大 HP。
    uint? MaxHp,
    // 当前 MP。
    uint? CurrentMp,
    // 最大 MP。
    uint? MaxMp,
    // 是否死亡。
    bool? IsDead)
{
    // 角色（游戏 ClassJob.Role，见 <see cref="JobRole"/>）；null 表示未知。帧给数据，"谁优先"由 ACR 决定。
    public JobRole? Role { get; init; }
    // 位置（雅尔姆）。
    public Vector3? PositionYalms { get; init; }
    // 面向弧度（游戏约定：朝向 f 对应方向 (sin f, cos f)）。
    public float? FacingRadians { get; init; }
    // 碰撞箱半径（雅尔姆）。
    public float? HitboxRadiusYalms { get; init; }
    // 是否在读条。
    public bool? IsCasting { get; init; }
    // 正在咏唱的动作 id；没在读条报 null。
    public uint? CastActionId { get; init; }
    // 读条剩余毫秒；没在读条报 null（不是 0，那会被读成"读条刚好走到头"）。
    public long? CastRemainingMs { get; init; }
    // 是否可被选为目标。
    public bool? IsTargetable { get; init; }
}

/// <summary>实体（敌对/友好/任意可交互单位）在采样时刻的快照。</summary>
public readonly record struct EntitySnapshot(
    // 实体 ObjectId。
    ulong ObjectId,
    // 实体 DataId（敌人种类/家具种类等）。
    uint DataId,
    // 敌对分类。
    CombatEntityCategory Category,
    // 位置（雅尔姆）。
    Vector3? PositionYalms,
    // 碰撞箱半径（雅尔姆）。
    float? HitboxRadiusYalms,
    // 面向弧度（游戏约定：朝向 f 对应方向 (sin f, cos f)，可直接喂给 Geometry 的各形状判定）。
    float? FacingRadians,
    // 是否移动中。**当前来源不提供（游戏只给玩家级的移动标志），恒 null**，不要依赖它。
    bool? IsMoving,
    // 是否在读条。
    bool? IsCasting,
    // 正在咏唱的动作 id。
    uint? CastActionId,
    // 读条剩余毫秒。
    long? CastRemainingMs,
    // 是否可被选为目标。
    bool? IsTargetable,
    // 是否敌对。
    bool? IsHostile,
    // 是否死亡。
    bool? IsDead,
    // 是否进入战斗状态；角色读取游戏的 StatusFlags.InCombat，非角色或来源不提供时为 null。
    bool? InCombat,
    // 当前 HP。
    uint? CurrentHp,
    // 最大 HP。
    uint? MaxHp,
    // 当前 MP。
    uint? CurrentMp,
    // 最大 MP。
    uint? MaxMp,
    // 该实体当前选中的目标 ObjectId。
    ulong? CurrentTargetObjectId,
    // 是否是训练假人（NameId 541）；null 表示读不到。
    bool? IsDummy = null)
{
    // 是否按 Boss 处理（宿主按 NameId / BNpcBase.Rank / 血量量级判定）；null 表示读不到。
    public bool? IsBoss { get; init; }
    // 护盾百分比（0-100，0 表示当前没有护盾）；null 表示读不到（非角色对象没有这个字段）。
    public uint? ShieldPercent { get; init; }
    // 是否为玩家角色；来源未提供对象类型时为 null。
    public bool? IsPlayerCharacter { get; init; }
    // 战斗 NPC 的 BNpcName 行 ID；非战斗 NPC 或未采样时为 null。
    public uint? BattleNpcNameId { get; init; }
    // 客户端的团队成员标志。小队身份以小队快照为准。
    public bool IsAllianceMember { get; init; }
    // 玩家角色的职能。
    public JobRole? Role { get; init; }
    // 当前读条能否被打断；没有读条或来源未提供时为 null。
    public bool? IsCastInterruptible { get; init; }
    // 这次读条实际指向的实体 ObjectId；无目标或未知时为 null。
    public ulong? CastTargetObjectId { get; init; }
    // 该敌人所属的 FATE；0 表示不属于 FATE，null 表示没有采样。
    public ushort? FateId { get; init; }
    // 是否匹配游戏精英狩猎表的战斗 NPC；未采样时为 null。
    public bool? IsHuntMark { get; init; }
    // 战斗 NPC 的姓名板是否带挖宝头标；未采样时为 null。
    public bool? IsTreasureHuntEnemy { get; init; }
    // 目标持有的攻击标记编号（1～8）；无攻击标记或未采样时为 null。
    public byte? AttackMarkerNumber { get; init; }
    // 目标是否持有禁止 1 或禁止 2 标记；未采样时为 false。
    public bool HasIgnoreMarker { get; init; }
}

/// <summary>单个状态（Buff/Debuff）快照。</summary>
public readonly record struct StatusSnapshot(
    // 状态挂载者的 ObjectId。
    ulong TargetObjectId,
    // 状态 StatusId。
    uint StatusId,
    // 施放来源的 ObjectId；null 表示未知。
    ulong? SourceObjectId,
    // 剩余持续毫秒。
    long? RemainingMs,
    // 层数。
    byte? Stacks)
{
    // 该状态是否可被驱散（游戏 Status 表的 CanDispel）；null 表示读不到。
    public bool? CanDispel { get; init; }
}
