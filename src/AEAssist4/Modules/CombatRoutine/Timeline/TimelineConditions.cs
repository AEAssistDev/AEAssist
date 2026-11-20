using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 时间轴条件的封闭 AST。全部是纯值：没有脚本、没有回调、没有服务定位符、没有实时查询，
// 条件只读当前 CombatFrame。求值见 TimelineConditionEvaluator。

/// <summary>时间轴可采样的基础事实种类。值取自帧头与玩家快照。</summary>
public enum TimelineFactKind : byte
{
    /// <summary>采样时刻（单调毫秒）。</summary>
    SampledAtMs,
    /// <summary>区域 id。</summary>
    TerritoryId,
    /// <summary>运行时会话 id。</summary>
    RuntimeSessionId,
    /// <summary>玩家当前 HP。</summary>
    PlayerCurrentHp,
    /// <summary>玩家最大 HP。</summary>
    PlayerMaxHp
}

/// <summary>动作相关事实。</summary>
public enum TimelineActionFact : byte
{
    /// <summary>是否可用。</summary>
    Available,
    /// <summary>是否解锁。</summary>
    Unlocked,
    /// <summary>当前是否可使用。</summary>
    Usable,
    /// <summary>冷却剩余毫秒。</summary>
    CooldownRemainingMs,
    /// <summary>充能层数。</summary>
    Charges,
    /// <summary>替换解析后的动作 id。</summary>
    ResolvedId
}

/// <summary>诗人量表事实。</summary>
public enum TimelineBardGaugeFact : byte
{
    /// <summary>当前歌。</summary>
    ActiveSong,
    /// <summary>歌曲剩余毫秒。</summary>
    SongRemainingMs,
    /// <summary>诗心层数。</summary>
    Repertoire,
    /// <summary>魂之声。</summary>
    SoulVoice,
    /// <summary>尾声计数。</summary>
    CodaCount
}

/// <summary>遭遇相关事实。</summary>
public enum TimelineEncounterFact : byte
{
    /// <summary>是否战斗。</summary>
    InCombat,
    /// <summary>战斗已持续毫秒。</summary>
    CombatElapsedMs,
    /// <summary>倒计时剩余毫秒。</summary>
    CountdownRemainingMs,
    /// <summary>区域 id。</summary>
    TerritoryId,
    /// <summary>副本内容 id。</summary>
    ContentId,
    /// <summary>是否 PvP。</summary>
    IsPvp,
    /// <summary>是否高难。</summary>
    IsHighEndDuty,
    /// <summary>是否等级同步。</summary>
    IsLevelSynced
}

/// <summary>目标相关事实。</summary>
public enum TimelineTargetFact : byte
{
    /// <summary>当前目标是否存在。</summary>
    CurrentTargetExists,
    /// <summary>指定实体是否存在。</summary>
    EntityExists,
    /// <summary>敌对数量。</summary>
    HostileCount,
    /// <summary>小队成员数量。</summary>
    PartyCount
}

/// <summary>时间轴条件的封闭 AST 基类。</summary>
public abstract record TimelineCondition
{
    private protected TimelineCondition() { }
}

/// <summary>常量真值条件。</summary>
public sealed record TimelineConstantCondition(
    // 常量真值。
    TimelineTruth Value) : TimelineCondition;

/// <summary>逻辑非条件。未知取反仍是未知。</summary>
public sealed record TimelineNotCondition(
    // 被取反的条件。
    TimelineCondition Operand) : TimelineCondition;

/// <summary>逻辑与条件（全部为真才为真）。用数组而不是 IReadOnlyList，避免接口枚举器装箱。</summary>
public sealed record TimelineAllCondition(
    // 子条件数组（不能为空）。
    TimelineCondition[] Operands) : TimelineCondition;

/// <summary>逻辑或条件（任一为真即为真）。用数组而不是 IReadOnlyList，避免接口枚举器装箱。</summary>
public sealed record TimelineAnyCondition(
    // 子条件数组（不能为空）。
    TimelineCondition[] Operands) : TimelineCondition;

