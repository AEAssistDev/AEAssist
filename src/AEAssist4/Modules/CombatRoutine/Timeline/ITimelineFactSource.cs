using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 时间轴条件能读到的"ACR 声明的命名事实"来源。实现方是宿主侧的
/// <see cref="RotationFactStore"/>；抽这一层是为了让时间轴模块不必认识那个实现（也好让测试塞假件）。
/// </summary>
public interface ITimelineFactSource
{
    /// <summary>按名字取事实值；这个名字没写过的帧返回 false（求值那边会判成 Unknown，不是 False）。</summary>
    bool TryGetFact(string name, out TimelineValue value);
}
