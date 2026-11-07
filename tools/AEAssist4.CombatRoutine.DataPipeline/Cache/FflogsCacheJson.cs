using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Cache;

/// <summary>
/// v2 缓存的 JSON 取值原语：只认字面类型，类型不符一律当「没有这个字段」。
/// 不抛异常给取字段的调用方——缺字段是数据形状问题，由调用方决定是记 unknown 还是记坏数据。
/// </summary>
public static class FflogsCacheJson
{
    /// <summary>字符串字段；非字符串或缺字段返回 null。</summary>
    public static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    /// <summary>int 字段；非数字或超出 int 范围返回 null。</summary>
    public static int? ReadInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number)
            return null;
        return element.TryGetInt32(out var value) ? value : null;
    }

    /// <summary>long 字段；允许以 double 形式出现（大 object id），超出 long 范围返回 null。</summary>
    public static long? ReadLong(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number)
            return null;
        if (element.TryGetInt64(out var value))
            return value;
        return element.TryGetDouble(out var number) && number >= long.MinValue && number <= long.MaxValue
            ? (long)number
            : null;
    }

    /// <summary>uint 字段；非数字或超出 uint 范围返回 null。</summary>
    public static uint? ReadUInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number)
            return null;
        return element.TryGetUInt32(out var value) ? value : null;
    }

    /// <summary>double 字段；非数字返回 null。</summary>
    public static double? ReadDouble(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number)
            return null;
        return element.TryGetDouble(out var value) ? value : null;
    }

    /// <summary>bool 字段；非 bool 返回 null。</summary>
    public static bool? ReadBool(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element))
            return null;
        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    /// <summary>把毫秒时间戳折算到 100ms 桶（身份校验用；向下取整，负数也向下）。</summary>
    public static long FloorDiv100(long value) =>
        value >= 0 ? value / 100 : -((-value + 99) / 100);
}
