namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 标签的状态采样时刻类型（计划 §5 第 2 步）：窗起点、歌结束、DoT 过阈、目标变化、随机帧。
/// 与 P0.5 的 <see cref="LearnedCeilingMomentKind"/> 不同：P2 把"歌结束 / DoT 过阈"作为独立类别。
/// </summary>
public enum LearnedLabelMoment
{
    /// <summary>窗起点：Raging Strikes 之后的第一个 GCD 决策位。</summary>
    WindowStart = 0,

    /// <summary>歌结束：歌开始 45 秒之后的第一个 GCD 决策位。</summary>
    SongEnd = 1,

    /// <summary>DoT 过阈：施加/刷新 DoT 的 GCD 决策位。</summary>
    DotThreshold = 2,

    /// <summary>目标变化：本 GCD 的目标与上一个 GCD 不同。</summary>
    TargetChange = 3,

    /// <summary>随机帧：从剩余 GCD 决策位中按固定种子抽取。</summary>
    Random = 4,
}
