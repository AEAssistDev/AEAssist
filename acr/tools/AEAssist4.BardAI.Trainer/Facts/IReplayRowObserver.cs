using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 直接重放的逐行观察钩子（R 读数用）：只读地看世界，不改任何状态、不影响判定与时序。
/// </summary>
public interface IReplayRowObserver
{
    /// <summary>
    /// 一条已映射的施法行：世界已推进到 <paramref name="row"/> 的时刻、排队发已刷新，
    /// 还没有对该行调用 <c>TryUseAction</c>。实现方只能读取。
    /// </summary>
    void BeforeRow(SimulatedCombatWorld world, FflogsReferenceSequence.ActionRow row);
}
