namespace AEAssist4.CombatRoutine.Contracts;

// 舞者量谱纯值快照。

/// <summary>舞者量谱内容。</summary>
public readonly record struct DancerGauge(
    // 灵光 Esprit（0-100）。
    byte Esprit,
    // 羽翼（Feathers）层数（0-4）。
    byte Feathers,
    // 本次起舞已完成的舞步数。
    byte CompletedSteps,
    // 是否正在起舞。
    bool IsDancing,
    // 下一个该按的舞步（动作 id）；0 表示来源没有给出。
    uint NextStepActionId);
