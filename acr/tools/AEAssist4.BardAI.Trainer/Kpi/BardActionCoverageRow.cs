namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条逐动作的冷却覆盖率读数：技能本来能按时，实际按下去的比例。
/// 可用次数 = floor(有效时长 × 充能层数 / 复唱) + 充能层数（开场全部就绪），空转比例 = 1 − 实际次数 / 可用次数。
/// 纯 GCD 填充技能不进这张表（它们的复唱就是 GCD 本身）。
/// </summary>
/// <param name="Action">catalog 键（例如 <c>raging-strikes</c>）。</param>
/// <param name="Casts">本场实际提交次数。</param>
/// <param name="Opportunities">按复唱折算的可用次数。</param>
/// <param name="ActiveMs">有效时长（扣被迫空转），两个分母共用。</param>
/// <param name="ReadyCappedMs">就绪未按的累计毫秒。</param>
/// <param name="IdleShare">空转比例 = 1 − Casts / Opportunities，夹在 0..1。</param>
public readonly record struct BardActionCoverageRow(
    string Action,
    int Casts,
    double Opportunities,
    long ActiveMs,
    long ReadyCappedMs,
    double IdleShare)
{
    /// <summary>覆盖率 = 1 − 空转比例。</summary>
    public double Coverage => 1d - IdleShare;
}
