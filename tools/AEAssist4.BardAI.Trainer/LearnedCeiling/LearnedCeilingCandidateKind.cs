namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的候选类别：参考选择（基线）+ 四类手写邻域（K = 4）。
/// 没有学习策略可提供 top-K，这四类是能想到的离散邻域全集，所以 K 取 4。
/// </summary>
public enum LearnedCeilingCandidateKind
{
    /// <summary>参考选择：序列原样不动（基线）。</summary>
    Reference = 0,

    /// <summary>NONE：该 GCD 槽位空过（删除这一行，世界空转到下一行）。</summary>
    None = 1,

    /// <summary>延后一槽：与下一行交换动作，各自时刻保持不变。</summary>
    Delay = 2,

    /// <summary>换目标：DoT 施加行在 boss ↔ boss2 之间切换（仅当参考集含第二 boss 时可用）。</summary>
    Target = 3,

    /// <summary>时机微调：本行时刻后移，至多 500 ms，且不越过下一行。</summary>
    Timing = 4,
}
