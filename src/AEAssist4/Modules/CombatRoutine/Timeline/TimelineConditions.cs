using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 时间轴条件的封闭 AST（纯值，仅读当前 CombatFrame 与阶段状态；求值见 TimelineConditionEvaluator）。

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

/// <summary>阶段状态机相关事实。</summary>
public enum TimelinePhaseFact : byte
{
    /// <summary>当前阶段 ID（字符串相等/不等比较）。</summary>
    PhaseId,
    /// <summary>当前阶段已流逝毫秒。</summary>
    PhaseElapsedMs
}

/// <summary>实体查询事实种类。</summary>
public enum TimelineEntityFact : byte
{
    /// <summary>匹配实体是否存在（1/0）。</summary>
    Exists,
    /// <summary>血量百分比（0..100）。</summary>
    HpPercent,
    /// <summary>血量千分比（0..1000）。</summary>
    HpPermille,
    /// <summary>是否可选中（1/0）。</summary>
    IsTargetable,
    /// <summary>是否正在读条（1/0）。</summary>
    IsCasting,
    /// <summary>正在读条的技能 ID。</summary>
    CastActionId,
    /// <summary>读条剩余毫秒。</summary>
    CastRemainingMs,
    /// <summary>匹配的实体数量。</summary>
    Count,
    /// <summary>至少一个匹配实体明确可选中；未观测到实体或仅有未知与否定时不推定可用。</summary>
    AnyTargetable
}

/// <summary>状态条件的目标解析范围。</summary>
public enum TimelineStatusTargetScope : byte
{
    /// <summary>显式 ObjectId（或配合 TargetDataId 按 DataId 解析）。</summary>
    ExplicitObjectId = 0,
    /// <summary>本地玩家自身。</summary>
    Player = 1,
    /// <summary>当前目标。</summary>
    CurrentTarget = 2,
    /// <summary>场上 Boss 单位。</summary>
    Boss = 3,
    /// <summary>任意小队成员（含玩家自身）。</summary>
    AnyParty = 4
}

/// <summary>时间轴条件的封闭 AST 基类。</summary>
public abstract record TimelineCondition
{
    private protected TimelineCondition() { }
}

/// <summary>常量真值条件。</summary>
public sealed record TimelineConstantCondition(TimelineTruth Value) : TimelineCondition;

/// <summary>逻辑非条件；未知取反仍为未知。</summary>
public sealed record TimelineNotCondition(TimelineCondition Operand) : TimelineCondition;

/// <summary>逻辑与条件（数组存储，避免接口枚举器装箱）。</summary>
public sealed record TimelineAllCondition(TimelineCondition[] Operands) : TimelineCondition;

/// <summary>逻辑或条件（数组存储，避免接口枚举器装箱）。</summary>
public sealed record TimelineAnyCondition(TimelineCondition[] Operands) : TimelineCondition;

/// <summary>基础事实比较条件。</summary>
public sealed record TimelineCompareCondition(TimelineFactKind Fact, TimelineCompareOperator Operator, long Value) : TimelineCondition;

/// <summary>战斗事件条件：匹配当前帧事件批（EventKind 对应 CombatEventKind 原始值）。</summary>
public sealed record TimelineEventCondition(
    byte EventKind,
    uint? DataId = null,
    ulong? ObjectId = null,
    ulong? TargetObjectId = null,
    bool? Rejected = null,
    uint? ActorDataId = null) : TimelineCondition;

/// <summary>动作状态事实条件。</summary>
public sealed record TimelineActionCondition(ActionCatalogKey ActionKey, TimelineActionFact Fact, TimelineCompareOperator Operator, long Value) : TimelineCondition;

/// <summary>职业量谱事实条件；Field 由当前量谱种类对应职业定义的 IJobWorld.TryReadGaugeField 口径解释，缺失时返回 Unknown。</summary>
public sealed record TimelineJobGaugeCondition(string Field, TimelineCompareOperator Operator, long Value) : TimelineCondition;

/// <summary>状态存在与剩余时间条件（支持按 ObjectId、TargetScope 或 TargetDataId 解析目标）。</summary>
public sealed record TimelineSourceStatusCondition(
    uint StatusId,
    ulong TargetObjectId,
    ulong? SourceObjectId = null,
    long? MinimumRemainingMs = null,
    TimelineStatusTargetScope TargetScope = TimelineStatusTargetScope.ExplicitObjectId,
    uint? TargetDataId = null) : TimelineCondition;

/// <summary>遭遇事实条件。</summary>
public sealed record TimelineEncounterCondition(TimelineEncounterFact Fact, TimelineCompareOperator Operator, long Value) : TimelineCondition;

/// <summary>时间轴变量条件；未声明或种类不匹配时返回 Unknown。</summary>
public sealed record TimelineVariableCondition(string Name, TimelineCompareOperator Operator, TimelineValue Value) : TimelineCondition;

/// <summary>ACR 命名事实条件；未写入或种类不匹配时返回 Unknown。</summary>
public sealed record TimelineFactCondition(string Name, TimelineCompareOperator Operator, TimelineValue Value) : TimelineCondition;

/// <summary>目标事实条件。</summary>
public sealed record TimelineTargetCondition(TimelineTargetFact Fact, TimelineCompareOperator Operator, long Value, ulong ObjectId = 0) : TimelineCondition;

/// <summary>阶段状态机条件：比较当前阶段 ID 或阶段内流逝毫秒。</summary>
public sealed record TimelinePhaseCondition(TimelinePhaseFact Fact, TimelineCompareOperator Operator, long Value = 0, string? PhaseId = null) : TimelineCondition;

/// <summary>实体条件：按 DataId / BNpcNameId / Boss 标志筛选帧内实体并比较其状态。</summary>
public sealed record TimelineEntityCondition(
    TimelineEntityFact Fact,
    TimelineCompareOperator Operator,
    long Value,
    uint? DataId = null,
    uint? BnpcNameId = null,
    bool BossOnly = false) : TimelineCondition;

/// <summary>受控 C# 脚本命名条件：委派给当前已加载脚本的 <see cref="ITimelineScript.EvaluateCondition"/>。</summary>
public sealed record TimelineScriptCondition(string Entry) : TimelineCondition;
