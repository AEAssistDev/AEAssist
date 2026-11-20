namespace AEAssist4.Simulation;

/// <summary>
/// 队伍抽象：把队友的伤害折成一条由玩家团辅乘上去的曲线，而不是逐人模拟。
///
/// 为什么需要它：诗人在真机上的价值有一大半是给队伍的——战斗之声的 +20% 直击、光明神的最终乐章
/// 按尾声种类数给 2%/4%/6%、三首战歌的 2% 暴击 / 3% 直击 / 1% 增伤。只模拟"自己打木桩"时，
/// 把这几件叠在一起几乎不涨自己的伤害：猛者 +15% 覆盖 8 个 GCD、战斗之声 +20% 直击率约等于
/// +5%，错开打 `8×1.15 + 8×1.05 = 17.6`，叠着打 `8×1.2075 + 8×1.0 = 17.66` —— 差 0.3%。
/// 于是任何优化器都不会为了"开场把爆发连起来开"去学一个 0.3% 的收益，而真机上那是 3 倍于自己的队友
/// 在同一个窗口里一起爆发。
///
/// 口径（由调用方声明，世界不认识职业）：
///   * 队友的基准 DPS = `DpsRatio × ReferencePlayerDps`（"固定三倍自己的 DPS"）；
///   * 每 `CycleMs` 有一个 `[BurstStartMs, BurstStartMs + BurstDurationMs)` 的爆发窗口，
///     窗口内队友 DPS 乘 `BurstFactor`；
///   * 玩家身上的团辅（`SimulatedDamageModifier.PartyWide` / `SimulatedRateModifier.PartyWide`）
///     按与玩家自己相同的相对增益乘到队友身上；
///   * 同一个 `CycleMs` 里还有一段队友给玩家的支援窗口（`SupportStartMs` 起、`SupportDurationMs` 长），
///     窗口内玩家自己的伤害乘 `SupportFactor`。
///
/// 队友伤害不随玩家自己的 DPS 涨跌：它是"固定三倍"，所以玩家打得好不好只通过团辅影响队友。
/// 这条是有意的——把队友绑到玩家的实时 DPS 上等于让团辅被计算两次（玩家自己一次、队友一次再跟一次）。
///
/// 两条窗口是两件事：`BurstStartMs`/`BurstDurationMs`/`BurstFactor` 描述队友自己打多少
/// （进 `PartyDamage`），支援窗口描述队友给玩家多少（进 `TotalDamageDealt` / `TotalExpectedDamage`）。
/// 它们共用 `CycleMs` 这个周期，但互不派生——改一条不该悄悄改另一条，也不该让同一份 +15% 在
/// 玩家账与队友账里各乘一次（见 `DamageMultiplierFor` 与 `PartyDamageMultiplier`）。
///
/// 这是唯一的队伍模型，且与职业无关（见 `docs/ai-acr/negative-results.md`）：
/// 所有职业的统一近似就是"爆发期第 5~25 秒的一段固定比例增伤"，不逐技能、不逐职业、不按副本改相位。
/// 于是木桩（`FightSchedule.Free`）与副本内用的是同一份环境，训练读数可比；代价是它算不出"阵容少一个
/// 职业少多少"，也不区分增伤类与减伤/治疗类团辅——那属于将来的新方法，不是这份模型的参数。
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
    // 参考玩家 DPS：当前出厂策略在木桩上的读数（120 秒 `damage` 约 26,000 → 216/秒；取 210 作为保守基准）。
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
