namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 纯机制遇到一个还没被裁决的随机判定时该怎么办。两档是世界模型与规划求积的分工，不是精度差别：
/// <see cref="Explicit"/> 只用世界给的 <see cref="PlanRandomOutcome"/>，没给就停下并交回分布；
/// <see cref="Quadrature"/> 是规划侧的确定性求积（按概率加权），给出的既不是"这次掷出了什么"，
/// 也不能当"这台机器上会发生什么"的证据。必须留第二档：让规划也停下会让每条候选在第一个歌边界断掉，
/// 搜索看不到任何未来——那不是更严谨，是把"机会节点按概率加权"换成了"没有机会节点"。
/// </summary>
public enum PlanRandomPolicy : byte
{
    /// <summary>只用显式 outcome；没有就停下并交回分布。</summary>
    Explicit = 0,

    /// <summary>规划侧的低差异求积：按概率加权，不是采样，也不是世界模型。</summary>
    Quadrature = 1,

    /// <summary>
    /// 按场景枚举的世界线裁决：把每个待裁决判定交给 <see cref="IPlanRandomSource"/>，由它按 <c>(seed, key)</c> 给确定结果；
    /// 没有来源时退回 <see cref="Quadrature"/>。
    ///
    /// <para>
    /// 与 Quadrature 的差别不是精度，而是算的是哪个量：那一档算"一条 <c>floor(n·p)</c> 轨迹"（14 次 80% 得 11 次），
    /// 这一档算"某一条具体世界线"（真期望 11.2）；线性收益下两者对得上，但资源上限、阈值档位、连击长度这些非线性处会系统性偏。
    /// 它不是世界：世界与认证口径必须是 <see cref="Explicit"/>；这一档是离线场景枚举，跑 N 条独立世界线再取平均，单跑一条只是样本。
    /// </para>
    /// </summary>
    Scenario = 2
}
