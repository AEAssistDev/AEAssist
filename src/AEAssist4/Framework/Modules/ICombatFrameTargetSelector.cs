using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.Modules;

// 框架在完整采样后、循环决策前调用的目标选择模块入口。
public interface ICombatFrameTargetSelector
{
    /// <summary>仅在框架线程调用。硬目标已切换且读回确认时返回 true；不得持有帧缓冲。</summary>
    bool TrySelectTarget(in CombatFrame frame, out ulong selectedObjectId);
    /// <summary>带当前 ACR 的只读群攻评估入口；未提供时使用通用排序。</summary>
    bool TrySelectTarget(in CombatFrame frame, IAoeTargetingProvider? aoe, long epoch, out ulong selectedObjectId) =>
        TrySelectTarget(frame, out selectedObjectId);
}
