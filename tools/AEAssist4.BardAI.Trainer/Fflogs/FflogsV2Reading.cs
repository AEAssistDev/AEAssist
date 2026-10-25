using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条**带证据等级**的读数：导入器把"这份 v2 数据到底读出了什么"逐条摊开给报告看，
/// 而不是只产出一份安静的 JSONL。`Kind` 是机器可读的短标签（`repertoire` / `hawks-eye` / ...），
/// `Detail` 是给人看的一句话（ASCII，控制台直接打）。
/// </summary>
/// <param name="Kind">短标签，报告里按它归组。</param>
/// <param name="Detail">一句话说明（含数字）。</param>
/// <param name="Evidence">这条读数的证据等级。</param>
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
