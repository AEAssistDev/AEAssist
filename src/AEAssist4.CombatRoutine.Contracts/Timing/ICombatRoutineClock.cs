namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 宿主提供给 ACR 包的只读亚帧微秒单调时钟（用于分包搜索预算控制，不替代帧时间戳 <see cref="CombatFrameHeader.SampledAtMs"/>）；
/// 未注册时包侧须降级为按节点数封顶。
/// </summary>
public interface ICombatRoutineClock
{
    /// <summary>宿主启动以来经过的微秒。单调，不受系统时钟调整影响。</summary>
    long ElapsedMicroseconds { get; }
}
