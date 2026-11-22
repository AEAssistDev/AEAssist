using System.Text;
using AEAssist4.JobPack;

namespace AEAssist4.JobPack.Bard;

// 诗人专属的 `WORLD` 行片段：`songProc` / `muse` / `link` 的职业字段在这里拼。
//
// 诗人 token 表归本包，ABI 只留职业中立的原语（`Begin` / `Field` / `AppendGauge` /
// `AppendStatuses` / `AppendActionState` / `AppendCharges`）。输出是测试与训练脚本的解析契约：
// `acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/WorldProbeBardLinesTests.cs` 逐字钉着这几行，
// 改字段名、分隔符或来源标签的取值集合就得同批改它、`docs/world-probe.md` 与
// `tools/probe-report.ps1`（脚本按 `Kind` 通用解析，加取值不改 token 名时它不用动，但表要同步）。
public static class BardProbeLines
{
    // `songProc.source` 的**相关性标签**：这次诗心归因到最近一发九天连箭 = `ea`；自上帧以来用过别的
    // **非 GCD** 动作 = `trait`；其余 = `natural`。GCD 本身不产生诗心（它只加灵魂之声），所以 GCD
    // 不让这个标签变成 `trait`。探针看不到游戏内部"为什么加了一层诗心"，这里只写同帧发生了什么。
    public static string SongProcSource(bool empyrealArrowAttributed, bool nonGcdUseSinceLastFrame) =>
        empyrealArrowAttributed ? "ea" : nonGcdUseSinceLastFrame ? "trait" : "natural";

    // `link.soulSource`：这次灵魂之声增量跟谁走。九天连箭 = `ea`（放浪神/军神给诗心，贤者段不存层数
    // 但仍给 +5 灵魂之声）；同帧诗心 +1 = `proc`；同帧有 GCD = `gcd`；其余 = `trait`。
    // 真机上"灵魂之声 +5 到底跟判定还是跟 GCD"就靠这一列分辨。
    public static string SoulSource(bool empyrealArrowAttributed, bool repertoireChanged, bool gcdUseSinceLastFrame) =>
        empyrealArrowAttributed ? "ea" : repertoireChanged ? "proc" : gcdUseSinceLastFrame ? "gcd" : "trait";

    // 一次诗心判定的前后读数。`checkIndex` 从**这首歌唱起**算 1，切歌归零，它是"这条探针记到第几次诗心"
    // 的计数器，不是边界号；`boundaryIndex` 才是这首歌第几个 3 秒窗（0 起）；`songElapsed` 与
    // `boundaryIndex` 用同一个时钟——量谱写着的剩余时间（`45 秒 − songRemain`），不是探针的帧时刻。
    // 三者分开写的原因见 `BardProbeTracker.EmitSongProc`：相隔 123ms 的两条 songProc 看起来像
    // 同一条判定写了两遍，实际是相邻两个边界。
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

    // 军神加护（Army's Muse）的读数。**`museStacks`/`remainMs` 探针行上没有**：模拟器把 Muse 层数
    // 存在 `BardGaugeModel` 内部，切歌那一刻诗心会归零，所以窗口里的 `rep` 不是 Muse 层数。
    // 两个未知字段写 `-`；`gcdDurationMs` 才是反推加速曲线的那一列，`rep` 是当前歌的诗心。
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
