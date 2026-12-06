namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 宿主每帧发布的不可变数据面。宿主只在采样连贯时发布（玩家缺失/拷贝失败/容量溢出/generation 变了时整帧跳过、本帧不回调），
/// 因此帧上没有"分区可用性"：集合为空即确实为空，单值事实的未知用字段级可空表示。
/// 唯一的例外是敌对列表（<see cref="EnemyList"/>）：来源**不支持**报这张表时它报 <see cref="Availability.Unavailable"/>，
/// 因为"读不到列表"与"列表里没有敌人"是两件不同的事，混成空集合会让整条战斗链静默停手。
/// 所有集合仅在直接接收该值的 callback 返回前有效，不要跨 callback 保存其中的 ReadOnlyMemory/值。
/// </summary>
public readonly record struct CombatFrame(
    // 帧头（采样时刻/会话/generation）。
    CombatFrameHeader Header,
    // 本地玩家快照；未登录时整帧不会发布。
    PlayerSnapshot Player,
    // 当前目标快照；ObjectId 为 null 表示当前无目标。
    CurrentTargetSnapshot CurrentTarget,
    // 小队成员表（含单人 fallback 的玩家自身）；仅在当前 callback 内有效。
    ReadOnlyMemory<PartyMemberSnapshot> Party,
    // 实体表；仅在当前 callback 内有效。
    ReadOnlyMemory<EntitySnapshot> Entities,
    // 状态表；仅在当前 callback 内有效。
    ReadOnlyMemory<StatusSnapshot> Statuses,
    // 职业量谱载荷；null 表示当前职业量谱不可读或不受支持。
    JobGaugePayload? JobGauge,
    // 动作状态表（每条目自带 Availability）；仅在当前 callback 内有效。
    ReadOnlyMemory<ActionStateSnapshot> ActionStates,
    // 遭遇状态；逐事实可空。
    EncounterSnapshot Encounter,
    // GCD/插槽执行窗口（宿主在本帧提交判定时计算）。
    ExecutionWindow ExecutionWindow,
    // 事件批（窗口 + Loss + 事件缓冲）。
    CombatEventBatch Events,
    // 执行历史（scheduler 记录的提交/确认状态机）。
    ExecutionHistory ExecutionHistory,
    // 优先级请求历史（scheduler 记录）。
    PriorityRequestHistory PriorityRequestHistory,
    // 目标记忆（敌对/小队/友好三类最近一次用户选中）。
    TargetMemorySnapshot TargetMemory,
    // 动作状态索引（宿主在装载 catalog 时建一次）。默认值表示这一帧没有索引，查询方回退线扫。
    ActionStateIndex ActionIndex = default,
    // 状态索引（宿主每帧重建）。默认值表示这一帧没有索引，查询方回退线扫。
    StatusIndex StatusIndex = default) : ICombatFrame
{
    // 敌对列表（游戏"敌人列表"）。默认值 = 来源没报这张表，列表相关的规则不生效。
    // 新增事实只能加在这里（具名 init），不许往主构造器追加位置参数——那会改掉构造函数与 Deconstruct 签名，
    // 让按旧契约编译的 ACR 在加载期炸掉。
    public EnemyListSnapshot EnemyList { get; init; } = default;

    // 刚被游戏以视线阻挡（562）拒绝过的目标；由宿主写，过期后自然失效。
    public ReadOnlyMemory<BlockedTarget> BlockedTargets { get; init; }

    // 当前 ACR 的AoE建议，绑定技能键和实际主目标。
    public AoeTargetingDecision AoeTargeting { get; init; }

    // 由宿主发布的全局自动减伤设置。
    public bool AutoMitigationEnabled { get; init; }
    /// <summary>框架当前禁止 ACR 开启爆发或使用爆发药。</summary>
    public bool BurstDisabled { get; init; }
    /// <summary>框架当前禁止有范围伤害的动作和AoE目标推荐。</summary>
    public bool AoeDisabled { get; init; }

    /// <summary>实体索引（宿主每帧原址重建）。默认值表示这一帧没有索引，查询方回退线扫。</summary>
    public EntityIndex EntityIndex { get; init; }
}
