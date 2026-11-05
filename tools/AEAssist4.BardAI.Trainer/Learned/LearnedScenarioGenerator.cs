using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 学习策略的训练场景生成器（计划 §4 D6；§3 H4 窗口偏移 / permitUntil 截断 / Forbidden 段；H5 fallback 比例）。
/// 纯函数：同一 seed 经 <see cref="LearnedScenarioRandom"/> 得到逐位相同的 <see cref="LearnedScenario"/>；
/// 不读真实时间轴（真实三份时间轴只作回归，不作训练分布）。
///
/// 参数表（下列常量即唯一定义处；时间单位毫秒，`U{a..b}` 为步长 1 s 的均匀整数，除非另注）：
/// | 项 | 取值 |
/// |---|---|
/// | 无轴 fallback（H5） | 25% 的场景 `UsesFallbackAxis = true` |
/// | 战斗长度 L | U{60..720} s（含短于两个 120 s 周期的场景） |
/// | 窗口起点偏移（H4） | U{-10..+10} s，步长 0.1 s，所有场景都有 |
/// | 目标数 | 50% 为 2，否则为 1（D6：1–2 个） |
/// | 主目标（DataId 1） | 75% 从 0 出现；否则出现 U{1..min(30, L-60)} s（上限保证存活 ≥60 s）；消失 = 战斗结束 |
/// | 主目标可选中区段 | 50% 无区段（整个存活期可选中）；否则一段 D∈U{20..60} s，起点 = 出现 + U{0..life-D} |
/// | 小怪（DataId 2，仅 2 目标） | 寿命 life∈U{10..200} s；有区段时 life=max(life,D)；life=min(life,L)；出现 U{0..L-life}；消失 = 出现 + life |
/// | 小怪可选中区段 | 50% 有一段 D∈U{20..60} s，起点 = 出现 + U{0..life-D}；否则整个存活期可选中 |
/// | DoT 黑名单（D6） | 2 目标时 50% 把小怪 DataId 2 列入黑名单；1 目标时为空 |
/// | Forbidden 段（H4，爆发禁开） | 个数 U{0..3}；每段长 U{10..30} s，起点 U{0..L-len}；按起点排序，与前段重叠则丢弃 |
/// | permitUntil 随机截断（H4） | 50% 完整已知（= L）；否则 KnownHorizon = U{60..L} s；策略只见起点 < KnownHorizon 的 Forbidden 段 |
/// | fallback 爆发起点（H5） | 仅 fallback 场景：固定 k·120 s（k≥0，起点 < L，**不加窗口偏移**）；团辅 [+5 s, +25 s) 由消费方按常量 <see cref="FallbackSupportStartMs"/>/<see cref="FallbackSupportEndMs"/> 放置 |
///
/// 抽取顺序即形状的一部分：改顺序等于换一套分布，必须同时更新测试与摘要。
/// </summary>
public static class LearnedScenarioGenerator
{
    /// <summary>fallback 场景比例（百分比，H5）。</summary>
    public const int FallbackPercent = 25;

    /// <summary>战斗长度下限（毫秒）：60 s，覆盖短于两个 120 s 周期的场景。</summary>
    public const long MinLengthMs = 60_000;

    /// <summary>战斗长度上限（毫秒）：720 s（12 分钟）。</summary>
    public const long MaxLengthMs = 720_000;

    /// <summary>离散步长（毫秒）：除窗口偏移外，所有时刻与时长都是 1 s 的整数倍。</summary>
    public const long StepMs = 1_000;

    /// <summary>窗口起点偏移的最大幅度（毫秒，±10 s，H4）。</summary>
    public const long MaxWindowOffsetMs = 10_000;

    /// <summary>窗口起点偏移的步长（毫秒，0.1 s）。</summary>
    public const long WindowOffsetStepMs = 100;

    /// <summary>fallback 的爆发周期（毫秒，H5：固定 120 s）。</summary>
    public const long CycleMs = 120_000;

    /// <summary>fallback 团辅起点相对爆发起点的偏移（毫秒，120k+5 s，与 `SimulatedPartySpec.Default` 一致）。</summary>
    public const long FallbackSupportStartMs = 5_000;

