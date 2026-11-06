using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 爆发窗的**锚**：四个开关里那一个"乘区最大"的（当前事实表里是猛者强击 101 / 状态 125）。
///
/// <para>
/// <b>为什么需要"锚"这个概念。</b>爆发窗的读数（`own-buff-align-share` / `burst-window-actions`）
/// 按"三条 buff 同时挂着的那一段"来切窗，而三条 buff 的时长都是 20 秒。于是窗的长度不是
/// 由任何一条决定的，而是由<strong>最早开始的那条与最晚结束的那条的交集</strong>决定的：
/// 先开的那条白烧时间，后开的那条只在自己的尾巴上独自生效。实测（2026-11-05，lindwurm）：
/// 第 2 个窗 `[129700..142700)` 只有 13 秒 / 5 个 GCD，因为光明神的最终乐章
/// 在 122700 就开了，而它挂在身上的 20 秒里前 7 秒只有自己一条。
/// </para>
/// <para>
/// <b>判据从事实表推，不写 id。</b>锚 = 所有开关里"自身状态给出的增伤倍率最大"的那一个，
/// 倍率取自 <see cref="BardDamageModifiers.MultiplierOf"/>（与直伤定价同一张表）。
/// 按这条推，猛者强击的 1.15 胜过光明神的最终乐章（按 1 层尾声算是 1.02）与三首歌
/// （1.01，而且歌压根不算开关）——**没有任何一个 id 被写死**。
/// </para>
/// <para>
/// <b>只做候选域的排序约束，不做合法性判据。</b>与
/// <see cref="BardDotRefreshGate"/>、<see cref="BardBurstSwitches"/> 的窗外门同一条理由：
/// 窗外/锚外开 buff 完全合法（玩家手按照样按得出），只是不该由规划器挑。
/// </para>
/// </summary>
public static class BardBurstAnchor
{
    /// <summary>锚动作 id；事实表里找不到"增伤倍率 &gt; 1"的开关时是 0（此时本门完全不参与）。</summary>
    public static readonly int AnchorActionId;

    /// <summary>锚动作挂上去的自身状态 id（用来判"锚还在不在身上"）。</summary>
    private static readonly uint[] AnchorStatuses;

    static BardBurstAnchor()
    {
        var bestActionId = 0;
        var bestMultiplier = 1f;
        uint[] bestStatuses = [];

        foreach (var spec in BardActionTable.Actions)
        {
            if (!BardBurstSwitches.IsSwitch(in spec))
                continue;

            var multiplier = 1f;
            var statuses = new List<uint>(4);
            foreach (var applied in spec.AppliedStatuses)
            {
                if (!string.Equals(applied.Side, "self", StringComparison.Ordinal))
                    continue;
                if (BardBurstSwitches.IsSongStatus(applied.StatusId))
                    continue;

                var value = BardDamageModifiers.MultiplierOf(applied.StatusId, stacks: 1);
                if (value <= 1f)
                    continue;

                statuses.Add(applied.StatusId);
                if (value > multiplier)
                    multiplier = value;
            }

            if (multiplier <= bestMultiplier)
                continue;

            bestMultiplier = multiplier;
            bestActionId = spec.ActionId;
            bestStatuses = [.. statuses];
        }

        AnchorActionId = bestMultiplier > 1f ? bestActionId : 0;
        AnchorStatuses = bestStatuses;
    }

    /// <summary>这一发是不是锚本身。</summary>
    /// <param name="actionId">动作 id。</param>
    public static bool IsAnchor(int actionId) => AnchorActionId != 0 && actionId == AnchorActionId;

    /// <summary>锚此刻是不是已经在身上（说明这一次的窗已经由它起头）。</summary>
    /// <param name="state">规划状态。</param>
    public static bool IsLive(in PlannerState state)
    {
        for (var index = 0; index < AnchorStatuses.Length; index++)
        {
            if (BardMechanics.IndexOfSelfStatus(in state, AnchorStatuses[index]) >= 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 这一发开关要不要进候选域：**非锚的开关只在锚已经挂着时才进**。
    ///
    /// <para>
    /// 语义上它把"先开大的、再开小的"这件事从"搜索自己发现"降成"域里只有这一条顺序"：
    /// 锚没挂着时，别的开关根本不在候选里，规划器只能先交锚（或者等）。
    /// 这样每一条被交出去的 buff 都落在锚的 20 秒里，三条 buff 的交集才不会白白缩水。
    /// </para>
    /// <para>
    /// <b>锚缺失时放行</b>（事实表里没有"增伤倍率 &gt; 1"的开关，或调用方拿的是离线夹具）：
    /// 这一层不认识的职业/数据版本不该被它剪掉整个爆发窗。
    /// </para>
    /// </summary>
    /// <param name="state">规划状态。</param>
    /// <param name="spec">候选动作的规格。</param>
    public static bool MayOffer(in PlannerState state, in BardActionSpec spec)
    {
        if (AnchorActionId == 0 || !BardBurstSwitches.IsSwitch(in spec))
            return true;

        if (IsAnchor(spec.ActionId))
            return true;

        return IsLive(in state);
    }
}
