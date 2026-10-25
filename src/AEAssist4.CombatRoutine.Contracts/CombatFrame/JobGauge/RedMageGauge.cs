namespace AEAssist4.CombatRoutine.Contracts;

// 赤魔法师量谱纯值快照。

/// <summary>赤魔法师量谱内容。</summary>
public readonly record struct RedMageGauge(
    // 白魔元（0-100）。
    byte WhiteMana,
    // 黑魔元（0-100）。
    byte BlackMana,
    // 魔元化（Mana Stacks）层数（0-3）。
    byte ManaStacks);
