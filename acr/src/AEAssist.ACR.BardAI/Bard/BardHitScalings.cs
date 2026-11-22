using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 分段段数：一个动作在某个前提成立时打**几段**。
///
/// <para>
/// 世界侧在 <c>SimulatedActionSpecs.BardHitScalings</c> 里声明同一张表
/// （`test/AEAssist4.Simulation/SimulatedActionSpec.cs`），由
/// <c>SimulatedCombatWorld.ResolveHits</c> 逐动作取第一档成立的段数。内核侧由
/// <c>BardRewardModel.DirectRewardOf</c> 经 <c>HitsOf</c> 消费：
/// "纷乱箭之下的辉煌箭打 3 段"如实进打分，不再恒等于"打 1 段"。
/// </para>
/// <para>
/// <b>历史</b>：早期奖励模型只读 <see cref="BardActionSpec.Potency"/>，同一发辉煌箭放在
/// 有/无 128 的状态里收益 <c>delta = 0</c>，"先打纷乱箭再打辉煌箭"永远排在 DoT 刷新之后。
/// 段数接进 <c>DirectRewardOf</c> 之后已消除，消费者端有断言覆盖
/// （见 <c>acr/src/AEAssist.ACR.BardAI/AGENTS.md</c> 的 L1 打分条目）。
/// </para>
/// <para>
/// <b>为什么表在代码里而不是在事实表里</b>：<c>facts.json</c> 今天由
/// <c>facts-export</c> 从 <c>SimulatedActionSpecs</c> 导出，但它导的是
/// `Potency/RecastMs/Charges/.../ConsumedStatuses` 这些字段，**不含分段**。
/// 把分段塞进事实表要改导出器、codegen 模板、生成产物与 `factsHash`，代价不划算。
/// 所以这里按"内核侧规则 + 世界侧对账"的方式写，两侧的分段表
/// 必须逐位一致。
/// </para>
/// </summary>
public static class BardHitScalings
{
    /// <summary>纷乱箭的状态 id。分段只在它挂着时成立。</summary>
    public const uint BarrageStatus = 128u;

    /// <summary>纷乱箭让下一发单体武器技能打 3 段（客户端说明原文"发动时造成3次伤害"）。</summary>
    public const int BarrageHits = 3;

    /// <summary>
    /// 一个动作在 <paramref name="state"/> 下打几段。缺省 1 段。
    ///
    /// <para>
    /// **只管"直线射击 / 辉煌箭"那一对**：AoE 的影噬箭 / 百首龙牙箭在纷乱箭下是**威力**变
    /// 300 / 220，不是 3 段（见世界侧的 `BardPotencyScalings`）。把两者混成一条会让群怪
    /// 循环凭空多出两倍段数——这一条世界侧的注释里也写着。
    /// </para>
    /// <para>
    /// 98 是 70 级以下的形态、7409 是 70 级以上的形态：两条都要认，低等级那一侧才成立。
    /// </para>
    /// </summary>
    public static int HitsOf(in PlannerState state, int actionId)
    {
        if (actionId != StraightShot && actionId != RefulgentArrow)
            return 1;

        return BardMechanics.IndexOfSelfStatus(in state, BarrageStatus) >= 0 ? BarrageHits : 1;
    }

    /// <summary>直线射击（70 级以下的辉煌箭形态，未建替换边）。</summary>
    public const int StraightShot = 98;

    /// <summary>辉煌箭（70 级以上的形态）。</summary>
    public const int RefulgentArrow = 7_409;
}
