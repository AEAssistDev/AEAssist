namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条模式 + 它的终态 + 它对应的基因草稿（`null` = 今天没有机制能表达它）。
///
/// <para>
/// 草稿在这里留住，是因为报告里两处都要它：覆盖不足那张表要写"再攒够条数就会变成哪种基因"，
/// 等机制那张表要区分"没有机制"与"只是条数不够"。重算一次分类会让两处有分叉的机会。
/// </para>
/// </summary>
internal sealed record GenePatternFate(GenePattern Pattern, GenePatternStatus Status, GeneDraft? Draft)
{
    /// <summary>这条模式是否可执行（有对应基因种类）。</summary>
    public bool Executable => Draft is not null;
}
