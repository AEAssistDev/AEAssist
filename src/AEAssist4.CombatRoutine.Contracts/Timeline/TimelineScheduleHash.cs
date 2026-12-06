using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 副本轴的内容指纹（职业无关）：同样的副本轴得到同样的哈希，改一个窗口就变。
///
/// <para>
/// 用途是把任意职业的应对轴载荷绑到它所对应的副本轴上：副本轴修改窗口后哈希即变，
/// 加载方与消费方据此拒绝错配的应对轴。规范化采用固定顺序文本，不依赖 JSON 序列化器实现。
/// </para>
/// </summary>
public static class TimelineScheduleHash
{
    /// <summary>计算一份副本轴的内容哈希（十六进制小写，16 字符）。</summary>
    /// <param name="schedule">副本轴本体。</param>
    public static string Of(TimelineSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        var builder = new StringBuilder(512);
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
