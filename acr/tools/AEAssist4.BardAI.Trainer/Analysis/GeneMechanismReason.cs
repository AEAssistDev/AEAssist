namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// "只能等机制"的理由分类：判据是模式的两个族落在哪一对上，渲染成中文的那一层在 markdown 里。
/// 分成枚举而不是字符串，是为了让数据层不带文案（文案只在报告渲染器里出现一次）。
/// </summary>
internal enum GeneMechanismReason : byte
{
    /// <summary>一侧是 DoT：上毒/续毒与另一发 GCD 的取舍（窗尾 IJ 一类）。</summary>
    DotTrade = 0,

    /// <summary>一侧是 proc GCD：proc 保留与另一发 GCD 的取舍。</summary>
    ProcTrade = 1,

    /// <summary>其余 GCD 车道：选哪一发由估值排序决定。</summary>
    GcdOrdering = 2
}
