using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Machinist;

// 机工的世界侧数据：动作表、药水与时间口径。模拟世界侧目前只有动作表与量谱模型，
// 增伤/概率/威力缩放表都是空表；有数据时在这里补。
public sealed class MachinistJobWorld : IJobWorld
{
    /// <summary>动作表。</summary>
    public IReadOnlyList<SimulatedActionSpec> Actions => MachinistActionTable.Actions;

    /// <summary>机工没有建模药水。</summary>
    public SimulatedActionSpec? Potion => MachinistActionTable.Potion;

    /// <summary>时间口径：机工各项都是职业中立默认值。</summary>
    public JobWorldTiming Timing { get; } = new();

    /// <summary>量谱累积规则。</summary>
    public IReadOnlyList<SimulatedGaugeRule> GaugeRules => [];

    /// <summary>定时/常驻增伤表。</summary>
    public IReadOnlyList<SimulatedDamageModifier> DamageModifiers => [];

    /// <summary>暴击/直击率修正。</summary>
    public IReadOnlyList<SimulatedRateModifier> RateModifiers => [];

    /// <summary>按条件分档的威力表。</summary>
    public IReadOnlyList<SimulatedPotencyScaling> PotencyScalings => [];

    /// <summary>按量谱字段线性增长的威力表。</summary>
    public IReadOnlyList<SimulatedLinearPotencyScaling> LinearPotencyScalings => [];

    /// <summary>按条件分档的命中段数表。</summary>
    public IReadOnlyList<SimulatedHitScaling> HitScalings => [];

    /// <summary>为每个世界实例新建一份可变的机工量谱模型。</summary>
    public JobGaugeModel CreateGaugeModel() => new MachinistGaugeModel();

    /// <summary>从一份机工载荷里读字段；载荷不是机工量谱时读不到。</summary>
    public bool TryReadGaugeField(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value)
    {
        if (gauge.Kind != JobGaugeKind.Machinist)
        {
            value = 0;
            return false;
        }

        return MachinistGaugeModel.TryReadFieldOf(gauge.Machinist, field, out value);
    }

    /// <summary>这个等级下可用的机工动作表（按等级口径配置各行的数值与解锁）。</summary>
    public IReadOnlyList<SimulatedActionSpec> ActionsForLevel(byte level) =>
        MachinistActionSpecs.ForLevel(level);

    /// <summary>按 catalog key 取动作 id；机工还没有 key 表，一律返回 false。</summary>
    public bool TryGetActionId(string catalogKey, out uint? actionId)
    {
        actionId = null;
        return false;
    }
}
