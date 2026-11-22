namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// AoE 动作的处理口径：训练与重放里没有真正的多目标结算。
/// <see cref="SingleTargetUniform"/>：AoE 动作与单体动作一视同仁，每次施放只结算 1 个目标，进入候选域（默认，学习路径与重放均生效）；
/// <see cref="Excluded"/>：AoE 动作不进候选域，只用于复现已归档的另一种口径的读数。
/// </summary>
public enum AoeHandling
{
    /// <summary>AoE 按单体结算并进入候选域（默认）。</summary>
    SingleTargetUniform = 0,

    /// <summary>AoE 动作排除在候选域之外（旧行为）。</summary>
    Excluded = 1,
}
