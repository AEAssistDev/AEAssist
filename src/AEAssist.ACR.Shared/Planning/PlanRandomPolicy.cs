namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 纯机制遇到一个**还没被裁决**的随机判定时该怎么办
/// （<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.3）。
///
/// <para>
/// 两档的分工是**世界模型**与**规划求积**的分工，不是精度差别：
/// </para>
/// <list type="bullet">
/// <item><see cref="Explicit"/>：只用世界给出的 <see cref="PlanRandomOutcome"/>。
/// 没给就**停下来**并把分布交回去，绝不自作主张。世界、认证、任何"这条轨迹到底发生了什么"
/// 的口径都必须是这一档。</item>
/// <item><see cref="Quadrature"/>：规划侧对机会节点做的**确定性求积**——
/// 用低差异序列按概率加权，于是"一层诗心的期望"能被搜索读到一个确定的数。
/// 它是**求积**，不是世界模型：它给出的既不是"这次掷出了什么"，也不能被当成
/// "这台机器上会发生什么"的证据。这是 <c>PlanStochasticScenario</c> 那套"配对场景取平均"的
/// 单点版本。</item>
/// </list>
/// <para>
/// <b>为什么必须有第二档而不是让规划也停下来。</b>搜索每一层都要走完整段推进；
/// "遇到未裁决判定就返回"会让每一条候选在第一个歌边界处断掉，于是搜索看不到任何未来——
/// 那不是更严谨，那是把 §4.3 的"机会节点按概率加权"换成了"没有机会节点"。
/// </para>
/// </summary>
public enum PlanRandomPolicy : byte
{
    /// <summary>只用显式 outcome；没有就停下并交回分布。</summary>
    Explicit = 0,

    /// <summary>规划侧的低差异求积：按概率加权，不是采样，也不是世界模型。</summary>
    Quadrature = 1
}
