using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 玩家侧的**增伤倍率**：把"这一发现在打出去值多少"折成同一个尺度。
/// 为什么需要它：模拟世界与真机同口径——DoT 在**施加/刷新那一刻**锁住增伤倍率（快照），之后每跳都按
/// 那份快照结算，刷新即重拍（`SimulatedCombatWorld.Effects.cs` 的"刷新 = 重拍快照"）。所以"爆发窗内刷
/// DoT"赚不赚，只能拿**当前倍率**与**身上那份快照倍率**比。
/// **只列世界表里真正乘在玩家伤害上的那几条常数**，来源全部在 `test/AEAssist4.Simulation/`：
/// `SimulatedActionSpec.BardDamageModifiers`（125 猛者 / 2964 光明神 / 49 药水）与
/// `SimulatedPartySpec.SupportFactor`（支援窗口）。**改技能表要一起核**：这里多一条或少一条，刷新判定式
/// 就会整体偏一点，而读数上只表现为"窗内刷早/刷晚"，不会报错。
/// 贤者的叙事谣 2217（×1.01）**故意不在表里**：它由本包自己唱的贤者之歌给，两边通常同时带或同时不带，
/// 在比值里约掉。要把它算进 <see cref="CurrentMultiplier"/> 之前，先重做
/// 倍率比的手算——不要只加一行常数。
/// </summary>
public static class BardDamageModel
{
    // 猛者强击（状态 125，20 秒）：`SimulatedActionSpec.cs` 的 `new(125, Player, 1.15f)`。
    private const float RagingStrikesMultiplier = 1.15f;

    // 光明神的最终乐章（状态 2964，20 秒，`PerStackBonus: 0.02f`）：每层尾声 +2%，层数 = 尾声种类数。
    private const float RadiantFinalePerStackBonus = 0.02f;

    // 队友支援窗口：`SimulatedPartySpec.Default` 的 `SupportFactor: 1.15f`，窗口内乘在**玩家自己**的伤害上
    // （相位由 `BardObservation.PartyBuffPhase` 按 `ElapsedMs` 重算，与世界的窗口同相位）。
    private const float PartySupportMultiplier = 1.15f;

    // 爆发药（状态 49「强化药」，30 秒）：`SimulatedActionSpec.BardPotionDamageMultiplier`（1.10）。
    // **读得到该状态才乘**——真机上药水状态是否可读不由本包决定，
    // 读不到就按 1.0（不猜），见 `BardState.HasPotionBuff`。
    private const float PotionMultiplier = 1.10f;

    // 夹取上下界：世界的表加起来最高是 1.15 × 1.06 × 1.15 × 1.10 ≈ 1.542，2.0 只用来兜住
    // 技能表加新 buff 的情形，不让倍率无界放大。
    private const float LowerBound = 1f;
    private const float UpperBound = 2f;

    /// <summary>
    /// 此刻玩家侧的总增伤倍率（1.0 = 没有任何增伤）。乘完夹到 [1.0, 2.0]。
    ///
    /// <para>
    /// 唯一消费者是 DoT 快照（`BardSessionMemory.ProjectDotSnapshots` 拍快照、
    /// `BardStateProjector.LockDotSnapshot` 把观测到的倍率投影进规划槽位）与 KPI 的
    /// `BardKpiDotSnapshotTracker`——它算的是"这一发 DoT 挂上去时世界锁了什么"，
    /// **不是**"这一发值多少威力"。直伤（含完美音调这类档位 oGCD）的增伤走
    /// `BardRewardModel.DirectRewardOf` 里的 `BardDamageModifiers.ProductAt` /
    /// `BardRateModifiers.ExpectedFactorAt` / 队伍支援，与这里不是同一个入口；
    /// 别把"这个函数只服务 DoT 快照"读成"PP 不吃增伤乘区"。
    /// </para>
    /// </summary>
    /// <param name="state">本帧状态事实（buff 剩余、光明神层数、支援窗口、药水状态）。</param>
    public static float CurrentMultiplier(in BardState state)
    {
        var multiplier = 1f;
        if (state.RagingRemainingMs > 0)
            multiplier *= RagingStrikesMultiplier;
        // 层数为 0 时不乘（状态在但没层数 = 读不全，按"没有"处理，不留下一个 1.0 的空乘）。
        if (state.RadiantFinaleRemainingMs > 0 && state.RadiantFinaleStacks > 0)
            multiplier *= 1f + (RadiantFinalePerStackBonus * state.RadiantFinaleStacks);
        if (state.PartyBuffActive)
            multiplier *= PartySupportMultiplier;
        if (state.HasPotionBuff)
            multiplier *= PotionMultiplier;
        return Math.Clamp(multiplier, LowerBound, UpperBound);
    }

    /// <summary>完美音调按诗心层数取档：1 / 2 / ≥3 = 100 / 220 / 360，0 层 = 0。</summary>
    public static float PitchPerfectPotency(int repertoire) => repertoire switch
    {
        >= 3 => 360f,
        2 => 220f,
        1 => 100f,
        _ => 0f,
    };
}
