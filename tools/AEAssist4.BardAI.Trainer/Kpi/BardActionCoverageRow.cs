namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条逐动作的冷却覆盖率读数：回答"这个技能在它本来能按的时候，有多少比例真的按下去了"。
///
/// <para>
/// 口径与用户给的验收式同形：<c>可用次数 = floor(有效时长 × 充能层数 / 复唱) + 充能层数</c>
/// （开场那一刻所有技能都是就绪的，所以 +层数），<c>空转比例 = 1 − 实际次数 / 可用次数</c>。
/// 纯 GCD 填充技能不进这张表：它们的"复唱"就是 GCD 本身，覆盖率没有信息量，填充质量由
/// 威力/GCD 读数负责。
/// </para>
/// <para>
/// <see cref="ReadyCappedMs"/> 是同一件事的时间口径：这一发处于"就绪但没按"的总毫秒数
/// （多充能技能 = 充能满格的时间）。它比计数口径更容易看清"是晚了半秒"还是"整段忘了"。
/// </para>
/// </summary>
/// <param name="Action">catalog 键（例如 <c>raging-strikes</c>）。</param>
/// <param name="Casts">本场实际提交次数。</param>
/// <param name="Opportunities">按复唱折算的可用次数（见类型注释的公式）。</param>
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

    /// <summary>就绪未按的时间占比（诊断用；分母是有效时长）。</summary>
    public double ReadyCappedShare => ActiveMs <= 0 ? 0d : (double)ReadyCappedMs / ActiveMs;
}
