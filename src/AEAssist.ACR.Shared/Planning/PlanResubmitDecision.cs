namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// "能不能再提交一次同一个动作"的回答。**五种边界各自产生不同的答案**，这正是它们必须分开的原因。
/// </summary>
public enum PlanResubmitDecision : byte
{
    /// <summary>可以提交（没有在途的同一动作）。</summary>
    Allowed = 0,
    /// <summary>拒绝：同一动作已经在途，重复提交会打成两发。</summary>
    BlockedByInFlight = 1,
    /// <summary>拒绝：同一动作刚确认过，它已经真的打出去了。</summary>
    BlockedByConfirmed = 2,
    /// <summary>允许，但必须先把旧的标为作废（超时后无从判断，只能显式重试而不是偷偷再发）。</summary>
    AllowedAfterTimeoutRetry = 3,
    /// <summary>允许（宿主明确拒绝了上一次，重试是合理的）。</summary>
    AllowedAfterRejection = 4
}
