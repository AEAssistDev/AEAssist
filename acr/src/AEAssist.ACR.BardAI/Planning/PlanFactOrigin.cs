namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 状态字段的来源。三档不是可信度的三种说法，而是三条不同的信息来源，混淆会让"跨帧推断"伪装成观测事实。
/// <see cref="Inferred"/> 必须是 0：零值即未知，这一条要在语言层面成立——若 0 是 <see cref="Observed"/>，
/// 一个从没被写过的字段会自称"观测到的"，与 <see cref="PlanFactConfidence.Unknown"/> 凑成
/// <c>(Observed, Unknown)</c>，而 <see cref="PlanFactStamp.Unknown"/> 是 <c>(Inferred, Unknown)</c>，
/// 于是"未知"有了两种编码，缓存键与相等判定会被两种写法各命中一次。
/// </summary>
public enum PlanFactOrigin : byte
{
    /// <summary>跨帧推断出来的估计。推断值必须能与观测值区分，且不得用满时长冒充未知。</summary>
    Inferred = 0,
    /// <summary>从帧/执行历史直接观测到的事实（来源：宿主采样）。</summary>
    Observed = 1,
    /// <summary>本规划器自己提交并已确认生效的事实（来源：自己的动作效果）。</summary>
    Applied = 2
}
