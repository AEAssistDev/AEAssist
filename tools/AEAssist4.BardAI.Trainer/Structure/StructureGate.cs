namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// D6 的门限：0.3 % 噪声线、留出轴 ≤ 0.5 % 劣化、单配置墙钟 ≤ 20 秒。
/// **纯值**，报告与测试读同一份；命令只报告、不把门变成退出码（与 ceiling / utility 同一条纪律）。
/// </summary>
/// <param name="NoiseLine">训练族的相对增益必须**严格大于**它才算"出了噪声线"（0.003 = 0.3 %）。</param>
/// <param name="HoldoutDegradationLine">Selection / HeldOut 任一轴的相对劣化不得超过它（0.005 = 0.5 %）。</param>
/// <param name="WallClockLimitMs">评估一个配置的墙钟上限（20 秒）。</param>
internal readonly record struct StructureGateLimits(
    double NoiseLine,
    double HoldoutDegradationLine,
    long WallClockLimitMs)
{
    /// <summary>D6 计划写死的三道门。</summary>
    public static StructureGateLimits Default => new(0.003d, 0.005d, 20_000L);

    /// <summary>相对增益：`(candidate − incumbent) / incumbent`；incumbent ≤ 0 时按 0（没有可比的基准）。</summary>
    public static double RelativeGain(double candidate, double incumbent) =>
        incumbent > 0d ? (candidate - incumbent) / incumbent : 0d;
}

/// <summary>
/// 一次门判定的读数：**每个子条件都单独留一个布尔**，报告据此写出门的算术，而不是只写 PASS/FAIL。
/// 训练门（配对下界 / 噪声线 / 墙钟）在候选筛选时就判；留出轴（Selection / HeldOut）只在
/// 候选成为某个坐标的胜者时才算（见 <see cref="HoldoutChecked"/>）。
/// </summary>
internal readonly record struct StructureGateDecision(
    bool Pass,
    double RelativeGain,
    bool PairedSignificant,
    bool ClearsNoiseLine,
    bool WithinWallClock,
    bool HoldoutChecked,
    bool SelectionWithinTolerance,
    bool HeldOutWithinTolerance,
    IReadOnlyList<string> Reasons);


/// <summary>
/// D6 门算术的**唯一实现**（纯函数）：配对下界 &gt; 0、相对增益 &gt; 噪声线、墙钟 ≤ 上限，
/// 再由调用方补 Selection / HeldOut 两轴的劣化。
/// </summary>
internal static class StructureGate
{
    /// <summary>
    /// 判一次。`selectionGain` / `heldOutGain` 为 null = 还没查（只判训练门，用于坐标内的初筛）；
    /// 非 null 时必须两轴都 ≥ −<see cref="StructureGateLimits.HoldoutDegradationLine"/> 才算通过。
    /// </summary>
    internal static StructureGateDecision Decide(
        double pairedLower,
        double candidateAggregate,
        double incumbentAggregate,
        long wallClockMs,
        double? selectionGain,
        double? heldOutGain,
        in StructureGateLimits limits)
    {
        var relativeGain = StructureGateLimits.RelativeGain(candidateAggregate, incumbentAggregate);
        var pairedSignificant = pairedLower > 0d;
        var clearsNoiseLine = relativeGain > limits.NoiseLine;
        var withinWallClock = wallClockMs <= limits.WallClockLimitMs;
        var holdoutChecked = selectionGain is not null && heldOutGain is not null;
        var selectionWithin = selectionGain is not { } selection
                              || selection >= -limits.HoldoutDegradationLine;
        var heldOutWithin = heldOutGain is not { } heldOut
                            || heldOut >= -limits.HoldoutDegradationLine;

        var reasons = new List<string>(4);
        if (!pairedSignificant)
            reasons.Add("paired-lower-not-positive");
        if (!clearsNoiseLine)
            reasons.Add("below-noise-line");
        if (!withinWallClock)
            reasons.Add("wall-clock-over-limit");
        if (holdoutChecked && !selectionWithin)
            reasons.Add("selection-degradation");
        if (holdoutChecked && !heldOutWithin)
            reasons.Add("holdout-degradation");

        var pass = reasons.Count == 0;
        return new StructureGateDecision(
            pass,
            relativeGain,
            pairedSignificant,
            clearsNoiseLine,
            withinWallClock,
            holdoutChecked,
            selectionWithin,
            heldOutWithin,
            reasons);
    }

    /// <summary>"这一轮全部落在噪声线内"的判据：候选相对增益都没有严格越过噪声线。</summary>
    internal static bool IsNoiseOnly(double relativeGain, in StructureGateLimits limits) =>
        relativeGain <= limits.NoiseLine;
}
