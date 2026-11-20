using System.Globalization;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// G3 原则账：候选在六条原则指标上不得比对手差。四条「浪费」越低越好，两条「爆发覆盖」里
/// 覆盖数越高越好、逐窗短缺越低越好（方向与 `brd-kpi-v1.md` 一致）。
///
/// <para>
/// 读数来自 <see cref="PrincipleReading"/>——同一次配对重放的账，不是 `eval kpi` 的合成场景。
/// 这样门与 G1/G2 看的是同一批副本，候选不能靠「在另一套场景里更漂亮」过门。
/// </para>
/// </summary>
internal static class PrincipleGate
{
    /// <summary>比较两侧总和；任何一项变差即拒，并指出是哪几项。</summary>
    public static PrincipleVerdict Judge(PrincipleReading challenger, PrincipleReading opponent)
    {
        var worse = new List<string>(6);
        if (challenger.ResourceWaste > opponent.ResourceWaste)
            worse.Add($"resource-waste {Delta(challenger.ResourceWaste, opponent.ResourceWaste)}");
        if (challenger.DotClipPerMin > opponent.DotClipPerMin)
            worse.Add($"dot-clip-per-min {Delta(challenger.DotClipPerMin, opponent.DotClipPerMin)}");
        if (challenger.WastedBurstMs > opponent.WastedBurstMs)
            worse.Add($"wasted-burst-ms {Delta(challenger.WastedBurstMs, opponent.WastedBurstMs)}");
        if (challenger.ControlViolations > opponent.ControlViolations)
            worse.Add($"control-violations {Delta(challenger.ControlViolations, opponent.ControlViolations)}");
        if (challenger.BurstCoveredGcds < opponent.BurstCoveredGcds)
            worse.Add($"burst-covered-gcds {Delta(challenger.BurstCoveredGcds, opponent.BurstCoveredGcds)}");
        if (challenger.BurstWindowShortfall > opponent.BurstWindowShortfall)
            worse.Add($"burst-window-actions {Delta(challenger.BurstWindowShortfall, opponent.BurstWindowShortfall)}");

        var passed = worse.Count == 0;
        var detail = passed
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"principles: not worse challenger=[{challenger.Describe()}] opponent=[{opponent.Describe()}]")
            : $"principles: worse {string.Join("; ", worse)} | "
                + $"challenger=[{challenger.Describe()}] opponent=[{opponent.Describe()}]";
        return new PrincipleVerdict(passed, detail);
    }

    private static string Delta(long challenger, long opponent) => string.Create(
        CultureInfo.InvariantCulture,
        $"{challenger - opponent:+0;-0;0} ({challenger} vs {opponent})");

    private static string Delta(double challenger, double opponent) => string.Create(
        CultureInfo.InvariantCulture,
        $"{challenger - opponent:+0.###;-0.###;0} ({challenger:0.###} vs {opponent:0.###})");
}

/// <summary>G3 的判决：`Passed` 为假时 <see cref="Detail"/> 列出每一件变差的指标。</summary>
internal sealed record PrincipleVerdict(bool Passed, string Detail);
