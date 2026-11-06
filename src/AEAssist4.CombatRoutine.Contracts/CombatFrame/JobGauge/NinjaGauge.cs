namespace AEAssist4.CombatRoutine.Contracts;

// 忍者量谱纯值快照。

/// <summary>忍者量谱内容。</summary>
public readonly record struct NinjaGauge(
    // 忍气 Ninki（0-100）。
    byte Ninki,
    // 风缠 Kazematoi 层数（0-4）。
    byte Kazematoi);
