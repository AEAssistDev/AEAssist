namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条来源（动作或 DoT 状态）在基线与计划里的条数对比：用来看状态表把哪些动作挤掉了。
///
/// <para>
/// 只数条数，不数期望：期望的差额已经在别处按同一口径算过，这里回答的是"战术上换了什么"——
/// 比如计划里辉煌箭少打 30 发、毒少挂 8 次，读者一眼能对上映到哪条机制。
/// </para>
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
