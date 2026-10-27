namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 在途动作的状态机状态。**提交、生效、确认、拒绝、超时分开记账**（计划 §9.3），
/// 任何一个阶段都不许被另一个冒充。
/// </summary>
public enum PlanInFlightState : byte
{
    /// <summary>槽位为空。</summary>
    None = 0,
    /// <summary>已提交、尚未生效（宿主接受了，效果还没发生）。</summary>
    Submitted = 1,
    /// <summary>已生效、尚未确认（效果发生了，本地还没看到确认）。</summary>
    Effective = 2,
    /// <summary>已确认（本地观测到了效果）。</summary>
    Confirmed = 3,
    /// <summary>被宿主拒绝。</summary>
    Rejected = 4,
    /// <summary>超时：无法确认是否发生。</summary>
    TimedOut = 5
}
