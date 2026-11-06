namespace AEAssist4.CombatRoutine.Contracts;

// 贤者量谱纯值快照。

/// <summary>贤者量谱内容。</summary>
public readonly record struct SageGauge(
    // 蛇胆（Addersgall）层数（0-3）。
    byte Addersgall,
    // 蛇刺（Addersting）层数（0-3）。
    byte Addersting,
    // 是否处于均衡（Eukrasia）状态。
    bool Eukrasia,
    // 蛇胆充能剩余毫秒。
    long AddersgallRemainingMs);
