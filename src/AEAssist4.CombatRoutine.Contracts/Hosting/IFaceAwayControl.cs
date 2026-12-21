namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 宿主背对控制接口：供 ACR 包或其他宿主能力调用方直接请求让本地玩家背对当前硬目标。
/// 只写朝向、不提交动作；持续时间单位为毫秒，0 立即停止。
/// </summary>
public interface IFaceAwayControl
{
    /// <summary>开启或延长背对当前硬目标；0 立即停止手动租约。返回是否受理。</summary>
    bool FaceAway(long durationMs = FrameworkHostCommands.FaceAwayDefaultDurationMs);

    /// <summary>立即停止手动背对租约；自动凝视处理不受影响。</summary>
    void StopFaceAway();

    /// <summary>当前是否存在背对效果（手动租约或自动凝视处理）。</summary>
    bool IsFaceAwayActive { get; }
}
