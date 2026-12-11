using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.Simulation;

/// <summary>
/// 队伍剖面指纹：将 <see cref="SimulatedPartySpec"/> 的 9 个字段及可选支援窗按固定顺序拼接为规范文本后取 SHA-256（小写十六进制），
/// 与策略侧排班指纹配合标识评估基准；任一字段或顺序变更即不可与既有读数直接对比。
/// 协议版本 <c>profile-v2</c>：浮点使用 <c>"R"</c> + 不变文化格式化，确保跨平台位模式一致。
/// </summary>
public static class ProfileFingerprint
{
    /// <summary>出厂剖面的指纹（<see cref="SimulatedPartySpec.Default"/>）。</summary>
    public static string Default { get; } = Of(SimulatedPartySpec.Default);

    /// <summary>按九个字段的固定顺序拼文本后取 SHA-256；空文本不可能（首行固定）。</summary>
    public static string Of(SimulatedPartySpec spec)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalText(spec)));
        return Convert.ToHexStringLower(digest);
    }

    /// <summary>
    /// 指纹的规范文本。首行是协议版本，之后每行一个字段：<c>名字 值</c>。
    /// 与 <c>ScheduleFingerprint.CanonicalText</c> 同一种形状，方便两段指纹对差时逐行读。
    /// </summary>
    public static string CanonicalText(SimulatedPartySpec spec)
    {
        var text = new StringBuilder(256);
        text.Append("profile-v2\n");
        AppendFloat(text, "dps-ratio", spec.DpsRatio);
        AppendFloat(text, "reference-player-dps", spec.ReferencePlayerDps);
        AppendLong(text, "cycle-ms", spec.CycleMs);
        AppendLong(text, "burst-start-ms", spec.BurstStartMs);
        AppendLong(text, "burst-duration-ms", spec.BurstDurationMs);
        AppendFloat(text, "burst-factor", spec.BurstFactor);
        AppendLong(text, "support-start-ms", spec.SupportStartMs);
        AppendLong(text, "support-duration-ms", spec.SupportDurationMs);
        AppendFloat(text, "support-factor", spec.SupportFactor);
        // 非周期支援窗（party-follow）进指纹：同一份 spec 的表顺序即协议的一部分，
        // 换个顺序就是另一杆尺子（世界按顺序比对，不做合并）。
        var windows = spec.SupportWindows;
        AppendLong(text, "support-window-count", windows?.Count ?? 0);
        if (windows is not null)
        {
            for (var index = 0; index < windows.Count; index++)
            {
                AppendLong(text, "support-window-start-ms", windows[index].StartMs);
                AppendLong(text, "support-window-end-ms", windows[index].EndMs);
            }
        }

        return text.ToString();
    }

    private static void AppendFloat(StringBuilder text, string name, float value) =>
        text.Append(name)
            .Append(' ')
            .Append(value.ToString("R", CultureInfo.InvariantCulture))
            .Append('\n');

    private static void AppendLong(StringBuilder text, string name, long value) =>
        text.Append(name)
            .Append(' ')
            .Append(value.ToString(CultureInfo.InvariantCulture))
            .Append('\n');
}
