namespace AEAssist4.Config;

// 自动选敌的自定义条件规则：每条规则独立判断一个条件，命中后累加权重或排除候选。
public enum TargetSelectorRuleCondition
{
    DataId = 0,
    BnpcNameId = 1,
    InEnemyList = 2,
    IsBoss = 3,
    IsDummy = 4,
    IsHostile = 5,
    InCombat = 6,
    TargetingParty = 7,
    HpPercent = 8,
    Distance = 9,
    Status = 10,
    Marker = 11,
    FateId = 12,
}

// 单条自动选敌条件规则；字段同时作为配置持久化形状。
public sealed class TargetSelectorRule
{
    public const int MinWeight = -10000;
    public const int MaxWeight = 10000;
    public const int MaxRules = 32;

    // 是否启用该规则。
    public bool Enabled { get; set; } = true;

    // 条件种类。
    public TargetSelectorRuleCondition Condition { get; set; } = TargetSelectorRuleCondition.InEnemyList;

    // 是否对条件结果取反。
    public bool Invert { get; set; }

    // 条件命中时累加到 dutyPriority 的权重。
    public int Weight { get; set; }

    // 条件命中时排除候选，优先于所有正权重。
    public bool Exclude { get; set; }

    // DataId / BnpcNameId 条件的匹配集合。
    public List<uint> Ids { get; set; } = [];

    // Status 的状态 ID 或 FateId 的 FATE ID。
    public uint Value { get; set; }

    // HpPercent 条件的生命比例下限 / 上限（0..100）。
    public int MinPercent { get; set; }

    public int MaxPercent { get; set; } = 100;

    // Distance 条件的命中圈间距下限 / 上限（雅尔姆）。
    public float MinDistance { get; set; }

    public float MaxDistance { get; set; } = 30f;

    // Status 条件的最少 / 最多层数（MaxStacks 为 0 表示不限制上限）。
    public int MinStacks { get; set; }

    public int MaxStacks { get; set; }

    // Status 条件的最短剩余毫秒数（0 表示不限制）。
    public int MinRemainingMs { get; set; }

    // Marker 条件的攻击标记编号（1..8；0 表示不按攻击标记匹配）。
    public int AttackMarker { get; set; }

    // Marker 条件是否匹配禁止标记。
    public bool MarkerIgnore { get; set; }

    // Status 条件是否查询本地玩家，而不是当前候选目标。
    public bool OnPlayer { get; set; }

    // 规范化反序列化后的字段，防止 JSON 显式写入 null 或越界值。
    public void Normalize()
    {
        Ids ??= [];
        if (!Enum.IsDefined(Condition))
            Condition = TargetSelectorRuleCondition.InEnemyList;
        Weight = Math.Clamp(Weight, MinWeight, MaxWeight);
        MinPercent = Math.Clamp(MinPercent, 0, 100);
        MaxPercent = Math.Clamp(MaxPercent, 0, 100);
        MinDistance = float.IsFinite(MinDistance) ? Math.Clamp(MinDistance, 0f, 100f) : 0f;
        MaxDistance = float.IsFinite(MaxDistance) ? Math.Clamp(MaxDistance, 0f, 100f) : 0f;
        MinStacks = Math.Clamp(MinStacks, 0, 255);
        MaxStacks = Math.Clamp(MaxStacks, 0, 255);
        MinRemainingMs = Math.Clamp(MinRemainingMs, 0, 600_000);
        AttackMarker = Math.Clamp(AttackMarker, 0, 8);
        if (MinPercent > MaxPercent)
            (MinPercent, MaxPercent) = (MaxPercent, MinPercent);
        if (MinDistance > MaxDistance)
            (MinDistance, MaxDistance) = (MaxDistance, MinDistance);
    }
}

// 自定义条件种类的界面本地化键映射。
internal static class TargetSelectorRuleConditionExtensions
{
    internal static string ToLocalizationKey(this TargetSelectorRuleCondition condition) => condition switch
    {
        TargetSelectorRuleCondition.DataId => "target_selector.rule_condition.data_id",
        TargetSelectorRuleCondition.BnpcNameId => "target_selector.rule_condition.bnpc_name_id",
        TargetSelectorRuleCondition.InEnemyList => "target_selector.rule_condition.in_enemy_list",
        TargetSelectorRuleCondition.IsBoss => "target_selector.rule_condition.is_boss",
        TargetSelectorRuleCondition.IsDummy => "target_selector.rule_condition.is_dummy",
        TargetSelectorRuleCondition.IsHostile => "target_selector.rule_condition.is_hostile",
        TargetSelectorRuleCondition.InCombat => "target_selector.rule_condition.in_combat",
        TargetSelectorRuleCondition.TargetingParty => "target_selector.rule_condition.targeting_party",
        TargetSelectorRuleCondition.HpPercent => "target_selector.rule_condition.hp_percent",
        TargetSelectorRuleCondition.Distance => "target_selector.rule_condition.distance",
        TargetSelectorRuleCondition.Status => "target_selector.rule_condition.status",
        TargetSelectorRuleCondition.Marker => "target_selector.rule_condition.marker",
        TargetSelectorRuleCondition.FateId => "target_selector.rule_condition.fate_id",
        _ => "target_selector.rule_condition.in_enemy_list",
    };
}
