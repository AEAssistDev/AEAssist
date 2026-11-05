namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 切点：排序后参考序列的第 <see cref="RowIndex"/> 行（GCD 决策位），时刻 <see cref="TimeMs"/>，
/// 参考动作 <see cref="ActionId"/>，以及它被采样的原因 <see cref="Moment"/>。
/// </summary>
public sealed record LearnedLabelCut(int RowIndex, long TimeMs, long ActionId, LearnedLabelMoment Moment);
