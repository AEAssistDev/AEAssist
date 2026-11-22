namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条逐决策点后悔值：同一套模型在同一状态上给贪心选择与重解最优各打一次分。
///
/// <para>
/// **两把尺子必须是一把**：贪心的期望只能用模型自己算（<see cref="GreedyExpected"/> 来自
/// <c>Score</c>），不能拿生产 <c>GreedyCandidate.Gain</c> 混进来——那是另一套口径，相减没有意义。
/// </para>
/// <para>
/// 期望用 <see cref="double.NaN"/> 表示"这一侧模型给不出分"：贪心没出手（<see cref="GreedyActionId"/> 为 0）
/// 或贪心动作在模型里不可评，都落在这里。这类条目只计条数，不进平均/最大/总 regret，
/// 更不写 0——把"没测到"记成"测得恰好相等"等于伪造读数。
/// </para>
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

    /// <summary>贪心有没有真的选出动作（false = 贪心选择"这一格不动"，期望是空转分）。</summary>
    public bool GreedyChose => GreedyActionId != 0;

    /// <summary>贪心出手了，但它选的动作在模型里给不出分（不在候选里 / 模型判它不合法）。</summary>
    public bool GreedyUnscored => GreedyActionId != 0 && double.IsNaN(GreedyExpected);
}
