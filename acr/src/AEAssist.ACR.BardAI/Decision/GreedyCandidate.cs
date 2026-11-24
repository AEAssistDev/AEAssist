using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 一个候选：目录动作 + 落到具体目标上的规划动作 + 当前收益。
///
/// <para>
/// <see cref="Gain"/> 是**即时精确收益**（直伤 + DoT 剩余跳伤差值），不是搜索的累计回报。
/// 候选没有"必须打"标记：谁先打只由收益与 <see cref="Ordinal"/> 决定，
/// 显式计划（策略提供者给出的动作）走导入路径，不再借候选域表达。
/// </para>
/// </summary>
public readonly struct GreedyCandidate
{
    /// <summary>构造一个候选。</summary>
    public GreedyCandidate(BardAction catalog, in PlanAction action, float gain, int coverage = 1)
    {
        Catalog = catalog;
        Action = action;
        Gain = gain;
        Coverage = coverage;
    }

    /// <summary>包目录里的动作（唯一能交给宿主的身份）。</summary>
    public BardAction Catalog { get; }

    /// <summary>带目标的规划动作（<c>IsLegal</c> 与提交都用它）。</summary>
    public PlanAction Action { get; }

    /// <summary>即时精确收益；AoE 技能已按 <see cref="Coverage"/> 放大。</summary>
    public float Gain { get; }

    /// <summary>
    /// AoE 技能以这条候选的目标为圆心能打到几个（含目标自己）；单体动作与"没算过"都是 1。
    /// 只用于诊断——收益里已经乘过它，选择层不再看。
    /// </summary>
    public int Coverage { get; }

    /// <summary>目录序号：并列时的确定性次序。</summary>
    public int Ordinal => (int)Catalog;
}
