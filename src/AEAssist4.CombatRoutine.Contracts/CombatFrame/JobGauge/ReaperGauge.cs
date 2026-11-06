namespace AEAssist4.CombatRoutine.Contracts;

// 钐镰客量谱纯值快照。

/// <summary>钐镰客量谱内容。</summary>
public readonly record struct ReaperGauge(
    // 灵魂 Soul（0-100）。
    byte Soul,
    // 魂衣 Shroud（0-100）。
    byte Shroud,
    // 虚空魂衣 Void Shroud 层数。
    byte VoidShroud,
    // 化身 Lemure Shroud 层数（0-5）。
    byte LemureShroud,
    // 化身状态剩余毫秒。
    long EnshroudedRemainingMs);
