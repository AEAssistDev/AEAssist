namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一组（一个集里的一场）的规模与自洽读数：几个副本、是否逐位相同、几个窗、出了几行、几行可咎责。
///
/// <para>
/// <paramref name="Deterministic"/> 为 false 时队列仍然只取第一份副本的读数——研究路径不替读者平均、
/// 也不合并，把"这组副本不一致"写在头里比给它一个看起来干净的数更重要。
/// </para>
/// </summary>
internal sealed record GapGroupCount(
    string Set,
    string Probe,
    string Scenario,
    int Replicas,
    bool Deterministic,
    long Windows,
    int Rows,
    int Actionable);
