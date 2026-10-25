namespace AEAssist4.CombatRoutine.Contracts;

// 黑魔法师量谱纯值快照。

/// <summary>黑魔法师量谱内容。</summary>
public readonly record struct BlackMageGauge(
    // 通晓（Polyglot）层数（0-2）。
    byte PolyglotStacks,
    // 灵极冰层数（0-3）。
    byte UmbralIceStacks,
    // 星极火层数（0-3）。
    byte AstralFireStacks,
    // 灵极心层数（0-3）。
    byte UmbralHearts,
    // 星极魂层数。
    int AstralSoulStacks,
    // 恩惠（Enochian）剩余毫秒。
    long EnochianRemainingMs,
    // 悖论（Paradox）是否可用。
    bool IsParadoxActive,
    // 是否处于灵极冰状态。
    bool InUmbralIce,
    // 是否处于星极火状态。
    bool InAstralFire,
    // 恩惠是否激活。
    bool IsEnochianActive);
