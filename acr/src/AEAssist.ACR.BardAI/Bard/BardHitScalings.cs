using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>分段段数：一个动作在某个前提成立时打几段。</summary>
/// <para>世界侧在 <c>BardActionTable.BardHitScalings</c> 里声明同一张表，由 <c>SimulatedCombatWorld.ResolveHits</c> 逐动作取第一档成立的段数；
/// 内核侧由 <c>BardRewardModel.DirectRewardOf</c> 经 <c>HitsOf</c> 消费，于是「纷乱箭之下的辉煌箭打 3 段」如实进打分，不再恒等于 1 段。</para>
/// <para>表为什么在代码里而不在事实表里：<c>facts.json</c> 由 <c>facts-export</c> 从 <c>BardActionTable</c> 导出，但不含分段；
/// 塞进事实表要改导出器、codegen 模板、生成产物与 <c>factsHash</c>，不划算。两侧的分段表必须逐位一致。</para>
public static class BardHitScalings
{
    /// <summary>纷乱箭的状态 id。分段只在它挂着时成立。</summary>
    public const uint BarrageStatus = BardJobStatusIds.Barrage;

    /// <summary>纷乱箭让下一发单体武器技能打 3 段（客户端说明原文"发动时造成3次伤害"）。</summary>
    public const int BarrageHits = 3;

    /// <summary>一个动作在当帧打几段；缺省 1 段。</summary>
    /// <para>只管直线射击 / 辉煌箭那一对：AoE 的影噬箭 / 广域齐射在纷乱箭下是威力变 300 / 220、不是 3 段，
    /// 混成一条会让群怪循环凭空多出两倍段数。98 是 70 级以下的形态、7409 是 70 级以上的形态，两条都要认。</para>
    public static int HitsOf(in PlannerState state, int actionId)
    {
        if (actionId != StraightShot && actionId != RefulgentArrow)
            return 1;

        return BardMechanics.IndexOfSelfStatus(in state, BarrageStatus) >= 0 ? BarrageHits : 1;
    }

    /// <summary>直线射击（70 级以下的辉煌箭形态，未建替换边）。</summary>
    public const int StraightShot = (int)BardActionIds.StraightShot;

    /// <summary>辉煌箭（70 级以上的形态）。</summary>
    public const int RefulgentArrow = (int)BardActionIds.RefulgentArrow;
}
