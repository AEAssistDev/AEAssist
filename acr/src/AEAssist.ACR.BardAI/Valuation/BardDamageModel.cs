using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 玩家侧的增伤倍率：把「这一发现在打出去值多少」折成同一个尺度。
/// DoT 在施加/刷新那一刻锁住倍率（快照），之后每跳按那份快照结算，刷新即重拍，
/// 所以「爆发窗内刷 DoT」赚不赚只能拿当前倍率与身上那份快照倍率比。
/// 只列世界表里真正乘在玩家伤害上的常数：`SimulatedActionSpec.BardDamageModifiers`（125 猛者 /
/// 2964 光明神 / 49 药水）与 `SimulatedPartySpec.SupportFactor`（支援窗口）；改技能表要一起核。
/// 贤者的叙事谣 2217（×1.01）故意不在表里：它由本包自己唱的歌给，两边通常同时带或同时不带，在比值里约掉。
/// </summary>
public static class BardDamageModel
{
    // 猛者强击（状态 125，20 秒）：`SimulatedActionSpec.cs` 的 `new(125, Player, 1.15f)`。
    private const float RagingStrikesMultiplier = 1.15f;

    // 光明神的最终乐章（状态 2964，20 秒，`PerStackBonus: 0.02f`）：每层尾声 +2%，层数 = 尾声种类数。
    private const float RadiantFinalePerStackBonus = 0.02f;

    // 队友支援窗口：`SimulatedPartySpec.Default` 的 `SupportFactor: 1.15f`，窗口内乘在玩家自己的伤害上。
    private const float PartySupportMultiplier = 1.15f;

    // 爆发药（状态 49「强化药」，30 秒）：`SimulatedActionSpec.BardPotionDamageMultiplier`（1.10）。
    // 读得到该状态才乘——真机上药水状态是否可读不由本包决定，读不到就按 1.0（不猜）。
    // 倍率本身与内核共用一份，别在这里再抄一个 1.10。

    // 世界的表加起来最高约 1.542，2.0 只兜住技能表加新 buff 的情形，不让倍率无界放大。
    private const float LowerBound = 1f;
    private const float UpperBound = 2f;

    /// <summary>
    /// 此刻玩家侧的总增伤倍率（1.0 = 没有任何增伤），乘完夹到 [1.0, 2.0]。
    /// 只服务 DoT 快照（`BardSessionMemory.ProjectDotSnapshots` 拍快照、
    /// `BardStateProjector.LockDotSnapshot` 投影）与 KPI 快照跟踪；直伤增伤走 `BardRewardModel.DirectRewardOf`
    /// 里的条目，不是同一个入口——这不代表完美音调不吃增伤乘区。
    /// </summary>
    /// <param name="state">本帧状态事实（buff 剩余、光明神层数、支援窗口、药水状态）。</param>
    public static float CurrentMultiplier(in BardState state)
    {
        var multiplier = 1f;
        if (state.RagingRemainingMs > 0)
            multiplier *= RagingStrikesMultiplier;
        // 层数为 0 时不乘（状态在但没层数 = 读不全，按「没有」处理）。
        if (state.RadiantFinaleRemainingMs > 0 && state.RadiantFinaleStacks > 0)
            multiplier *= 1f + (RadiantFinalePerStackBonus * state.RadiantFinaleStacks);
        if (state.PartyBuffActive)
            multiplier *= PartySupportMultiplier;
        if (state.HasPotionBuff)
            multiplier *= BardDamageModifiers.PotionMultiplier;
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
