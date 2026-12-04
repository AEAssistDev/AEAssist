using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 三场诊断场景的取法：`free` / `lindwurm` 直接取 <see cref="EpisodeScenarios.Selection"/> 里那两场（与 `eval`
/// 逐位同源），第三场按真机那一场的形状定制。
/// <para>真机形状（`Output/Release/Log/AEAssist4/Log-2026112600.log`）：DoT 在窗头前约 5.5 秒挂上
/// （`stormbite 66658` / `caustic-bite 69063`，窗头 72153），支援窗长 20 秒、周期 120 秒。这里把那场搬成
/// 「支援窗起点 66.658 秒、时长 150 秒」的一局：DoT 在拉到一半时挂上、峰值那一段全是 ×1.0 的快照、
/// 下一次自然续期落在窗外。</para>
/// </summary>
internal static class DotRefreshScenarios
{
    internal const string FreeName = "free";

    internal const string LindwurmName = "lindwurm";

    internal const string RealShapeName = "real-shape";

    /// <summary>
    /// 真机形状那一场的支援窗起点（绝对毫秒）：取日志里窗头 72153 减去 5.5 秒的 DoT 落点再对齐到 GCD 槽，
    /// 让「窗内第一跳」仍然是窗外挂上的那两条 DoT。
    /// </summary>
    internal const long RealShapePartyWindowStartMs = 72_153;

    /// <summary>真机形状那一场把开怪放到窗头前 9 秒：起手的 DoT 落在窗头前、快照吃不到团辅。</summary>
    internal const long RealShapeCountdownMs = 66_500;

    private static readonly string[] AllNames = [FreeName, LindwurmName, RealShapeName];

    /// <summary>三场都支持的名字（顺序固定：报告与控制台按这个顺序出）。</summary>
    internal static IReadOnlyList<string> Names => AllNames;

    /// <summary>按名字造场景；<paramref name="burstStartGcd"/> 只用于把真机形状的窗头对到同一个绝对时刻。</summary>
    internal static long? CountdownMsFor(string name) => name == RealShapeName ? RealShapeCountdownMs : null;

    internal static EpisodeScenario Resolve(string name, byte burstStartGcd) => name switch
    {
        FreeName => FromSelection(FreeName),
        LindwurmName => FromSelection(LindwurmName),
        RealShapeName => new EpisodeScenario(
            RealShapeName,
            DurationMs: 150_000,
            PartySupportStartShiftMs: RealShapePartyWindowStartMs - (burstStartGcd * BardJobFacts.GcdSlotMs)),
        _ => throw new ArgumentException($"Unknown scenario '{name}'."),
    };

    /// <summary>
    /// 这一场策略侧该用的支援窗起点：真机形状用定制的绝对时刻，其余两场与 `eval` 同源
    /// （<see cref="EpisodePolicyOptions.ToPolicyOptions"/> 的 `BurstStartGcd × 2500`）。
    /// </summary>
    internal static long PartyWindowStartMsOf(EpisodeScenario scenario, EpisodeOptions episode) =>
        scenario.Name == RealShapeName
            ? RealShapePartyWindowStartMs
            : episode.BurstStartGcd * BardJobFacts.GcdSlotMs;

    private static EpisodeScenario FromSelection(string name)
    {
        foreach (var scenario in EpisodeScenarios.Selection())
            if (string.Equals(scenario.Name, name, StringComparison.Ordinal))
                return scenario;
        throw new InvalidDataException($"Scenario '{name}' is missing from EpisodeScenarios.Selection().");
    }
}
