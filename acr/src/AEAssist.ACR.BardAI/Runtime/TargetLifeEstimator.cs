using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>目标预计剩余寿命的来源。</summary>
public enum TargetLifeSource : byte
{
    /// <summary>没有可用证据；<see cref="TargetLifeEstimate.RemainingMs"/> 为 null。</summary>
    None = 0,

    Despawn = 1,

    HealthRate = 2,

    EarlierOfBoth = 3,
}

/// <summary>
/// 目标预计剩余寿命的一次估计。**估计不是真值**：`RemainingMs` 为 null 表示证据不足，
/// 消费方必须当作“不知道”，不能拿 0 或满血默认值代替。
/// </summary>
public readonly record struct TargetLifeEstimate(
    long? RemainingMs,
    float Confidence,
    TargetLifeSource Source)
{
    public bool IsKnown => RemainingMs is not null;
}

/// <summary>
/// **纯函数**目标寿命估计：把“时间轴说它什么时候消失”与“最近 N 秒掉血多快”折成同一个
/// `EstimatedRemainingLifeMs`，两者都有时取更早的。数据不足返回 <see cref="TargetLifeSource.None"/>，不猜。
/// 口径写死在这里：
/// <list type="number">
/// <item>**`despawnMs` 是上限，不是真值**：它来自 FFLogs 的首末观测或人工轴；HP 掉得更快时以 HP 为准。</item>
/// <item>**HP 外推只认可观测窗口内的净损失**：窗口短于 <see cref="MinimumHealthWindowMs"/>、HP 没掉、
/// 或没有最大 HP 时，HP 这条证据整个不成立（返回 null），不是“剩余无限”。</item>
/// <item>**HP 已经是 0**：剩余 0，置信度 1；这是唯一不需要窗口的 HP 结论。</item>
/// <item>**置信度只描述证据强度**：窗口越长越高（到 <see cref="FullConfidenceHealthWindowMs"/> 封顶），
/// 只有时间轴时 0.4，两者都有时略高于单条证据。它不参与定价，只给诊断与测试用。</item>
/// </list>
/// </summary>
public static class TargetLifeEstimator
{
    /// <summary>HP 外推需要的最短观测窗口：短于 2 秒的掉血速率噪声太大，不作为证据。</summary>
    public const long MinimumHealthWindowMs = 2_000;

    /// <summary>HP 外推置信度到满所需的观测窗口（10 秒）。</summary>
    public const long FullConfidenceHealthWindowMs = 10_000;

    /// <summary>
    /// **近期速率窗口**（4 秒）：爆发期掉血比平稳期快一个量级，只看 10 秒的平均速率会把
    /// "还有 40 秒"算得过于乐观。两条速率都算，**取更早的那个**（见 <see cref="Estimate"/> 的
    /// `recentHp`/`recentWindowMs`）——预测只能更保守，不能把将死的目标算成还早。
    /// </summary>
    public const long RecentHealthWindowMs = 4_000;

    /// <summary>只有时间轴 `despawnMs` 时的置信度。</summary>
    public const float DespawnConfidence = 0.4f;

    /// <param name="nowMs">当前战斗时刻（时间轴 t=0 = 战斗开始）。</param>
    /// <param name="despawnMs">时间轴的预计消失时刻；null = 没有这条证据。</param>
    /// <param name="currentHp">目标当前 HP；null = 读不到。</param>
    /// <param name="maxHp">目标最大 HP；null/0 = 读不到，HP 外推不成立。</param>
    /// <param name="earlierHp">观测窗口起点的 HP；null = 没有起点样本。</param>
    /// <param name="observedWindowMs">起点样本到当前帧的毫秒数。</param>
    /// <param name="recentHp">近期窗口（<see cref="RecentHealthWindowMs"/>）起点的 HP；null = 没有这条证据。</param>
    /// <param name="recentWindowMs">近期窗口起点到当前帧的毫秒数。</param>
    public static TargetLifeEstimate Estimate(
        long nowMs,
        long? despawnMs,
        uint? currentHp,
        uint? maxHp,
        uint? earlierHp,
        long observedWindowMs,
        uint? recentHp = null,
        long recentWindowMs = 0)
    {
        var despawnRemaining = despawnMs is { } despawn ? Math.Max(0L, despawn - nowMs) : (long?)null;
        var healthRemaining = EstimateFromHealth(currentHp, maxHp, earlierHp, observedWindowMs);

        // 近期速率：爆发期掉血更快时，这条会比 10 秒平均更早看出死亡；**取更早的**。
        var recentRemaining = EstimateFromHealth(currentHp, maxHp, recentHp, recentWindowMs);
        if (recentRemaining is { } recent && (healthRemaining is null || recent < healthRemaining))
            healthRemaining = recent;

        if (despawnRemaining is null && healthRemaining is null)
            return new TargetLifeEstimate(null, 0f, TargetLifeSource.None);

        var zeroHp = currentHp == 0;
        if (despawnRemaining is null)
        {
            return new TargetLifeEstimate(
                healthRemaining,
                zeroHp ? 1f : HealthConfidence(observedWindowMs),
                TargetLifeSource.HealthRate);
        }

        if (healthRemaining is null)
            return new TargetLifeEstimate(despawnRemaining, DespawnConfidence, TargetLifeSource.Despawn);

        var confidence = zeroHp
            ? 1f
            : Math.Min(1f, Math.Max(HealthConfidence(observedWindowMs), 0.6f) + 0.1f);
        return new TargetLifeEstimate(
            Math.Min(despawnRemaining.Value, healthRemaining.Value),
            confidence,
            TargetLifeSource.EarlierOfBoth);
    }

    // HP 外推：current / (损失 / 窗口) = current × 窗口 / 损失。
    // 不用 maxHp 算百分比：同一条式子约掉最大 HP，只有“HP 是绝对量”时才能直接用。
    private static long? EstimateFromHealth(
        uint? currentHp,
        uint? maxHp,
        uint? earlierHp,
        long observedWindowMs)
    {
        if (currentHp is not { } current || maxHp is not { } max || max == 0)
            return null;
        if (current == 0)
            return 0;

        if (earlierHp is not { } earlier || earlier <= current || observedWindowMs < MinimumHealthWindowMs)
            return null;

        // 用 ulong 做中间量，避免 current * window 在 32 位 HP 上溢出。
        var loss = (ulong)(earlier - current);
        var scaled = (ulong)current * (ulong)observedWindowMs;
        var remaining = scaled / loss;
        return remaining > long.MaxValue ? long.MaxValue : (long)remaining;
    }

    // 窗口越长越可信；2 秒刚够门槛时 0.5，10 秒到 1.0。
    private static float HealthConfidence(long observedWindowMs)
    {
        if (observedWindowMs < MinimumHealthWindowMs)
            return 0f;
        var span = FullConfidenceHealthWindowMs - MinimumHealthWindowMs;
        var progress = Math.Clamp(
            (observedWindowMs - MinimumHealthWindowMs) / (float)span, 0f, 1f);
        return 0.5f + (0.5f * progress);
    }
}

