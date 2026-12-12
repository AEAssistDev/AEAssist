namespace AEAssist4.CombatRoutine.Contracts;

// 绝枪战士量谱纯值快照。

/// <summary>绝枪战士量谱内容。</summary>
public readonly record struct GunbreakerGauge(
    // 晶壤弹药数（常态最多 3 档，血壤期间最多 6 档）。
    byte Ammo,
    // 续剑连击阶段；0 表示未处于连击。
    byte AmmoComboStep);
