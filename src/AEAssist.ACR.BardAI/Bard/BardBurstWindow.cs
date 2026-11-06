using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// **开关层**（用户 2026-11-03 第 ① 条的第一层）：爆发窗什么时候开、什么时候关。
///
/// <para>
/// 用户的原话："acr 的策略应该是分两层, 第一层是开关层, 主要就是控制预期什么时候进入爆发阶段,
/// 什么时候退出爆发阶段, 比如开场就是立即进入爆发, 有的副本就是 0s/150s 时进入爆发,
/// 30s/180s 退出爆发 第二层才是行为策略层"。第一层的输出只有一个布尔：
/// **现在在不在爆发窗里**。第二层（行为策略）在窗外天然不考虑放浪神/双 buff/猛者/纷乱。
/// </para>
///
/// <para>
/// **判据是"窗开着或是欠着的"，不是"周期相位到了"**
/// </para>
/// <para>
/// 第一版按队伍支援窗的相位（5~30 秒、120 秒一轮）实现，被 `--ai-run` 的 `timed-burst`
/// 阶段当场否掉：那个阶段在热键里关爆发 60 秒，解除时相位正落在窗与窗之间，
/// 于是"该恢复"变成了"再等 65 秒"，而那个阶段的长度只有 120 秒 ⇒ 一次都不恢复。
/// 场景化相位（0s/150s 进、30s/180s 退）当然存在，但它是**每个副本的时间轴事实**，
/// 属于 S5 的阶段图，不该在这里用一条全局周期假装知道。
/// </para>
/// <para>
/// 于是判据分成三条，按顺序判：
/// </para>
/// <list type="number">
/// <item>**身上挂着任何一条开关状态** ⇒ 窗在跑（正在爆发）。</item>
/// <item>**所有开关都在冷却里** ⇒ 窗关着（刚打完，没什么可交的）。</item>
/// <item>否则（有开关已经转好）⇒ 窗开着——**这就是"欠着的那一窗"**。
/// 这条让"关爆发一段时间后恢复"自然成立：解除后第一个 GCD 就能开窗，
/// 不需要等任何相位。</item>
/// </list>
///
/// <para>
/// **为什么第三条不会让开关变成 spam**：开关自己带 110~120 秒复唱，交完第一条立刻成立，
/// 窗随即关上，直到复唱好。所以"窗"的节奏天然等于开关的复唱周期，
/// 不需要再造一条 120 秒的相位。
/// </para>
/// </summary>
public static class BardBurstWindow
{
    /// <summary>
    /// 这一帧**允许交爆发开关**吗（开关层的唯一判据）。
    ///
    /// <para>
    /// 只看**自己身上的开关状态**与**开关的复唱**：不读队友 buff（包看不见队友），
    /// 不读队伍支援窗的相位（那是场景事实，不是决策事实）。
    /// </para>
    /// </summary>
    /// <param name="state">本帧投影出的规划状态。</param>
    public static bool IsOpen(in PlannerState state)
    {
        var statusLive = false;
        var anyReady = false;

        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var statusId = state.SelfStatuses[index].StatusId;
            if (statusId == 0 || BardBurstSwitches.IsSongStatus(statusId))
                continue;
            if (IsSwitchStatus(statusId))
            {
                statusLive = true;
                break;
            }
        }

        foreach (var spec in BardActionTable.Actions)
        {
            if (!BardBurstSwitches.IsSwitch(in spec))
                continue;
            if (IsReady(state, BardActionTable.GroupKeyOf(in spec)))
            {
                anyReady = true;
                break;
            }
        }

        return statusLive || anyReady;
    }

    /// <summary>这个状态 id 是不是某个开关挂上去的（名单从 <see cref="BardBurstSwitches"/> 派生，不另列 id）。</summary>
    /// <param name="statusId">状态 id。</param>
    public static bool IsSwitchStatus(uint statusId)
    {
        Span<uint> owned = stackalloc uint[4];
        foreach (var spec in BardActionTable.Actions)
        {
            if (!BardBurstSwitches.IsSwitch(in spec))
                continue;
            var count = BardBurstSwitches.StatusesOf(in spec, owned);
            for (var index = 0; index < count; index++)
            {
                if (owned[index] == statusId)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 这个开关现在转好了吗：没有复唱组槽位（内核不认识它）时按**已就绪**处理——
    /// 与"没报就是不拦"同一个极性，宁可让开关进候选，也别让读数缺失把爆发整段剪掉。
    /// </summary>
    private static bool IsReady(in PlannerState state, int groupKey)
    {
        for (var index = 0; index < state.RecastGroupCount; index++)
        {
            ref readonly var slot = ref state.RecastGroups[index];
            if (!slot.IsUsed || slot.GroupKey != groupKey)
                continue;
            return slot.HasCharge(state.NowMs);
        }

        return true;
    }
}
