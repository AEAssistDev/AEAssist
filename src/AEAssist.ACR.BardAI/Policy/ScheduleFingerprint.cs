using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist.ACR.BardAI.Policy;

/// <summary>
/// 排班面的**指纹**：把 <see cref="SchedulePlan"/> 的排班项与 <see cref="BardPolicyParameters"/>
/// 的两个容差拼成一行无歧义文本，取 SHA-256（小写十六进制）。
///
/// <para>
/// 报告里带它，是为了回答"这次读数用的是哪一版排班"：排班项改了而读数没变、或读数变了却不知道
/// 排班动过没有，都不该靠人记。指纹只覆盖**可调面**，不覆盖动作表与收益算术——那两处的版本
/// 由 `formulaHash` 与包版本各自负责，混在一起会让"改了排班"和"改了事实表"看起来一样。
/// </para>
/// <para>
/// 文本形状是"每项一行、字段用空格分隔、行尾 `\n`"，数值一律用不变文化。它不要求好看，
/// 只要求同一份排班在任何机器、任何区域设置下拼出同一串字节。
/// </para>
/// </summary>
public static class ScheduleFingerprint
{
    /// <summary>生产出厂排班（<see cref="SchedulePlan.Default"/> + <see cref="BardPolicyParameters.Default"/>）的指纹。</summary>
    public static string ProductionDefault { get; } = Of(SchedulePlan.Default, BardPolicyParameters.Default);

    /// <summary>算一份排班的指纹。</summary>
    /// <param name="plan">排班表；null 视同 <see cref="SchedulePlan.Empty"/>（与 <see cref="BardScheduler"/> 的兜底一致）。</param>
    /// <param name="parameters">两个排班容差；null 视同 <see cref="BardPolicyParameters.Default"/>。</param>
    public static string Of(SchedulePlan? plan, BardPolicyParameters? parameters)
    {
        var text = CanonicalText(plan, parameters);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexStringLower(bytes);
    }

    /// <summary>指纹覆盖的原文（诊断与测试用：两个指纹不同时，先看这里差在哪一行）。</summary>
    /// <param name="plan">排班表；null 视同 <see cref="SchedulePlan.Empty"/>。</param>
    /// <param name="parameters">两个排班容差；null 视同 <see cref="BardPolicyParameters.Default"/>。</param>
    public static string CanonicalText(SchedulePlan? plan, BardPolicyParameters? parameters)
    {
        plan ??= SchedulePlan.Empty;
        parameters ??= BardPolicyParameters.Default;

        var builder = new StringBuilder();
        builder.Append("schedule-v2\n");

        foreach (var step in plan.SongAxis)
            builder.Append("song ").Append(step.ActionId).Append(' ').Append(step.CutLeadMs).Append('\n');

        foreach (var step in plan.BurstHead)
        {
            builder.Append("burst ").Append(step.ActionId).Append(' ')
                .Append(step.GcdOffset).Append(' ')
                .Append(step.GcdOffsetWhenHeadUnweavable?.ToString(CultureInfo.InvariantCulture) ?? "-")
                .Append('\n');
        }

        if (plan.ApexHold is { } apex)
        {
            builder.Append("apex ")
                .Append(apex.ActionId).Append(' ')
                .Append(apex.RagingRemainingAtLeastMs).Append(' ')
                .Append(apex.RagingCooldownBelowMs).Append(' ')
                .Append(apex.RagingRemainingAtLeastMsWhenHeadUnweavable?.ToString(CultureInfo.InvariantCulture) ?? "-").Append(' ')
                .Append(apex.RagingCooldownBelowMsWhenHeadUnweavable?.ToString(CultureInfo.InvariantCulture) ?? "-")
                .Append('\n');
        }

        builder.Append("song-cut-weave-lead ").Append(parameters.SongCutWeaveLeadMs).Append('\n');
        builder.Append("burst-step-skip-grace ").Append(parameters.BurstStepSkipGraceMs).Append('\n');

        foreach (var step in plan.BurstHeadHold)
            builder.Append("head-hold ").Append(step.ActionId).Append('\n');

        return builder.ToString();
    }
}