    /// <summary>fallback 团辅强化结束相对爆发起点的偏移（毫秒，120k+25 s）。</summary>
    public const long FallbackSupportEndMs = 25_000;

    /// <summary>出现双目标（两个 focus）的概率（百分比）。</summary>
    public const int SecondTargetPercent = 50;

    /// <summary>主目标 DataId（与训练跑道的 hostile 木桩同 id，见 `TrainingWorld`）。</summary>
    public const uint PrimaryDataId = 1;

    /// <summary>小怪 DataId（仅双目标场景出现）。</summary>
    public const uint SecondaryDataId = 2;

    /// <summary>主目标延迟出现的概率（百分比）；否则从 0 出现。</summary>
    public const int PrimarySpawnDelayedPercent = 25;

    /// <summary>主目标延迟出现的上限（毫秒）。</summary>
    public const long PrimarySpawnMaxMs = 30_000;

    /// <summary>主目标至少留给自己的存活时长（毫秒）：保证出现后仍有 ≥60 s 可打。</summary>
    public const long PrimaryMinLifeMs = 60_000;

    /// <summary>主目标带可选中区段的概率（百分比）。</summary>
    public const int PrimaryPartialTargetablePercent = 50;

    /// <summary>小怪寿命下限（毫秒）：10 s。</summary>
    public const long MinLifetimeMs = 10_000;

    /// <summary>小怪寿命上限（毫秒）：200 s。</summary>
    public const long MaxLifetimeMs = 200_000;

    /// <summary>可选中区段长度下限（毫秒）：20 s。</summary>
    public const long MinTargetableMs = 20_000;

    /// <summary>可选中区段长度上限（毫秒）：60 s。</summary>
    public const long MaxTargetableMs = 60_000;

    /// <summary>小怪带可选中区段的概率（百分比）。</summary>
    public const int SecondaryPartialTargetablePercent = 50;

    /// <summary>双目标时把小怪列入 DoT 黑名单的概率（百分比）。</summary>
    public const int BlacklistPercent = 50;

    /// <summary>Forbidden 段个数上限（抽取 0..此值）。</summary>
    public const int MaxForbiddenSegments = 3;

    /// <summary>Forbidden 段长度下限（毫秒）：10 s。</summary>
    public const long MinForbiddenMs = 10_000;

    /// <summary>Forbidden 段长度上限（毫秒）：30 s。</summary>
    public const long MaxForbiddenMs = 30_000;

    /// <summary>策略完整已知时间轴的概率（百分比）；否则 permitUntil 在随机点截断。</summary>
    public const int KnownHorizonFullPercent = 50;

    /// <summary>permitUntil 截断点的下限（毫秒）：60 s。</summary>
    public const long MinKnownHorizonMs = 60_000;

    /// <summary>
    /// 生成一场场景。确定性：同一 seed 逐位相同。
    /// 抽取顺序：fallback → 长度 → 窗口偏移 → 目标数 → 主目标 → （小怪）→ 黑名单 → Forbidden → permitUntil 截断 → fallback 爆发起点。
    /// </summary>
    /// <param name="seed">场景种子。</param>
    public static LearnedScenario Generate(ulong seed)
    {
        var rng = new LearnedScenarioRandom(seed);
        var usesFallback = rng.Percent(FallbackPercent);
        var lengthMs = rng.RangeStep(MinLengthMs, MaxLengthMs, StepMs);
        var windowOffsetMs = rng.RangeStep(-MaxWindowOffsetMs, MaxWindowOffsetMs, WindowOffsetStepMs);
        var twoTargets = rng.Percent(SecondTargetPercent);

        var targets = new List<LearnedScenarioTarget>(2) { BuildPrimary(rng, lengthMs) };
        if (twoTargets)
            targets.Add(BuildSecondary(rng, lengthMs));

        var blacklist = new List<uint>(1);
        if (twoTargets && rng.Percent(BlacklistPercent))
            blacklist.Add(SecondaryDataId);

        var forbidden = BuildForbidden(rng, lengthMs);

        var knownHorizonMs = rng.Percent(KnownHorizonFullPercent)
            ? lengthMs
            : rng.RangeStep(MinKnownHorizonMs, lengthMs, StepMs);

        var fallbackBursts = usesFallback ? BuildFallbackBursts(lengthMs) : new List<long>();

        return new LearnedScenario(
            seed,
            lengthMs,
            usesFallback,
            windowOffsetMs,
            knownHorizonMs,
            targets,
            blacklist,
            forbidden,
            fallbackBursts);
    }

