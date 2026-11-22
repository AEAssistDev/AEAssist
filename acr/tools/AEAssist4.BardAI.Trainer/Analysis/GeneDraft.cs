namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条模式分类出来的"基因草案"：种类 + 去重键 + 参数 + 注入面。
/// 同键的多条模式在 <see cref="GeneCandidateBuilder"/> 里并成一个候选。
/// </summary>
internal sealed record GeneDraft(
    string Key,
    GeneCandidateKind Kind,
    string Parameter,
    GeneWeaveOrder? Order,
    GeneScheduleEdit? Schedule);
