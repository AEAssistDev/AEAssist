namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一格死亡场的无死亡孪生读数：同一 boss 轴、同一目标数、同一长度、同一运气脚本，只去掉死亡段。
///
/// <see cref="Objective"/> 与观察窗无关，按轴缓存后可给任意死亡时刻复用；
/// <see cref="WindowPotency"/> 按观察窗起点索引，每格取自己那一段 30 秒的基线威力。
/// <see cref="Failure"/> 非 null 或 <see cref="Objective"/> ≤ 0 时这一格标 `UNTESTED`：没量到不等于 0 损失，
/// 既不进 `loss mean` 也不进 `loss worst`，只在汇总里单独计数（口径见 `acr/docs/contracts/brd-fidelity-v1.md`）。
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
