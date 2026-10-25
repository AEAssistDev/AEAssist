namespace AEAssist4.CombatRoutine.Contracts;

// 机工士量谱纯值快照。

/// <summary>机工士量谱内容。</summary>
public readonly record struct MachinistGauge(
    // 热气 Heat（0-100）。
    byte Heat,
    // 电能 Battery（0-100）。
    byte Battery,
    // 是否处于过热状态。
    bool IsOverheated,
    // 后式机器人（Queen）是否在场。
    bool IsRobotActive,
    // 过热剩余毫秒。
    long OverheatRemainingMs,
    // 后式机器人剩余在场毫秒。
    long RobotRemainingMs,
    // 上一次召唤机器人时的电能值。
    byte LastSummonBatteryPower);
