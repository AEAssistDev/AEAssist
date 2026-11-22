namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个候选的配对验证结果：逐场读数、两臂的加权聚合、最差场次、三集口径与判定。
///
/// <para>
/// 判定只有两条同时成立才算接受：加权聚合不退化（`≥ 0`）且最差场次不退化（`≥ 0`）。
/// 两条都不许"取近似"：objective 是世界期望与威力算出来的确定值，同一条命令跑两次逐位相同。
/// </para>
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
    /// <summary>加权聚合的绝对变化。</summary>
    public double AggregateDelta => GeneAggregate - BaselineAggregate;

    /// <summary>加权聚合的相对变化。</summary>
    public double AggregatePercent => BaselineAggregate > 0 ? AggregateDelta / BaselineAggregate : double.NaN;

    /// <summary>判定是否成立（接受与否决都算成立；无效基因不算）。</summary>
    public bool Judged => !Inert;
}
