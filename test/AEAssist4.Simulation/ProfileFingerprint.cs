using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.Simulation;

/// <summary>
/// 队伍剖面指纹：把 <see cref="SimulatedPartySpec"/> 的九个字段（外加可选的支援窗表）按固定顺序拼成
/// 规范文本，再取 SHA-256（小写十六进制）。读数要回答"这一跑用的是哪把尺子"：
/// 排班指纹（<c>ScheduleFingerprint</c>）管策略那一侧，剖面指纹管队友/支援这一侧。
/// 任何字段一改就是换了一杆尺子，历史读数不可直接比较（<c>design.md</c> §21.5）。
///
/// **协议版本 <c>profile-v2</c>**（2026-11-20，G3 换代）：末段新增
/// <c>support-window-count</c> 与逐窗的 <c>support-window-start-ms</c> / <c>support-window-end-ms</c>。
/// 出厂剖面（周期支援窗、表为空）的行为与 G2 逐位相同，但指纹文本变了 —— 已发布读数要按新指纹重新登记。
///
/// 浮点用 <c>"R"</c> + 不变文化：同一个 <see cref="float"/> 的位模式在任何机器上都得到同一串文本；
/// 字段名与顺序是文本协议的一部分，改名字或改顺序同样算换指纹。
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
