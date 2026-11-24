namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// AoE 动作的处理口径：训练与重放里没有真正的多目标结算。
/// <see cref="SingleTargetUniform"/> = 按单体结算并进入候选域（默认）；<see cref="Excluded"/> = 不进候选域，只用于复现旧口径读数。
/// </summary>
public enum AoeHandling
{
    /// <summary>AoE 按单体结算并进入候选域（默认）。</summary>
    SingleTargetUniform = 0,

    /// <summary>AoE 动作排除在候选域之外（旧口径）。</summary>
    Excluded = 1,
}
