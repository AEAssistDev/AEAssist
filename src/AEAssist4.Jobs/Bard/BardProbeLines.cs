using System.Text;
using AEAssist4.Jobs;

namespace AEAssist4.Jobs.Bard;

// 诗人专属的 `WORLD` 行片段：`songProc` / `muse` / `link` 的职业字段在这里拼；ABI 只留职业中立的原语。
// 输出是解析契约：`acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/WorldProbeBardLinesTests.cs` 逐字钉着这几行，
// 改字段名、分隔符或来源标签的取值集合就得同批改它、`docs/world-probe.md` 与 `tools/probe-report.ps1`。
public static class BardProbeLines
{
    // `songProc.source` 的相关性标签：归因到最近一发九天连箭 = `ea`；自上帧以来用过别的非 GCD 动作 = `trait`；
    // 其余 = `natural`。GCD 本身不产生诗心（只加灵魂之声），所以不让标签变成 `trait`。
    public static string SongProcSource(bool empyrealArrowAttributed, bool nonGcdUseSinceLastFrame) =>
        empyrealArrowAttributed ? "ea" : nonGcdUseSinceLastFrame ? "trait" : "natural";

    // `link.soulSource`：这次灵魂之声增量跟谁走。九天连箭 = `ea`；同帧诗心 +1 = `proc`；同帧有 GCD = `gcd`；
    // 其余 = `trait`。真机上"灵魂之声 +5 跟判定还是跟 GCD"就靠这一列分辨。
    public static string SoulSource(bool empyrealArrowAttributed, bool repertoireChanged, bool gcdUseSinceLastFrame) =>
        empyrealArrowAttributed ? "ea" : repertoireChanged ? "proc" : gcdUseSinceLastFrame ? "gcd" : "trait";

    // 一次诗心判定的前后读数。`checkIndex` 从这首歌唱起算 1、切歌归零，是"记到第几次诗心"；
    // `boundaryIndex` 才是这首歌第几个 3 秒窗（0 起）。`songElapsed` 与 `boundaryIndex` 用同一个时钟
    // （量谱的 `45 秒 − songRemain`），不是探针帧时刻。
    public static void AppendSongProc(
        StringBuilder builder,
        long songElapsedMs,
        int boundaryIndex,
        int checkIndex,
        byte repBefore,
        byte repAfter,
        byte soulBefore,
        byte soulAfter,
        string source)
    {
        JobProbeLines.Field(builder, "songElapsed", songElapsedMs);
        JobProbeLines.Field(builder, "boundaryIndex", boundaryIndex);
        JobProbeLines.Field(builder, "checkIndex", checkIndex);
        JobProbeLines.Field(builder, "repBefore", repBefore);
        JobProbeLines.Field(builder, "repAfter", repAfter);
        JobProbeLines.Field(builder, "soulBefore", soulBefore);
        JobProbeLines.Field(builder, "soulAfter", soulAfter);
        JobProbeLines.Field(builder, "source", source);
    }

    // 军神加护（Army's Muse）的读数。`museStacks`/`remainMs` 探针行上没有：Muse 层数存在
    // `BardGaugeModel` 内部，且切歌那刻诗心归零，所以窗口里的 `rep` 不是 Muse 层数。两个未知字段写 `-`；
    // `gcdDurationMs` 才是反推加速曲线的那一列。
    public static void AppendMuse(
        StringBuilder builder,
        byte repertoire,
        long? museStacks,
        long? remainMs,
        long? gcdDurationMs,
        string sourceSong,
        long songRemainMs)
    {
        JobProbeLines.Field(builder, "rep", repertoire);
        JobProbeLines.Field(builder, "museStacks", museStacks);
        JobProbeLines.Field(builder, "remainMs", remainMs);
        JobProbeLines.Field(builder, "gcdDurationMs", gcdDurationMs);
        JobProbeLines.Field(builder, "sourceSong", sourceSong);
        JobProbeLines.Field(builder, "songRemain", songRemainMs);
    }

    // `link` 的灵魂之声增量与来源（见 `SoulSource`）。
    public static void AppendLinkSoul(StringBuilder builder, int soulDelta, string soulSource)
    {
        JobProbeLines.Field(builder, "soulDelta", soulDelta);
        JobProbeLines.Field(builder, "soulSource", soulSource);
    }
}
