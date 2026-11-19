using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 副本轴的内容指纹：同样的 id 与同样的时间轴得到同样的哈希，改一个窗口就变。
///
/// <para>
/// 用途只有一个——把应对轴绑到它解出来的那份副本轴上。应对轴里记的是"第几毫秒开爆发"，
/// 副本轴一改窗口（比如标定修正了一个不可选中段），那份应对轴就该作废而不是继续按老节奏打。
/// 所以哈希覆盖**整份** `schedule` 段与 id，而不是只覆盖长度。
/// </para>
/// <para>
/// 规范化是手写的固定顺序文本，不依赖 JSON 序列化器的字段顺序与浮点格式：
/// 同一份轴在任何机器、任何运行时上都要哈希相同。
/// </para>
/// </summary>
public static class BardResponseHash
{
    /// <summary>算一份副本轴的哈希（十六进制小写，16 字符）。</summary>
    /// <param name="fightId">副本轴 id。</param>
    /// <param name="schedule">副本轴本体。</param>
    public static string Of(string fightId, TimelineSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(fightId);
        ArgumentNullException.ThrowIfNull(schedule);

        var builder = new StringBuilder(512);
        builder.Append("id=").Append(fightId).Append('\n');
        builder.Append("length=").Append(schedule.LengthMs.ToString(CultureInfo.InvariantCulture)).Append('\n');

        foreach (var segment in schedule.Segments)
        {
            builder.Append("segment=").Append(segment.StartMs.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(segment.EndMs.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(((byte)segment.Window).ToString(CultureInfo.InvariantCulture))
                .Append('\n');
        }

        foreach (var entry in schedule.DotBlacklist)
        {
            builder.Append("dotBlacklist=").Append(entry.DataId.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        foreach (var target in schedule.Targets)
        {
            builder.Append("target=").Append(target.Id).Append(',')
                .Append(target.DataId.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(((byte)target.Role).ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(target.SpawnMs.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(target.DespawnMs?.ToString(CultureInfo.InvariantCulture) ?? "-").Append('\n');
        }

        foreach (var window in schedule.BurstWindows)
        {
            builder.Append("burst=").Append(window.StartMs.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(window.EndMs.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(((byte)window.Mode).ToString(CultureInfo.InvariantCulture))
                .Append('\n');
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexStringLower(bytes.AsSpan(0, 8));
    }
}
