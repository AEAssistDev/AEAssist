using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs;

/// <summary>职业在模拟世界中的纯数据契约，向世界提供动作表、时间口径、量谱模型与各类数值规则。</summary>
public interface IJobWorld
{
    /// <summary>动作表。世界按 <see cref="SimulatedActionSpec.ActionId"/> 查行。</summary>
    IReadOnlyList<SimulatedActionSpec> Actions { get; }

    /// <summary>药水（道具）规格；没有建模药水的职业为 null。</summary>
    SimulatedActionSpec? Potion { get; }

    /// <summary>这个职业的时间口径（GCD 复唱、DoT 跳动间隔等）。</summary>
    JobWorldTiming Timing { get; }

    /// <summary>量谱累积规则（例如诗人歌剩余时间到 0 时清掉活动歌）。</summary>
    IReadOnlyList<SimulatedGaugeRule> GaugeRules { get; }

    /// <summary>按状态 id 查的定时/常驻增伤。</summary>
    IReadOnlyList<SimulatedDamageModifier> DamageModifiers { get; }

    /// <summary>暴击/直击率的修正。</summary>
    IReadOnlyList<SimulatedRateModifier> RateModifiers { get; }

    /// <summary>按条件分档的威力表。</summary>
    IReadOnlyList<SimulatedPotencyScaling> PotencyScalings { get; }

    /// <summary>按量谱字段线性增长的威力表。</summary>
    IReadOnlyList<SimulatedLinearPotencyScaling> LinearPotencyScalings { get; }

    /// <summary>按条件分档的命中段数表。</summary>
    IReadOnlyList<SimulatedHitScaling> HitScalings { get; }

    /// <summary>为这个职业新建一份可变的量谱模型（每个世界实例各持一份）。</summary>
    JobGaugeModel CreateGaugeModel();

    /// <summary>
    /// 从一份指定的量谱载荷里读一个字段。只读载荷本身、不碰模型实例：并行的世界只该读自己那份载荷。
    /// 载荷不属于这个职业、或字段不在它的槽位里时返回 false（条件是"不满足"，不是"等于 0"）。
    /// </summary>
    bool TryReadGaugeField(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value);

    /// <summary>这个等级下可用的动作表（等级不够的行不在里面）。</summary>
    IReadOnlyList<SimulatedActionSpec> ActionsForLevel(byte level);

    /// <summary>按 catalog key 取动作 id；该 key 不在这个包的动作表里时返回 false。</summary>
    bool TryGetActionId(string catalogKey, out uint? actionId);

    /// <summary>职业定义可选的模拟扩展钩子；无自定义模拟逻辑时为 null。</summary>
    IJobSimulationHooks? SimulationHooks => null;

    /// <summary>职业定义自管量谱字段元数据；默认空表。</summary>
    IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => [];
}
