using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条带证据等级的读数：`Kind` 是机器标签（`repertoire` / `hawks-eye` …），`Detail` 是给人看的 ASCII 一行。
/// </summary>
public sealed record FflogsV2Reading(string Kind, string Detail, FflogsV2Evidence Evidence)
{
    /// <summary>证据等级的规范写法：`exact(cast)` / `exact(buff)` / `exact(gauge)` / `derived`。</summary>
    public string Label => Evidence switch
    {
        FflogsV2Evidence.ExactCast => "exact(cast)",
        FflogsV2Evidence.ExactBuff => "exact(buff)",
        FflogsV2Evidence.ExactGauge => "exact(gauge)",
        _ => "derived",
    };

    /// <summary>报告行：`kind=exact(buff) detail`。</summary>
    public string Describe() => string.Format(
        CultureInfo.InvariantCulture, "{0}={1} {2}", Kind, Label, Detail);
}
