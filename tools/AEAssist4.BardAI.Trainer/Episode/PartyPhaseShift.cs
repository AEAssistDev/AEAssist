using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 队伍相位偏移：把队友的爆发窗与"队友给玩家的支援窗"一起挪，用来回答"不同队伍什么时候开团辅"。
///
/// <para>
/// 用户 2026-11-10 的口径：不同起手（2G / 3G / 4G）是**为不同队伍准备的**——有的队伍第 2 个 GCD
/// 就吃到增益，有的第 3 个、第 4 个。所以"哪一套起手最好"没有全局答案，只有"给定队伍相位哪一套最好"。
/// 世界默认只声明一份相位（每 120 秒的第 5–30 秒队友爆发、第 5–25 秒支援），本类把它按需平移，
/// 于是同一份策略可以在多个队伍相位下各评一次。
/// </para>
/// <para>
/// 只动两段的起点，不动长度、倍数与周期；起点钳在 `[0, CycleMs - 长度]`，与
/// <see cref="TrainingPerturbation.ApplyPartyWindow"/> 同一条边界。
/// </para>
/// </summary>
public static class PartyPhaseShift
{
    /// <summary>
    /// 把两段窗口的起点一起平移 <paramref name="shiftMs"/>。偏移为 0 时返回同一个值
    /// （调用方据此保持默认路径逐位不变）。
    /// </summary>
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
