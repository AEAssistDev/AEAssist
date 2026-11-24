namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条来源（动作或 DoT 状态）在基线与计划里的条数对比：期望差额在别处按同一口径算，这里只回答"战术上换了什么"。
/// </summary>
internal sealed record PrioritySourceDelta(
    // 来源键：动作 key，DoT 记 `status:{id}`。
    string Source,
    // 基线那一把的条数。
    int Baseline,
    // 计划那一把的条数。
    int Planned)
{
    /// <summary>计划相对基线的条数变化。</summary>
    public int Delta => Planned - Baseline;
}
