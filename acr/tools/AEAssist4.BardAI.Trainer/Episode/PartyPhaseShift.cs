using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 队伍相位偏移：把队友的爆发窗与"队友给玩家的支援窗"一起平移，用来评"给定队伍相位哪一套起手最好"。
/// 只动两段起点，不动长度、倍数与周期；起点钳在 `[0, CycleMs - 时长]`，与
/// <see cref="TrainingPerturbation.ApplyPartyWindow"/> 同一条边界。
/// </summary>
public static class PartyPhaseShift
{
    /// <summary>把两段起点一起平移 <paramref name="shiftMs"/>；偏移为 0 时返回同一个值（默认路径逐位不变）。</summary>
    /// <param name="spec">世界当前的队伍抽象。</param>
    /// <param name="shiftMs">平移量（毫秒），正 = 队伍更晚开团辅。</param>
    public static SimulatedPartySpec Apply(SimulatedPartySpec spec, long shiftMs)
    {
        if (shiftMs == 0)
            return spec;

        var burstStart = ClampStart(spec.BurstStartMs + shiftMs, spec.CycleMs, spec.BurstDurationMs);
        var supportStart = ClampStart(spec.SupportStartMs + shiftMs, spec.CycleMs, spec.SupportDurationMs);
        if (burstStart == spec.BurstStartMs && supportStart == spec.SupportStartMs)
            return spec;

        return spec with { BurstStartMs = burstStart, SupportStartMs = supportStart };
    }

    // 起点落在 [0, cycle - duration]：负偏移不许把窗口推到周期之外。
    private static long ClampStart(long start, long cycleMs, long durationMs)
    {
        var latest = Math.Max(0, cycleMs - durationMs);
        return Math.Clamp(start, 0, latest);
    }
}
