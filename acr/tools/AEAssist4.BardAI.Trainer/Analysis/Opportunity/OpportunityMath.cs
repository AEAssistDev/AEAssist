namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 结构性机会的算术：只做整数/有理数运算，不建世界、不读日志、不跑模拟。
/// <para>
/// 口径（lead 修正后的版本）：相邻两次施放的真实约束是相隔 <c>RecastMs</c>，不是 gcd(周期, 复唱)。
/// 所以先算一个周期能打几发（<see cref="OpportunityRow.CastsPerCycle"/>）与窗内基线
/// （<see cref="OpportunityRow.BaselineInWindow"/>，即均匀铺开时窗内的期望发数），再算「挑最好的相位」能塞进窗的
/// 发数（<see cref="OpportunityRow.BestInWindow"/>）。只有 <see cref="OpportunityRow.PhaseStable"/> 为真时，
/// 这个差才是可维持的收益；相位不稳时差值硬置 0——DoT（45 秒）就是靠这一条被判死的。
/// </para>
/// </summary>
internal static class OpportunityMath
{
    /// <summary>可测下限：三集 20 副本配对的中位半宽 0.38%，这里取保守的 3.8‰。</summary>
    public const decimal MeasurementFloorPermille = 3.8m;

    /// <summary>比值列（发数、窗内发数、Δ、威力）的小数位。</summary>
    public const int RatioDigits = 6;

    /// <summary>千分比列的小数位。</summary>
    public const int PermilleDigits = 4;

    /// <summary>相位稳定（复唱整除周期）：偏移一旦对齐就能自我维持。</summary>
    public const string WhyStablePhase = "stable-phase";

    /// <summary>相位漂移（复唱不整除周期）：落点会均匀铺满周期，稳定收益为 0。</summary>
    public const string WhyDriftingPhase = "drifting-phase";

    /// <summary>相位稳定但没有余量：最好相位与均匀铺开的期望一样多。</summary>
    public const string WhyNoHeadroom = "no-headroom";

    /// <summary>
    /// proc 门控动作的注记：复唱远短于窗长时，由复唱推出的发数只是供给上界，不是真实施放数。
    /// 例如诗心（复唱 1000ms）由歌判定给的 proc 门控，周期内不可能是 120 发。
    /// </summary>
    public const string ProcGatedNote =
        "recast is proc-gated; recast-derived cast count is an upper bound on supply, not actual casts";

    /// <summary>「复唱远短于窗长」的判据：复唱不超过窗长的四分之一。</summary>
    public const int ProcGatedRecastWindowFactor = 4;

    /// <summary>算一行。输入不合法（复唱/周期/窗长/分母非正、充能小于 1）直接抛，不悄悄给 0。</summary>
    public static OpportunityRow Evaluate(OpportunityInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.RecastMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(input), "RecastMs must be positive.");
        if (input.Charges < 1)
            throw new ArgumentOutOfRangeException(nameof(input), "Charges must be at least 1.");
        if (input.Potency < 0)
            throw new ArgumentOutOfRangeException(nameof(input), "Potency must not be negative.");
        if (input.CycleMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(input), "CycleMs must be positive.");
        if (input.WindowMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(input), "WindowMs must be positive.");
        if (input.CyclePotency <= 0)
            throw new ArgumentOutOfRangeException(nameof(input), "CyclePotency must be positive.");

        // 一个周期能打几发：有理数，不截断（DoT 45000 是 8/3 发/周期，不是 2 发）。
        var castsPerCycle = Fraction.Create(input.CycleMs, input.RecastMs);

        // 均匀铺开时窗内的期望发数 = 发数/周期 × 窗长/周期。
        var baselineInWindow = castsPerCycle * Fraction.Create(input.WindowMs, input.CycleMs);

        // 硬闸：只有复唱整除周期，相位才可能长期钉在同一个偏移上。
        var phaseStable = input.CycleMs % input.RecastMs == 0;

