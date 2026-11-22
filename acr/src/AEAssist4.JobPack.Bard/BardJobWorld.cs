using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Bard;

// 诗人的世界侧数据：动作表、药水、时间口径、量谱规则与增伤/概率/威力缩放表。
// 世界只读这些数据，不认职业；这里的表都来自本包的 `BardActionTable`。
public sealed class BardJobWorld : IJobWorld
{
    /// <summary>动作表。</summary>
    public IReadOnlyList<SimulatedActionSpec> Actions => BardActionTable.Actions;

    /// <summary>按动画锁档位取动作表：`Default` 与 <see cref="Actions"/> 是同一份表。</summary>
    public static IReadOnlyList<SimulatedActionSpec> ActionsForLockProfile(BardLockProfileKind profile) =>
        BardLockProfile.Apply(BardActionTable.Actions, profile);

    /// <summary>药水（道具）规格。</summary>
    public SimulatedActionSpec? Potion => BardActionTable.BardPotion;

    /// <summary>时间口径：诗人各项都是职业中立默认值。</summary>
    public JobWorldTiming Timing { get; } = new();

    /// <summary>量谱累积规则。</summary>
    public IReadOnlyList<SimulatedGaugeRule> GaugeRules => BardActionTable.BardGaugeRules;

    /// <summary>定时/常驻增伤表。</summary>
    public IReadOnlyList<SimulatedDamageModifier> DamageModifiers => BardActionTable.BardDamageModifiers;

    /// <summary>暴击/直击率修正。</summary>
    public IReadOnlyList<SimulatedRateModifier> RateModifiers => BardActionTable.BardRateModifiers;

    /// <summary>按条件分档的威力表。</summary>
    public IReadOnlyList<SimulatedPotencyScaling> PotencyScalings => BardActionTable.BardPotencyScalings;

    /// <summary>按量谱字段线性增长的威力表。</summary>
    public IReadOnlyList<SimulatedLinearPotencyScaling> LinearPotencyScalings => BardActionTable.BardLinearPotencyScalings;

    /// <summary>按条件分档的命中段数表。</summary>
    public IReadOnlyList<SimulatedHitScaling> HitScalings => BardActionTable.BardHitScalings;

    /// <summary>为每个世界实例新建一份可变的诗人量谱模型。</summary>
    public JobGaugeModel CreateGaugeModel() => BardGaugeModel.CreateDefault();

    /// <summary>从一份诗人载荷里读字段；载荷不是诗人量谱时读不到。</summary>
    public bool TryReadGaugeField(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value)
    {
        if (gauge.Kind != JobGaugeKind.Bard)
        {
            value = 0;
            return false;
        }

        return BardGaugeModel.TryReadFieldOf(gauge.Bard, field, out value);
    }

    /// <summary>这个等级下可用的诗人动作表：等级不够的行不在里面。</summary>
    public IReadOnlyList<SimulatedActionSpec> ActionsForLevel(byte level) =>
        [.. BardActionTable.BardDefaults.Where(action => action.Level <= level)];

    /// <summary>按 catalog key 取动作 id；不在表里返回 false。</summary>
    public bool TryGetActionId(string catalogKey, out uint? actionId) =>
        BardActionTable.TryGetActionId(catalogKey, out actionId);
}
