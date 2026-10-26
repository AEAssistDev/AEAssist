namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条 parse 的**日志侧**事实（B6 事件级对账的输入）。全部由 <see cref="FidelityLogEvents"/> 从
/// v2 事件缓存里读出来：DoT 施加区间、DoT 跳、诗人自身 buff 区间、世界未建模的自施 buff 计数。
///
/// **缺数据不补 0**：`EventsAvailable=false` 时这条 parse 只有 cast 可测，DoT/buff 的分母把它排除，
/// 报告逐条写明原因（参考集里就有一份：`7wbB8qYNGMHTkWjx/f30` 的缓存属于别的诗人 actor）。
///
/// DoT 区间与跳都带**目标**：m1s/m2s 会把 DoT 挂在 add 上，而重放只会打主目标，二者必须分开报，
/// 否则 add 上的跳会被当成世界的漏跳（见 `FidelityMeasurement` 的 on-boss / off-target 拆分）。
/// </summary>
public sealed record FidelityLogData(
    bool EventsAvailable,
    string? MissingReason,
    IReadOnlyList<FidelityDotWindow> DotWindows,
    IReadOnlyList<FidelityLogTick> DotTicks,
    IReadOnlyList<FidelityBuffInterval> BuffIntervals,
    IReadOnlyList<FidelityUnmodelledBuff> UnmodelledBuffs,
    IReadOnlyList<long> BossActorIds,
    IReadOnlyList<FidelityLogDeath> Deaths)
{
    /// <summary>B6 buff 门覆盖的状态：战斗之声 141 + 三首歌 2216/2217/2218（世界确实建模为自身 buff）。</summary>
    public static readonly IReadOnlyList<uint> ModelledBuffStatuses = [141u, 2_216u, 2_217u, 2_218u];

    /// <summary>两条 DoT 的状态 id。</summary>
    public static readonly IReadOnlyList<uint> DotStatuses = [1_200u, 1_201u];

    /// <summary>没有事件缓存时的空数据。</summary>
    public static FidelityLogData Unavailable(string reason) =>
        new(false, reason, [], [], [], [], [], []);

    /// <summary>某条 DoT 状态在日志里算不算 DoT（报告/测试共用一份判据）。</summary>
    public static bool IsDot(uint statusId) => statusId is 1_200 or 1_201;

    /// <summary>某个状态算不算"这个世界建模的自身 buff"。</summary>
    public static bool IsModelledBuff(uint statusId) => statusId is 141 or 2_216 or 2_217 or 2_218;
}

/// <summary>
/// 日志里一次 DoT 施加/刷新打开的区间：`[StartMs, EndMs)`（同一状态、同一目标的下一次事件或战斗结束）。
/// `TargetId` 是 FFLogs 的 actor id（不是世界 object id）。
/// </summary>
public readonly record struct FidelityDotWindow(uint StatusId, long TargetId, long StartMs, long EndMs);

/// <summary>日志里的一跳 DoT 伤害（已按 时刻/状态/目标 去重）。</summary>
public readonly record struct FidelityLogTick(uint StatusId, long TargetId, long AtMs);

/// <summary>
/// 日志里诗人自身 buff 的一段 on 区间：`applybuff`/首个 `refreshbuff` 打开、`removebuff` 或战斗结束关闭。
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

/// <summary>日志里出现、但 B6 buff 门不建模的自身 buff（只计数，不进分母）。</summary>
public readonly record struct FidelityUnmodelledBuff(uint StatusId, int Applied, int Refreshed);

/// <summary>日志里的死亡事件（actor id + 相对时刻）：DoT 多余跳的"目标已死"归因用。</summary>
public readonly record struct FidelityLogDeath(long TargetId, long AtMs);
