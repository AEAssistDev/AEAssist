namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 包装器等价性对照的读数：装上 `weave-order` 包装器、参数为空（一次都不改口）时，
/// 每场读数是否与无基因臂逐位相同。
///
/// <para>
/// 这条对照是"包装器没在偷偷改生产语义"的唯一证据：它把 `Constraints`/`ConstraintProfile`
/// 与内层贪心都换成与生产默认同一个装配，如果两者不等价，那么后面所有 weave-order 候选的
/// 配对读数都不能归因给基因本身。
/// </para>
/// </summary>
internal sealed record GeneControlResult(int Scenes, int Differences, int Applied, bool Equivalent, string? Detail)
{
    /// <summary>没跑对照（例如场景表为空）时的占位读数。</summary>
    public static GeneControlResult Empty => new(0, 0, 0, false, null);
}
