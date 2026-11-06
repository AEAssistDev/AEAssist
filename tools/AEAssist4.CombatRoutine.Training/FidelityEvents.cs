namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 日志里一次 DoT 施加/刷新打开的区间：`[StartMs, EndMs)`（同一状态、同一目标的下一次事件或战斗结束）。
/// `TargetId` 是 FFLogs 的 actor id（不是世界 object id）。
/// </summary>
public readonly record struct FidelityDotWindow(uint StatusId, long TargetId, long StartMs, long EndMs);

/// <summary>日志里的一跳 DoT 伤害（已按 时刻/状态/目标 去重）。</summary>
public readonly record struct FidelityLogTick(uint StatusId, long TargetId, long AtMs);

/// <summary>
/// 日志里自身 buff 的一段 on 区间：`applybuff`/首个 `refreshbuff` 打开、`removebuff` 或战斗结束关闭。
///
/// `StartObserved=false` 表示这段是**一条 refreshbuff 开的**（真正的 applybuff 在观测窗之外或没被记录），
/// 起点只是下界，不能拿它去和世界的起点比 ±300 ms——这类区间单独报 `unanchored`。
/// `AnchoredStartMs` 是**施加动作的 `cast` 事件时刻**（在同一动作 id、1000 ms 内向前找最近的一发）：
/// 日志的 `applybuff` 比 `cast` 晚约一个动画锁（实测 141 的 p50 = −624 ms），拿 `applybuff` 当起点
/// 会把整类自身 buff 判成"世界早 600 ms"。门用动作锚点比，`applybuff` 的偏差只作诊断。
/// </summary>
public readonly record struct FidelityBuffInterval(
    uint StatusId,
    long StartMs,
    long EndMs,
    bool StartObserved = true,
    long? AnchoredStartMs = null);

/// <summary>
/// 日志里的一条直伤：动作 id（= 日志的 `ability.guid`，**不是**状态 id）与相对时刻。
///
/// 不带目标：问的是"这一发直伤世界有没有打出来"，不是"打在谁身上"——后者是 cast 账的事。
///
/// **带包号**（`PacketId`，`0` = 日志没给）：FFLogs 对 AoE 能力**按目标各记一条** `damage`
/// （同 `packetID`、不同 `targetID`、时间戳相差 132–268 ms），而世界一次 `TryUseAction` 只结算一条。
/// 包号是唯一能把"一次发动"从"多次命中"还原回来的证据；不带它，两边的"一发"定义就不同。
/// </summary>
public readonly record struct FidelityLogDamage(uint ActionId, long AtMs, long PacketId = 0);

/// <summary>日志里的死亡事件（actor id + 相对时刻）：DoT 多余跳的"目标已死"归因用。</summary>
public readonly record struct FidelityLogDeath(long TargetId, long AtMs);
