using System.Globalization;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 决策点的相位桶：**哪一首歌 × 相对团辅窗头的第几个 2.5 秒槽**（窗外单独一档）。
///
/// <para>
/// 桶键只用整数槽号与固定字符串，不用浮点秒：报告要逐字节可复现，而且同一个决策点不能因为
/// 舍入误差掉进隔壁桶。槽号从窗头算起：<c>slot=0</c> 是窗头那 2.5 秒，<c>slot=8</c> 是 20 秒窗的末尾
/// （第 8 槽通常只剩窗尾那一小段），窗外一律 <c>outside</c>。
/// </para>
/// </summary>
internal static class PriorityRegretPhase
{
    /// <summary>槽宽（毫秒）：20 秒团辅窗切成 8 个整槽。</summary>
    public const long SlotMs = 2_500;

    /// <summary>最大槽号（窗长 20 秒 = 8 槽，边界那一下归第 8 槽）。</summary>
    public const int MaxSlot = 8;

    /// <summary>窗外的写法。</summary>
    public const string Outside = "outside";

    /// <summary>桶键：<c>song=WM slot=3</c> / <c>song=none outside</c>。</summary>
    public static string Of(in SimulatedPartySpec party, long atMs, int song)
    {
        var label = SongLabel(song);
        var slot = SlotOf(in party, atMs);
        return slot < 0
            ? label + " " + Outside
            : label + " slot=" + slot.ToString(CultureInfo.InvariantCulture);
    }

    // 槽号：优先用绝对时刻表（party-follow 口径），否则按周期相位算。
    private static int SlotOf(in SimulatedPartySpec party, long atMs)
    {
        if (party.SupportWindows is { Count: > 0 } windows)
        {
            for (var index = 0; index < windows.Count; index++)
            {
                var window = windows[index];
                if (atMs < window.StartMs)
                    break;
                if (atMs < window.EndMs)
                    return SlotOfOffset(atMs - window.StartMs);
            }

            return -1;
        }

        if (party.CycleMs <= 0)
            return -1;

        var phase = atMs % party.CycleMs;
        if (phase < 0)
            phase += party.CycleMs;

        var start = party.SupportStartMs;
        var end = start + party.SupportDurationMs;
        return phase >= start && phase < end ? SlotOfOffset(phase - start) : -1;
    }

    private static int SlotOfOffset(long offsetMs)
    {
        var slot = (int)(offsetMs / SlotMs);
        return slot > MaxSlot ? MaxSlot : slot;
    }

    // 战歌标签：用契约枚举的数值（None/MagesBallad/ArmysPaeon/WanderersMinuet）。
    private static string SongLabel(int song) => song switch
    {
        1 => "song=MB",
        2 => "song=AP",
        3 => "song=WM",
        _ => "song=none"
    };
}
