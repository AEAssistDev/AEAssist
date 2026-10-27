namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 执行反馈的五种边界：**提交 / 生效 / 确认 / 拒绝 / 超时**。契约把它们当成五种不同的事实，
/// 任何两种混同都会导致错误恢复（<c>docs/contracts/planner-v1.md</c> "时间与时钟"、
/// 计划 §9.3 的"三态不混同"）。
///
/// <para>
/// 为什么必须分开：本地确认晚到**不得**判机制失败，也**不得**触发重复补招。
/// 把"生效"与"确认"当成一件事，就会出现"没看到确认 → 以为没打出去 → 再补一发"，
/// 于是同一发技能被重复提交、资源被错误恢复。
/// </para>
/// </summary>
public enum PlanExecutionEdge : byte
{
    /// <summary>向宿主提交了请求。</summary>
    Submitted = 0,
    /// <summary>动作生效了（机制后果已发生）。</summary>
    Effective = 1,
    /// <summary>本地观测到确认。</summary>
    Confirmed = 2,
    /// <summary>宿主拒绝了请求。</summary>
    Rejected = 3,
    /// <summary>超时：无法确认到底发生没发生。</summary>
    TimedOut = 4
}