    // 主目标：DataId 1，spawn 由参数表决定，消失 = 战斗结束（despawn null）。
    private static LearnedScenarioTarget BuildPrimary(LearnedScenarioRandom rng, long lengthMs)
    {
        var spawnMax = Math.Min(PrimarySpawnMaxMs, lengthMs - PrimaryMinLifeMs);
        var spawnMs = spawnMax >= StepMs && rng.Percent(PrimarySpawnDelayedPercent)
            ? rng.RangeStep(StepMs, spawnMax, StepMs)
            : 0L;
        var lifeMs = lengthMs - spawnMs;

        var targetable = new List<TimelineInterval>(1);
        if (rng.Percent(PrimaryPartialTargetablePercent))
        {
            var duration = rng.RangeStep(MinTargetableMs, MaxTargetableMs, StepMs);
            var start = spawnMs + rng.RangeStep(0, lifeMs - duration, StepMs);
            targetable.Add(new TimelineInterval(start, start + duration));
        }

        return new LearnedScenarioTarget("primary", PrimaryDataId, spawnMs, null, targetable);
    }

    // 小怪：DataId 2，寿命 10–200 s，且必须装得下可选中区段并不超过战斗长度。
    private static LearnedScenarioTarget BuildSecondary(LearnedScenarioRandom rng, long lengthMs)
    {
        var duration = rng.Percent(SecondaryPartialTargetablePercent)
            ? rng.RangeStep(MinTargetableMs, MaxTargetableMs, StepMs)
            : 0L;
        var lifeMs = rng.RangeStep(MinLifetimeMs, MaxLifetimeMs, StepMs);
        lifeMs = Math.Max(lifeMs, duration);
        lifeMs = Math.Min(lifeMs, lengthMs);
        var spawnMs = rng.RangeStep(0, lengthMs - lifeMs, StepMs);
        var despawnMs = spawnMs + lifeMs;

        var targetable = new List<TimelineInterval>(1);
        if (duration > 0)
        {
            var start = spawnMs + rng.RangeStep(0, lifeMs - duration, StepMs);
            targetable.Add(new TimelineInterval(start, start + duration));
        }

        return new LearnedScenarioTarget("minion", SecondaryDataId, spawnMs, despawnMs, targetable);
    }

    // Forbidden：个数 0..3，每段 10–30 s；按起点排序后丢弃与前段重叠的段，保证升序且互不重叠。
    private static List<(long StartMs, long EndMs)> BuildForbidden(LearnedScenarioRandom rng, long lengthMs)
    {
        var count = rng.Next(MaxForbiddenSegments + 1);
        var raw = new List<(long StartMs, long EndMs)>(count);
        for (var index = 0; index < count; index++)
        {
            var lengthOfSegment = rng.RangeStep(MinForbiddenMs, MaxForbiddenMs, StepMs);
            var start = rng.RangeStep(0, lengthMs - lengthOfSegment, StepMs);
            raw.Add((start, start + lengthOfSegment));
        }

        raw.Sort(static (left, right) => left.StartMs.CompareTo(right.StartMs));
        var result = new List<(long StartMs, long EndMs)>(raw.Count);
        foreach (var segment in raw)
        {
            if (result.Count == 0 || segment.StartMs >= result[^1].EndMs)
                result.Add(segment);
        }

        return result;
    }

    // fallback 爆发（H5）：固定 k·120 s，k 从 0 起，起点早于战斗结束。**不加窗口偏移**——
    // H4 的 ±10 s 只作用于非 fallback 的窗口起点（主代理裁定），fallback 的周期是固定的。
    private static List<long> BuildFallbackBursts(long lengthMs)
    {
        var starts = new List<long>();
        for (long cycle = 0; cycle * CycleMs < lengthMs; cycle++)
            starts.Add(cycle * CycleMs);

        return starts;
    }
}
