namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 状态字段的**来源**。三档不是"可信度"的三种说法，而是三条不同的信息来源，
/// 混淆它们会让"跨帧推断"伪装成"观测到的事实"（见 <c>docs/contracts/planner-v1.md</c> 的"状态"）。
///
/// <para>
/// <b>为什么 <see cref="Inferred"/> 是 0（而不是 <see cref="Observed"/>）</b>：
/// <c>default(PlanFactOrigin)</c> 必须是"最不可信"的那一档。若 0 是 <see cref="Observed"/>，
/// 那么一个从没被写过的字段（<c>default(PlannerState)</c> 里的槽位）会自称"观测到的"，
/// 与 <see cref="PlanFactConfidence.Unknown"/> 凑成 <c>(Observed, Unknown)</c>——
/// 而 <see cref="PlanFactStamp.Unknown"/> 是 <c>(Inferred, Unknown)</c>，于是"未知"有了两种编码，
/// 它们不相等，缓存键/相等判定会同时被两种写法命中。零值即未知，这一条必须是语言层面成立的。
/// </para>
/// </summary>
public enum PlanFactOrigin : byte
{
    /// <summary>跨帧推断出来的估计。**推断值必须能与观测值区分**，且不得用满时长冒充未知。</summary>
    Inferred = 0,
    /// <summary>从帧/执行历史直接观测到的事实（来源：宿主采样）。</summary>
    Observed = 1,
    /// <summary>本规划器自己提交并已确认生效的事实（来源：自己的动作效果）。</summary>
    Applied = 2
}
