namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条逐决策点后悔值：同一套模型在同一状态上给贪心选择与重解最优各打一次分，两侧同一把尺才能相减。
/// 期望用 <see cref="double.NaN"/> 表示"这一侧模型给不出分"（贪心没出手或贪心动作不可评），这类条目只计条数，
/// 不进平均/最大/总 regret——把"没测到"写成 0 等于伪造读数。
/// </summary>
internal sealed record PriorityRegretEntry(
    long AtMs,
    string Lane,
    string Family,
    string Phase,
    uint GreedyActionId,
    string GreedyKey,
    uint BestActionId,
    string BestKey,
    double GreedyExpected,
    double BestExpected)
{
    /// <summary>两侧都有模型分时才算可评；任一侧是 NaN 就不可评。</summary>
    public bool Scored => !double.IsNaN(GreedyExpected) && !double.IsNaN(BestExpected);

    /// <summary>后悔值 = 重解最优期望 − 贪心期望；同尺相减，可评时恒应 ≥ −ε，不可评时为 NaN。</summary>
    public double Regret => Scored ? BestExpected - GreedyExpected : double.NaN;

    /// <summary>决策类型 = 车道 + 动作族（如 <c>gcd/damage</c>）。</summary>
    public string Type => Lane + "/" + Family;

    /// <summary>聚合桶键 = 决策类型 + 相位桶（如 <c>ogcd/buff song=WM slot=3</c>）。</summary>
    public string Bucket => Type + " " + Phase;
}
