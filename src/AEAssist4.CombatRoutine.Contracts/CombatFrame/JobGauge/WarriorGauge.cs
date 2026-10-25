namespace AEAssist4.CombatRoutine.Contracts;

// 战士量谱纯值快照。

/// <summary>战士量谱内容。</summary>
public readonly record struct WarriorGauge(
    // 兽魂 BeastGauge（0-100）。
    byte Beast);