/// <summary>基础事实比较条件。</summary>
public sealed record TimelineCompareCondition(
    // 采样的事实种类。
    TimelineFactKind Fact,
    // 比较运算符。
    TimelineCompareOperator Operator,
    // 比较目标值。
    long Value) : TimelineCondition;

/// <summary>战斗事件条件：当前帧的事件批里有没有匹配的单条事件。</summary>
public sealed record TimelineEventCondition(
    // 事件种类（对 CombatEventKind 的原始值，见 Events.cs）。
    byte EventKind,
    // 过滤：动作 id。
    uint? DataId = null,
    // 过滤：主体对象 id。
    ulong? ObjectId = null,
    // 过滤：目标对象 id。
    ulong? TargetObjectId = null,
    // 过滤：是否被拒绝。
    bool? Rejected = null) : TimelineCondition;

/// <summary>动作状态事实条件。</summary>
public sealed record TimelineActionCondition(
    // 动作目录键。
    ActionCatalogKey ActionKey,
    // 采样的事实。
    TimelineActionFact Fact,
    // 比较运算符。
    TimelineCompareOperator Operator,
    // 比较目标值。
    long Value) : TimelineCondition;

/// <summary>诗人量表事实条件。量谱载荷缺失时整条判断是 Unknown。</summary>
public sealed record TimelineBardGaugeCondition(
    // 采样的事实。
    TimelineBardGaugeFact Fact,
    // 比较运算符。
    TimelineCompareOperator Operator,
    // 比较目标值。
    long Value) : TimelineCondition;

/// <summary>职业量谱事实条件。`Field` 是不透明字段名，由当前量谱种类对应的职业包解释；载荷缺失或无对应包时是 Unknown。</summary>
public sealed record TimelineJobGaugeCondition(
    // 包装与量谱世界约定的字段名（与 `IJobWorld.TryReadGaugeField` 口径一致）。
    string Field,
    // 比较运算符。
    TimelineCompareOperator Operator,
    // 比较目标值。
    long Value) : TimelineCondition;

/// <summary>状态存在与剩余时间条件。</summary>
public sealed record TimelineSourceStatusCondition(
    // 状态 id。
    uint StatusId,
    // 状态所属对象 id。
    ulong TargetObjectId,
    // 施加者对象 id；null 表示任意来源。
    ulong? SourceObjectId,
    // 最低剩余毫秒；null 表示不筛。
    long? MinimumRemainingMs = null) : TimelineCondition;

/// <summary>遭遇事实条件。</summary>
public sealed record TimelineEncounterCondition(
    // 采样的事实。
    TimelineEncounterFact Fact,
    // 比较运算符。
    TimelineCompareOperator Operator,
    // 比较目标值。
    long Value) : TimelineCondition;

/// <summary>时间轴变量条件：拿本场 run 的变量值与给定值比较。变量没声明过时是 Unknown。</summary>
public sealed record TimelineVariableCondition(
    // 变量名（必须在同一份发布里声明过）。
    string Name,
    // 比较运算符。
    TimelineCompareOperator Operator,
    // 比较目标值；种类要与变量声明的 kind 一致，否则判为 Unknown。
    TimelineValue Value) : TimelineCondition;

/// <summary>ACR 命名事实条件：拿 rotation 用 <c>Rotation.Facts</c> 声明、每帧写入的事实值与给定值比较。没写过时是 Unknown。</summary>
public sealed record TimelineFactCondition(
    // 事实名（必须是当前 rotation 声明过的）。
    string Name,
    // 比较运算符。
    TimelineCompareOperator Operator,
    // 比较目标值；种类要与声明的 kind 一致，否则判为 Unknown。
    TimelineValue Value) : TimelineCondition;

/// <summary>目标事实条件。</summary>
public sealed record TimelineTargetCondition(
    // 采样的事实。
    TimelineTargetFact Fact,
    // 比较运算符。
    TimelineCompareOperator Operator,
    // 比较目标值。
    long Value,
    // 指定实体对象 id（EntityExists 用）。
    ulong ObjectId = 0) : TimelineCondition;
