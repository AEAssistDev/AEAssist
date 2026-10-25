namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 指标方向：<see cref="Higher"/> = 越大越好，<see cref="Lower"/> = 越小越好，
/// <see cref="Report"/> = 只报读数、不判优劣（例如分项拆解的 <c>resource-waste</c>）。
/// 方向不参与计算，只给报告与将来的相对门槛（A7）判"劣化"用。
/// </summary>
public enum BardKpiDirection
{
    /// <summary>越大越好（覆盖率、对齐占比、窗内 GCD 数）。</summary>
    Higher,

    /// <summary>越小越好（空转、裁剪、浪费、违规）。</summary>
    Lower,

    /// <summary>只报读数，不设单一方向（分项资源浪费）。</summary>
    Report,
}
