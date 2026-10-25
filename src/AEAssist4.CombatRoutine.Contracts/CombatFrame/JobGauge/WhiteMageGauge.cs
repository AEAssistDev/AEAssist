namespace AEAssist4.CombatRoutine.Contracts;

// 白魔法师量谱纯值快照。

/// <summary>白魔法师量谱内容。</summary>
public readonly record struct WhiteMageGauge(
    // 百合层数（0-3）。
    byte Lily,
    // 血百合层数（0-3）。
    byte BloodLily,
    // 百合充能剩余毫秒。
    long LilyRemainingMs);
