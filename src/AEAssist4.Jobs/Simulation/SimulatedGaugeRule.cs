namespace AEAssist4.Jobs;

/// <summary>
/// 量谱累积规则：在 setup 阶段声明；当 <see cref="Condition"/> 成立且提交 <see cref="TriggerKind"/> 类动作时，按 <see cref="Effect"/> 变更量谱。
/// </summary>
public readonly record struct SimulatedGaugeRule(
    // 生效条件。
    SimulatedActionCondition Condition,
    // 触发规则的动作类别（按 SimulatedActionSpec.Kind 匹配）。
    SimulatedActionKind TriggerKind,
    // 要施加的量谱效果。
    SimulatedGaugeEffect Effect);
