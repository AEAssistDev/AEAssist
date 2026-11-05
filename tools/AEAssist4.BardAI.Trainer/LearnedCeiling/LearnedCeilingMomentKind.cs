namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的结构性时刻类别（状态的采样来源）。全部由参考序列里的动作 id 与目标代理，不读资源阈值。
/// </summary>
public enum LearnedCeilingMomentKind
{
    /// <summary>窗起点：Raging Strikes（101）之后的第一个 GCD 决策位。</summary>
    WindowStart = 0,

    /// <summary>歌切换：歌曲开始（114 / 116 / 3559）之后的第一个 GCD 决策位。</summary>
    SongChange = 1,

    /// <summary>IJ 前：Iron Jaws（3560）之前的最后一个 GCD 决策位。</summary>
    BeforeIronJaws = 2,

    /// <summary>DoT 施加/刷新：施加 DoT 的 GCD 决策位（<see cref="DirectWorldReplay.AppliesDot"/>）。</summary>
    DotApply = 3,

    /// <summary>目标切换：本 GCD 的目标与上一个 GCD 不同。</summary>
    TargetChange = 4,

    /// <summary>随机帧：从全部 GCD 决策位中按种子抽取。</summary>
    Random = 5,
}
