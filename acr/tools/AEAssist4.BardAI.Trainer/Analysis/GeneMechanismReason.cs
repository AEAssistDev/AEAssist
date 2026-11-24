namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>只能等机制的三种理由；判据是模式的两个族落在哪一对上，文案在报告渲染层。枚举不带文案。</summary>
internal enum GeneMechanismReason : byte
{
    /// <summary>一侧是 DoT：上毒/续毒与另一发 GCD 的取舍（窗尾 IJ 一类）。</summary>
    DotTrade = 0,

    /// <summary>一侧是 proc GCD：proc 保留与另一发 GCD 的取舍。</summary>
    ProcTrade = 1,

    /// <summary>其余 GCD 车道：选哪一发由估值排序决定。</summary>
    GcdOrdering = 2
}
