namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个采样状态（计划 §5 第 1–2 步）：集名、parse 排名、切点行下标与时刻、时刻类型、<c>float[55]</c> 特征（<see cref="Learned.LearnedFeatureVector.FeatureCount"/>，含 48–54 未读指示）。
/// </summary>
public sealed record LearnedLabelStateSample(
    string Set,
    int Rank,
    int RowIndex,
    long CutMs,
    LearnedLabelMoment Moment,
    float[] Features);
