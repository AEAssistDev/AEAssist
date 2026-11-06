using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L1 的一个候选：目录动作 + 落到具体目标上的规划动作 + 当前收益。
///
/// <para>
/// <see cref="Gain"/> 是**即时精确收益**（直伤 + DoT 剩余跳伤差值），不是搜索的累计回报；
/// <see cref="IsFire"/> 的候选 Gain 恒为 0——L2 点着的组按"必须打"处理，不参与收益比较，
/// 组内顺序由 <see cref="Ordinal"/>（<see cref="BardAction"/> 的序号）决定。
/// </para>
/// </summary>
public readonly struct GreedyCandidate
{
    /// <summary>构造一个候选。</summary>
    public GreedyCandidate(BardAction catalog, in PlanAction action, float gain, bool isFire, int coverage = 1)
    {
        Catalog = catalog;
        Action = action;
        Gain = gain;
        IsFire = isFire;
        Coverage = coverage;
    }

    /// <summary>包目录里的动作（唯一能交给宿主的身份）。</summary>
    public BardAction Catalog { get; }

    /// <summary>带目标的规划动作（<c>IsLegal</c> 与提交都用它）。</summary>
    public PlanAction Action { get; }

    /// <summary>即时精确收益；Fire 候选为 0。群体技能已按 <see cref="Coverage"/> 放大。</summary>
    public float Gain { get; }

    /// <summary>这一发是否被 L2 点着（必须打）。</summary>
    public bool IsFire { get; }

    /// <summary>
    /// 群体技能以这条候选的目标为圆心能打到几个（含目标自己）；单体动作与"没算过"都是 1。
    /// 只用于诊断与影子对照——收益里已经乘过它，选择层不再看。
    /// </summary>
    public int Coverage { get; }

    /// <summary>目录序号：并列时的确定性次序，也是"组内谁先打"的唯一依据。</summary>
    public int Ordinal => (int)Catalog;
}

