namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条模式在多个视野长度上的对照：视野拉长后它还在不在、悔值还剩多少。
///
/// <para>
/// 这是"这条模式是真取舍还是 horizon 伪影"的判据：模型只把 DoT 存量截到视野内，
/// 视野越短，"重解看到的价值"越多地来自视野内还能吃到的那几跳，长视野下仍然存在的模式才不是伪影。
/// </para>
/// </summary>
internal sealed record GeneHorizonRow(string Key, IReadOnlyList<GeneHorizonPoint> Points)
{
    /// <summary>在给定视野上的读数。</summary>
    public GeneHorizonPoint At(int horizon)
    {
        foreach (var point in Points)
        {
            if (point.Horizon == horizon)
                return point;
        }

        return new GeneHorizonPoint(horizon, 0, double.NaN);
    }
}
