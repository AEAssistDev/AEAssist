namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 三集口径的聚合读数（木桩 / 受限三场 / 窗口场）：被否的候选要靠它搬进
/// `negative-results.md`，所以口径必须与逐场数字同源，只是先按类加权汇总。
/// </summary>
internal sealed record GeneSceneClassDelta(string Name, double Baseline, double Gene, int Scenes)
{
    /// <summary>类内加权聚合的绝对变化。</summary>
    public double Delta => Gene - Baseline;

    /// <summary>类内加权聚合的相对变化。</summary>
    public double Percent => Baseline > 0 ? Delta / Baseline : double.NaN;
}
