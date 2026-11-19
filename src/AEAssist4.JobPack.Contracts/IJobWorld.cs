namespace AEAssist4.JobPack;

// 一个职业在模拟世界里的全部纯数据：动作表、药水、时间口径、量谱规则、增伤/概率/威力缩放表，
// 以及"catalog key → action id"的查表口。世界只读这些数据，不认职业。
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

    /// <summary>按 catalog key 取动作 id；该 key 不在这个包的动作表里时返回 false。</summary>
    bool TryGetActionId(string catalogKey, out uint? actionId);
}
