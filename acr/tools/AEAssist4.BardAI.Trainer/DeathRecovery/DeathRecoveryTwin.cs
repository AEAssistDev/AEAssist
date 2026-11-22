namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一格死亡场的**无死亡孪生**读数（T7）：同一 boss 轴、同一目标数、同一长度、同一运气脚本，
/// 只把死亡段去掉跑出来的那一场。
///
/// <para>
/// 两个读数各管一件事：
/// <list type="bullet">
/// <item><description><see cref="Objective"/> = `EpisodeResult.ObjectiveValue`
///（<c>WeightedPotency / max(1, ActiveMs) × 120000</c>），只与"这一场打了多少、被强制闲置多久"有关，
/// 与观察窗无关，所以按轴缓存后可以给任意死亡时刻复用；</description></item>
/// <item><description><see cref="WindowPotency"/> 按观察窗起点索引：默认矩阵每格只观察一个窗，
/// 扩展矩阵把同一轴的全部窗一次性喂给孪生那一场，于是每格仍拿到**自己那一段 30 秒**的基线威力，
/// 不必为了一个窗再跑一场。</description></item>
/// </list>
/// </para>
///
/// <para>
/// <see cref="Failure"/> 非 null 或 <see cref="Objective"/> ≤ 0 时这一格标 <c>UNTESTED</c>：
/// 孪生跑不起来（世界/轴不认这个组合、或整场没有可计威力的活跃时间），这一格就不进任何结论。
/// 口径沿用 `acr/docs/contracts/brd-fidelity-v1.md` 的 `UNTESTED`：**没量到不等于 0 损失**，
/// 所以它既不进 `loss mean` 也不进 `loss worst`，只在汇总里单独计数。
/// </para>
/// </summary>
internal sealed class DeathRecoveryTwin
{
    /// <summary>孪生的目标值（`EpisodeResult.ObjectiveValue`）；null = 没跑起来。</summary>
    internal double? Objective { get; init; }

    /// <summary>观察窗起点 → 那一段 30 秒的原始威力（无死亡基线）。</summary>
    internal IReadOnlyDictionary<long, double> WindowPotency { get; init; } =
        new Dictionary<long, double>();

    /// <summary>跑不起来的原因（ASCII）；null = 跑起来了。</summary>
    internal string? Failure { get; init; }

    /// <summary>这一份孪生能不能用来算损失。</summary>
    internal bool Usable => Failure is null && Objective is { } value && value > 0d;

    /// <summary>取某个观察窗起点的基线威力；没观察过这个窗时是 0（报告里写 n/a）。</summary>
    /// <param name="windowStartMs">观察窗起点（= 复活边）。</param>
    internal double PotencyAt(long windowStartMs) =>
        WindowPotency.TryGetValue(windowStartMs, out var potency) ? potency : 0d;
}
