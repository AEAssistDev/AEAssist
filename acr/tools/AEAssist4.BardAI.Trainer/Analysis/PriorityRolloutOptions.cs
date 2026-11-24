namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// receding-horizon 前瞻的配置：往前看几个 GCD、要不要 beam、每层分几支、哪些车道参与重解。
/// BeamWidth = 1 是"1 步前瞻 + 贪心续打"，大于 1 时续打那一段换成 beam。
/// </summary>
/// <param name="Horizon">前瞻的 GCD 拍数（含当帧那一拍）。</param>
/// <param name="BeamWidth">续打保留的序列数；1 表示纯贪心续打。</param>
/// <param name="BranchCount">beam 每拍从头节点展开的分支数。</param>
/// <param name="Lanes">参与重解的车道；默认只有 GCD（<c>--rollout-lanes=Gcd</c>）。</param>
internal sealed record PriorityRolloutOptions(
    int Horizon,
    int BeamWidth,
    int BranchCount,
    PriorityRolloutLanes Lanes = PriorityRolloutLanes.Gcd)
{
    /// <summary>升一档：同样的 horizon，续打换成宽 <paramref name="width"/> 的 beam。</summary>
    public static PriorityRolloutOptions Beam(int width) => new(8, width, 3);

    /// <summary>校验：horizon 至少 1 拍，beam 宽至少 1，分支数至少 1；车道原样带过。</summary>
    public PriorityRolloutOptions Normalize() => this with
    {
        Horizon = Math.Max(1, Horizon),
        BeamWidth = Math.Max(1, BeamWidth),
        BranchCount = Math.Max(1, BranchCount)
    };
}
