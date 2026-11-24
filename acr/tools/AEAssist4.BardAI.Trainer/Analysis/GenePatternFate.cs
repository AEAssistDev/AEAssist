namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条模式 + 它的终态 + 它对应的基因草稿（`null` = 今天没有机制能表达它）。草稿留在这里，
/// 是为了让「覆盖不足」与「等机制」两张表共用同一份分类结果。
/// </summary>
internal sealed record GenePatternFate(GenePattern Pattern, GenePatternStatus Status, GeneDraft? Draft)
{
    /// <summary>这条模式是否可执行（有对应基因种类）。</summary>
    public bool Executable => Draft is not null;
}
