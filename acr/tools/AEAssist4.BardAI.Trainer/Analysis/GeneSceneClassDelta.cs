namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 三集口径（木桩 / 受限三场 / 窗口场）的加权聚合读数；口径与逐场数字同源，被否的候选靠它搬进
/// `negative-results.md`。
/// </summary>
internal sealed record GeneSceneClassDelta(string Name, double Baseline, double Gene, int Scenes)
{
    public double Delta => Gene - Baseline;

    public double Percent => Baseline > 0 ? Delta / Baseline : double.NaN;
}
