namespace AEAssist4.Simulation;

/// <summary>
/// 队伍抽象：将队友伤害折算为受玩家团辅加成的期望曲线（基准 DPS × 周期爆发倍率 × 玩家团辅倍率），
/// 并通过独立的支援窗口为玩家提供周期或绝对时刻表增伤（与职业无关的统一近似，见 `docs/ai-acr/negative-results.md`）。
/// </summary>
/// <param name="SupportStartMs">
/// 支援窗口在周期内的起点（毫秒）。锚点是战斗开始（`SimulatedCombatWorld.CombatElapsedMs`，
/// 只在 `InCombat` 时累加），不是世界的 `Reset()`——否则真机开打前的倒计时会吃掉第一个窗口的一部分。
/// </param>
/// <param name="SupportDurationMs">支援窗口的长度（毫秒）。与 `BurstDurationMs` 独立：后者是队友的爆发。</param>
/// <param name="SupportFactor">
/// 窗口内玩家自己的伤害倍率（1.15 = +15%）。只经 `SimulatedCombatWorld.DamageMultiplierFor` 乘进
/// 直伤与 DoT 快照，不乘队友伤害（那是 `PartyDamageMultiplier` 的路径），也不进威力账。
/// </param>
/// <param name="SupportWindows">
/// 可选：把支援窗从"每 <see cref="CycleMs"/> 一次"换成一张**绝对时刻表**（见
/// <see cref="SimulatedSupportWindow"/>）。非空时 `SupportStartMs` / `SupportDurationMs` / `CycleMs`
/// 都不再决定支援相位——那是"队友跟着我们解出来的爆发走"（`party-follow`）用的口径。
/// 表必须按起点升序、互不重叠；世界按给定顺序比对，不做合并。
/// </param>
public readonly record struct SimulatedPartySpec(
    // 队友 DPS 相对参考玩家 DPS 的倍数（3 = 三倍）。
    float DpsRatio,
    // 参考玩家 DPS（基于训练假人 120s 基准输出）。
    float ReferencePlayerDps,
    // 团辅周期（毫秒）。真机的两分钟爆发对齐就是这个数。
    long CycleMs,
    // 周期内爆发窗口的起点（毫秒）。
    long BurstStartMs,
    // 爆发窗口的长度（毫秒）。
    long BurstDurationMs,
    // 爆发期的 DPS 倍数（2 = 翻倍）。
    float BurstFactor,
    // 队友给玩家的支援窗口：周期内起点（毫秒）。与爆发窗口独立，只共用 `CycleMs`。
    long SupportStartMs,
    // 支援窗口长度（毫秒）。
    long SupportDurationMs,
    // 支援窗口内玩家自己的伤害倍率（1.15 = +15%）。
    float SupportFactor,
    // 非周期支援窗表；null / 空 = 走上面那条周期口径。
    IReadOnlyList<SimulatedSupportWindow>? SupportWindows = null)
{
    /// <summary>
    /// 默认口径：队友 3 倍于自己，每 120 秒的第 5~30 秒是爆发窗口，
    /// 窗口内 DPS 翻倍；同一个 120 秒周期的第 5~25 秒是队友给玩家的支援窗口（+15%）。
    /// 周期边界对齐"战斗开始"（`SimulatedCombatWorld.CombatElapsedMs`）。
    /// </summary>
    public static SimulatedPartySpec Default { get; } = new(
        DpsRatio: 3f,
        ReferencePlayerDps: 210f,
        CycleMs: 120_000,
        BurstStartMs: 5_000,
        BurstDurationMs: 25_000,
        BurstFactor: 2f,
        SupportStartMs: 5_000,
        SupportDurationMs: 20_000,
        SupportFactor: 1.15f);

    /// <summary>队友的基准 DPS（不含团辅与窗口）。</summary>
    public double BaseDps => DpsRatio * (double)ReferencePlayerDps;
}
