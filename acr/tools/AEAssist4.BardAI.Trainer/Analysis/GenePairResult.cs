namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个候选的配对验证结果：逐场读数、两臂的加权聚合、最差场次、三集口径与判定。
/// 接受需要两条同时成立：加权聚合 ≥ 0 且最差场次 ≥ 0；objective 是确定值，同一条命令跑两次逐位相同。
/// </summary>
internal sealed record GenePairResult(
    IReadOnlyList<GeneSceneReading> Scenes,
    IReadOnlyList<GeneSceneClassDelta> Classes,
    double BaselineAggregate,
    double GeneAggregate,
    string WorstScene,
    double WorstDelta,
    int Applied,
    bool Inert,
    bool Accepted)
{
    public double AggregateDelta => GeneAggregate - BaselineAggregate;

    /// <summary>加权聚合的相对变化；基线 ≤ 0 时是 NaN。</summary>
    public double AggregatePercent => BaselineAggregate > 0 ? AggregateDelta / BaselineAggregate : double.NaN;

    /// <summary>判定是否成立（接受与否决都算成立；无效基因不算）。</summary>
    public bool Judged => !Inert;
}
