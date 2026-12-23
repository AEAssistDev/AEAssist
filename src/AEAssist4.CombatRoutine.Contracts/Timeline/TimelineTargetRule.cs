namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>时间轴目标选择规则的条件种类。</summary>
public enum TargetRuleConditionKind : byte
{
    All = 0,
    Any = 1,
    Not = 2,
    DataId = 3,
    BnpcNameId = 4,
    InEnemyList = 5,
    IsBoss = 6,
    IsDummy = 7,
    IsHostile = 8,
    InCombat = 9,
    HpPercent = 10,
    CurrentHp = 11,
    MaxHp = 12,
    Distance = 13,
    Status = 14,
    Marker = 15,
    Casting = 16,
    TargetingParty = 17,
    FateId = 18,
}

/// <summary>状态条件查询目标：当前目标实体或本地玩家。</summary>
public enum TargetRuleStatusScope : byte
{
    Target = 0,
    Player = 1,
}

/// <summary>一个时间轴目标选择条件节点：叶子条件或 all/any/not 组合。</summary>
public sealed class TargetRuleCondition
{
    /// <summary>构造一个条件节点。</summary>
    public TargetRuleCondition(TargetRuleConditionKind kind) => Kind = kind;

    /// <summary>条件种类。</summary>
    public TargetRuleConditionKind Kind { get; }

    /// <summary>all/any/not 的子条件；not 恰好一个子条件。</summary>
    public IReadOnlyList<TargetRuleCondition> Children { get; init; } = [];

    /// <summary>dataId/bnpcNameId 的匹配集合。</summary>
    public IReadOnlyList<uint> Ids { get; init; } = [];

    /// <summary>status/casting/fateId 的单个数值参数。</summary>
    public uint? Value { get; init; }

    /// <summary>数值下限（hpPercent/currentHp/maxHp/distance）。</summary>
    public double? Gte { get; init; }

    /// <summary>数值上限（hpPercent/currentHp/maxHp/distance）。</summary>
    public double? Lte { get; init; }

    /// <summary>状态最小层数。</summary>
    public int? MinStacks { get; init; }

    /// <summary>状态最大层数。</summary>
    public int? MaxStacks { get; init; }

    /// <summary>状态或读条的最小剩余毫秒数。</summary>
    public int? MinRemainingMs { get; init; }

    /// <summary>布尔参数（marker ignore 或 casting interruptible）。</summary>
    public bool? Flag { get; init; }

    /// <summary>攻击标记编号 1..8。</summary>
    public int? AttackMarker { get; init; }

    /// <summary>状态条件的查询对象。</summary>
    public TargetRuleStatusScope StatusScope { get; init; }
}

/// <summary>
/// 时间轴上一条独立的选敌规则：满足条件时累加权重或排除候选。
/// 规则只影响排序与排除，不得绕过死亡、不可选中、视线与射程等硬门槛。
/// </summary>
public sealed class TimelineTargetRule
{
    /// <summary>权重下限。</summary>
    public const int MinWeight = -10000;

    /// <summary>权重上限。</summary>
    public const int MaxWeight = 10000;

    /// <summary>单张时间轴允许的最大规则数。</summary>
    public const int MaxRules = 32;

    /// <summary>单条规则允许的最大叶子条件数。</summary>
    public const int MaxLeafConditions = 8;

    /// <summary>条件组合允许的最大嵌套深度。</summary>
    public const int MaxConditionDepth = 3;

    /// <summary>单条规则允许的最大阶段数。</summary>
    public const int MaxPhaseIds = 16;

    /// <summary>构造一条选敌规则。</summary>
    public TimelineTargetRule(
        string id,
        int weight,
        bool exclude = false,
        IReadOnlyList<string>? phases = null,
        long? windowStartMs = null,
        long? windowEndMs = null,
        long driftMs = 0,
        TargetRuleCondition? when = null)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Rule id must be a non-empty string.", nameof(id));
        if (weight is < MinWeight or > MaxWeight)
            throw new ArgumentOutOfRangeException(nameof(weight), weight, $"Weight must be in [{MinWeight}, {MaxWeight}].");
        if (windowStartMs is null != windowEndMs is null)
            throw new ArgumentException("Window start and end must be provided together.", nameof(windowStartMs));
        if (windowStartMs is < 0)
            throw new ArgumentOutOfRangeException(nameof(windowStartMs), windowStartMs, "Window start cannot be negative.");
        if (windowStartMs is { } start && windowEndMs is { } end && end <= start)
            throw new ArgumentOutOfRangeException(nameof(windowEndMs), windowEndMs, "Window end must be later than start.");
        if (driftMs < 0)
            throw new ArgumentOutOfRangeException(nameof(driftMs), driftMs, "Drift cannot be negative.");

        Id = id;
        Weight = weight;
        Exclude = exclude;
        Phases = (phases ?? []).ToArray();
        WindowStartMs = windowStartMs;
        WindowEndMs = windowEndMs;
        DriftMs = driftMs;
        When = when;
    }

    /// <summary>时间轴内唯一的规则 id。</summary>
    public string Id { get; }

    /// <summary>满足条件时累加到 dutyPriority 的整数权重。</summary>
    public int Weight { get; }

    /// <summary>命中时排除候选，优先级高于所有正权重。</summary>
    public bool Exclude { get; }

    /// <summary>可选阶段白名单；空表示不限制阶段。</summary>
    public IReadOnlyList<string> Phases { get; }

    /// <summary>可选战斗时间窗起点（含）；与 WindowEndMs 同时为空表示不限制时间。</summary>
    public long? WindowStartMs { get; }

    /// <summary>可选战斗时间窗终点（不含）。</summary>
    public long? WindowEndMs { get; }

    /// <summary>时间窗两侧的漂移容差毫秒。</summary>
    public long DriftMs { get; }

    /// <summary>条件树；null 表示恒真。</summary>
    public TargetRuleCondition? When { get; }

    /// <summary>按当前阶段与战斗耗时判断规则是否激活。</summary>
    public bool IsActive(string? phaseId, long? combatElapsedMs)
    {
        if (Phases.Count > 0)
        {
            if (string.IsNullOrEmpty(phaseId))
                return false;
            var phaseMatched = false;
            for (var index = 0; index < Phases.Count; index++)
            {
                if (string.Equals(Phases[index], phaseId, StringComparison.Ordinal))
                {
                    phaseMatched = true;
                    break;
                }
            }
            if (!phaseMatched)
                return false;
        }

        if (WindowStartMs is { } start && WindowEndMs is { } end)
        {
            if (combatElapsedMs is not { } now)
                return false;
            if (now < start - DriftMs || now >= end + DriftMs)
                return false;
        }

        return true;
    }
}
