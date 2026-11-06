namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// AoE 动作的处理口径（用户裁定：暂时按单体处理）。
/// <see cref="SingleTargetUniform"/>：AoE 动作与单体动作一视同仁，每次施放只结算 1 个目标，进入候选域（默认，学习路径与重放均生效）；
/// <see cref="Excluded"/>：旧口径（P1 π₀ 时的排除），AoE 动作不进候选域，用于复现 π₀ 旧读数。
/// </summary>
public enum AoeHandling
{
    /// <summary>AoE 按单体结算并进入候选域（默认）。</summary>
    SingleTargetUniform = 0,

    /// <summary>AoE 动作排除在候选域之外（旧行为）。</summary>
    Excluded = 1,
}
