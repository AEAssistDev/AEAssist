using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 三首战歌的**覆盖期定价**。口径是"覆盖秒数 × 单位秒价值"的显式展开：
/// <code>
/// CoverageValue(song, ms) = GcdSlots(ms) × PotencyPerGcd × M × (1 + gain(song))
/// CoveragePerSecond(song) = PotencyPerGcd × 1000 / GcdMs × M × (1 + gain(song))
/// </code>
/// 为什么是"GCD 数 × 每 GCD 伤害"而不是"秒 × 每秒伤害"：世界的一致性门用固定长度的探针窗口量它，而窗口
/// 边界只能落在 GCD 上——`GcdSlots` 正是那个"跑了 T 毫秒实际提交了几发"的整数。理想的每秒形式仍然给出来，
/// 因为 P2b 的调度器要在 2.5 秒网格上比较"这一版歌轴值多少"；两者在一个 GCD 整数倍上**逐位相等**
/// （45 秒 = 18 个 GCD），由单测钉住。
/// 三首歌的增益**只有状态表里那三条**（`SimulatedActionSpec.cs:520-528` 的发动率增益与 `:545-551` 的伤害
/// 修正）：贤者 2217 = 伤害 ×1.01 ⇒ **+1 %**；放浪神 2216 = 暴击率 +2 % ⇒ `0.02 × 0.4/(1 + 0.05×0.4)` =
/// **+0.784 %**；军神 2218 = 直击率 +3 % ⇒ `0.03 × 0.25/(1 + 0×0.25)` = **+0.75 %**。率增益必须除以
/// **基准期望倍率**（原来那 5 % 暴击也已经在伤害里）；面板基准取 `SimulatedCombatStats.Level100Base`
/// （`SimulatedCombatStats.cs:28-46`）——这是本包唯一一处"看不见的面板"。
/// **军神的诗心加速（4 %/层，`BardGaugeModel.cs:384`）在本通道里不建模**：GCD 长度只有 2 500 ms 一档，
/// 所以 <see cref="RelativeGain"/> 里军神只有那 0.75 %。
/// </summary>
public static class BardSongCoverage
{
    /// <summary>一首歌的时长（毫秒）：45 秒 = 15 个 DoT 跳 / 18 个 GCD。
    /// 与 `SimulatedActionSpec.cs:419` 的 `SetSong(..., 45_000)` 和 `BardSongs.MaxSongLengthMs` 同源。</summary>
    public const long SongDurationMs = BardJobFacts.SongDurationMs;

    /// <summary>
    /// 这首歌**自身**带来的相对伤害增益（0.01 = +1 %）；只由状态表那三条决定，与"现在唱的是哪首"无关。
    /// </summary>
    public static float RelativeGain(BardSong song) => song switch
    {
        // 2217「贤者的叙事谣」：`BardDamageModifiers` 的 ×1.01（`SimulatedActionSpec.cs:519`）。
        BardSong.MagesBallad => 0.01f,
        // 2216：暴击率 +2%（`BardRateModifiers`，`:531`）。0.02 × 0.4 / 1.02。
        BardSong.WanderersMinuet => CriticalRateGain(
            0.02f, BardDamageModel.BaseCriticalHitRate, BardDamageModel.CriticalHitMultiplier),
        // 2218：直击率 +3%（`:532`）。0.03 × 0.25 / 1.00。
        BardSong.ArmysPaeon => DirectHitRateGain(
            0.03f, BardDamageModel.BaseDirectHitRate, BardDamageModel.DirectHitMultiplier),
        _ => 0f,
    };

    /// <summary>
    /// 这首歌覆盖 <paramref name="coverageMs"/> 的**绝对价值**（伤害单位）；不是"换歌赚多少"——
    /// 后者见 <see cref="SwitchValue"/>。
    /// </summary>
    /// <param name="coverageMs">覆盖时长（毫秒）。</param>
    /// <param name="state">本帧事实（取 GCD 剩余与当前倍率）。</param>
    public static float CoverageValue(BardSong song, long coverageMs, in BardState state)
    {
        var slots = BardWindowSchedule.GcdSlots(
            coverageMs, BardWindowSchedule.DefaultGcdMs, state.GcdRemainingMs);
        return slots * BardWindowSchedule.DefaultPotencyPerGcd
               * BardDamageModel.CurrentMultiplier(in state) * (1f + RelativeGain(song));
    }

    /// <summary>
    /// 这首歌覆盖期内的**单位秒价值**（伤害单位/秒）。与 <see cref="CoverageValue"/> 只差 GCD 的整数化，
    /// 在 ms 是 GCD 整数倍时逐位相等；P2b 的调度器用这一支做连续比较。
    /// </summary>
    public static float CoveragePerSecond(BardSong song, in BardState state) =>
        BardWindowSchedule.DefaultPotencyPerGcd * 1_000f / BardWindowSchedule.DefaultGcdMs
        * BardDamageModel.CurrentMultiplier(in state) * (1f + RelativeGain(song));

    /// <summary>
    /// 换到 <paramref name="target"/> 的**边际价值**（伤害单位，可负、由调用方夹到 0）：
    /// <code>
    /// SwitchValue = CoverageValue(target, 45s) − CoverageValue(current, 剩余) − 同一段 45s 的基准伤害
    /// </code>
    /// "基准伤害"= 用**当前增益**跑满 45 秒的那一份，于是它恰好等于世界口径的"唱了这首歌 vs 没唱"的差。
    /// 同歌且还没到期 = 0（重唱只是续时长），这条同时挡住了"歌来回切"。
    /// </summary>
    public static float SwitchValue(in BardState state, BardSong target)
    {
        // 同歌且还没到期：重唱不产生新的覆盖，值 0——续时长没有独立价值，只挡住"歌来回切"。
        if (state.Song == target && state.SongRemainingMs > 0)
            return 0f;

        var m = BardDamageModel.CurrentMultiplier(in state);
        var potencyPerSlot = BardWindowSchedule.DefaultPotencyPerGcd * m;
        var fullSlots = BardWindowSchedule.GcdSlots(
            SongDurationMs, BardWindowSchedule.DefaultGcdMs, state.GcdRemainingMs);
        // `state.Song` 已经到期（剩余 0）时它不再提供增益，按"没有歌"算基准。
        var gainNow = state.SongRemainingMs > 0 ? RelativeGain(state.Song) : 0f;

        var gained = fullSlots * potencyPerSlot * (RelativeGain(target) - gainNow);
        var forgone = BardWindowSchedule.GcdSlots(
                          state.SongRemainingMs, BardWindowSchedule.DefaultGcdMs, state.GcdRemainingMs)
                      * potencyPerSlot * (1f + gainNow);
        return gained - forgone;
    }

    // 暴击率增益的相对值：Δ率 × (倍率−1) ÷ 基准期望倍率。
    private static float CriticalRateGain(float rateBonus, float baseRate, float multiplier) =>
        rateBonus * (multiplier - 1f) / (1f + baseRate * (multiplier - 1f));

    // 直击率增益的相对值，形状同上（直击倍率固定 1.25，`SimulatedCombatStats.cs:46`）。
    private static float DirectHitRateGain(float rateBonus, float baseRate, float multiplier) =>
        rateBonus * (multiplier - 1f) / (1f + baseRate * (multiplier - 1f));
}

