namespace AEAssist4.CombatRoutine.Contracts;

// 骑士量谱纯值快照。

/// <summary>骑士量谱内容。</summary>
public readonly record struct PaladinGauge(
    // 忠义值 Oath（0-100）。
    byte Oath);