        // 挑最好的偏移时窗内能塞几发；再与「一周期能打几发」取 cap。
        var bestInWindow = BestInWindow(
            input.Charges,
            input.WindowMs,
            input.RecastMs,
            castsPerCycle.Floor());

        var deltaPerCycle = ComputeDelta(phaseStable, bestInWindow, baselineInWindow);
        var grossPotencyPerCycle = deltaPerCycle * Fraction.FromDecimal(input.Potency);

        // 千分比：Δ 威力 / 周期总威力 × 1000。先算精确分数再落成小数，阈值比较用精确值。
        var permille = grossPotencyPerCycle * 1000 / Fraction.FromDecimal(input.CyclePotency);
        var floor = Fraction.FromDecimal(MeasurementFloorPermille);

        // 复唱远短于窗长且动作靠 proc/量谱门控时，复唱推出的发数只是供给上界；数字不改，只加注记。
        var procGatedNote = input.ProcGated
            && input.RecastMs <= input.WindowMs / ProcGatedRecastWindowFactor
                ? ProcGatedNote
                : null;

        return new OpportunityRow(
            input.Resource,
            input.Kind,
            input.RecastMs,
            input.Charges,
            input.Potency,
            phaseStable,
            castsPerCycle.ToDecimal(RatioDigits),
            baselineInWindow.ToDecimal(RatioDigits),
            bestInWindow,
            deltaPerCycle.ToDecimal(RatioDigits),
            grossPotencyPerCycle.ToDecimal(RatioDigits),
            permille.ToDecimal(PermilleDigits),
            permille.CompareTo(floor) < 0,
            WhyOf(phaseStable, deltaPerCycle),
            input.Members ?? [input.Resource],
            procGatedNote);
    }

    /// <summary>
    /// 最好相位下窗内能塞的发数。
    /// <para>
    /// 单层：<c>1 + ⌊(窗长−1)/复唱⌋</c>（第一发落在窗头后 0..复唱−1 的任一偏移）。
    /// 多层：<c>充能数 + ⌊窗长/复唱⌋</c>（进窗带着满层，窗内复唱还会再长）。
    /// 两者都与 <c>⌊周期/复唱⌋</c> 取 min：一个周期就这么多发，窗内不可能更多。
    /// </para>
    /// <para>
    /// 注意：<see cref="BestInWindow"/> 是「挑最好的偏移」，不是「随便哪个偏移」。均匀密集（例如 15 秒复唱）
    /// 只说明每个窗都能落一发，不代表每窗固定两发；两发要靠对齐。
    /// </para>
    /// </summary>
    public static int BestInWindow(int charges, long windowMs, long recastMs, long castsPerCycleFloor)
    {
        if (recastMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(recastMs), "RecastMs must be positive.");
        if (windowMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(windowMs), "WindowMs must be positive.");
        if (charges < 1)
            throw new ArgumentOutOfRangeException(nameof(charges), "Charges must be at least 1.");

        var candidate = charges <= 1
            ? 1 + (windowMs - 1) / recastMs
            : charges + windowMs / recastMs;
        return (int)Math.Min(Math.Max(0, castsPerCycleFloor), candidate);
    }

    /// <summary>
    /// Δ/周期 = max(0, 最好相位 − 均匀基线)；相位不稳定时硬置 0（落点会轮换，挑不出长期偏移）。
    /// </summary>
    public static Fraction ComputeDelta(bool phaseStable, int bestInWindow, Fraction baselineInWindow)
    {
        if (!phaseStable)
            return Fraction.Zero;

        var gain = Fraction.Create(bestInWindow, 1) - baselineInWindow;
        return gain.CompareTo(Fraction.Zero) < 0 ? Fraction.Zero : gain;
    }

    private static string WhyOf(bool phaseStable, Fraction deltaPerCycle)
    {
        if (!phaseStable)
            return WhyDriftingPhase;
        return deltaPerCycle.IsZero ? WhyNoHeadroom : WhyStablePhase;
    }
}
