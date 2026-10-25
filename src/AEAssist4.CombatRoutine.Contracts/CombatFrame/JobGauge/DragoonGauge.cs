namespace AEAssist4.CombatRoutine.Contracts;

// 龙骑士量谱纯值快照。

/// <summary>龙骑士量谱内容。</summary>
public readonly record struct DragoonGauge(
    // 龙眼层数（0-2）。
    byte EyeCount,
    // 龙剑专注（Firstmind's Focus）层数（0-2）。
    byte FirstmindsFocus,
    // 苍天龙血（Life of the Dragon）是否激活。
    bool IsLifeOfTheDragonActive,
    // 苍天龙血剩余毫秒。
    long LifeOfTheDragonRemainingMs);
