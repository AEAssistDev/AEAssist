namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>时间轴值种类。JSON 只表达得了这五种。</summary>
public enum TimelineValueKind : byte
{
    /// <summary>布尔。</summary>
    Bool,
    /// <summary>64 位整数。</summary>
    Int64,
    /// <summary>有限双精度浮点。</summary>
    FiniteDouble,
    /// <summary>UTF-8 字符串。</summary>
    Utf8String,
    /// <summary>时长（毫秒，非负）。</summary>
    DurationMs
}

/// <summary>时间轴变量值（封闭的联合值，见 <see cref="Kind"/> 与各分量）。</summary>
public readonly struct TimelineValue
{
    private TimelineValue(TimelineValueKind kind, bool boolValue = false, long int64Value = 0, double doubleValue = 0, string? stringValue = null)
    {
        Kind = kind;
        Bool = boolValue;
        Int64 = int64Value;
        FiniteDouble = doubleValue;
        Utf8String = stringValue;
    }

    /// <summary>值种类。</summary>
    public TimelineValueKind Kind { get; }
    /// <summary>布尔分量（Kind 为 Bool 时有效）。</summary>
    public bool Bool { get; }
    /// <summary>整数分量（Kind 为 Int64 / DurationMs 时有效）。</summary>
    public long Int64 { get; }
    /// <summary>浮点分量（Kind 为 FiniteDouble 时有效）。</summary>
    public double FiniteDouble { get; }
    /// <summary>字符串分量（Kind 为 Utf8String 时有效）。</summary>
    public string? Utf8String { get; }

    /// <summary>取整数值；布尔转 0/1，字符串与浮点取不到。</summary>
    public bool TryAsInt64(out long value)
    {
        switch (Kind)
        {
            case TimelineValueKind.Bool: value = Bool ? 1 : 0; return true;
            case TimelineValueKind.Int64 or TimelineValueKind.DurationMs: value = Int64; return true;
            default: value = 0; return false;
        }
    }

    /// <summary>构造布尔值。</summary>
    public static TimelineValue FromBool(bool value) => new(TimelineValueKind.Bool, boolValue: value);
    /// <summary>构造 64 位整数。</summary>
    public static TimelineValue FromInt64(long value) => new(TimelineValueKind.Int64, int64Value: value);
    /// <summary>构造有限双精度浮点；非有限值抛。</summary>
    public static TimelineValue FromFiniteDouble(double value) => double.IsFinite(value) ? new(TimelineValueKind.FiniteDouble, doubleValue: value) : throw new ArgumentOutOfRangeException(nameof(value));
    /// <summary>构造 UTF-8 字符串；null 抛。</summary>
    public static TimelineValue FromUtf8String(string value) => new(TimelineValueKind.Utf8String, stringValue: value ?? throw new ArgumentNullException(nameof(value)));
    /// <summary>构造时长（毫秒）；负值抛。</summary>
    public static TimelineValue FromDurationMs(long value) => value >= 0 ? new(TimelineValueKind.DurationMs, int64Value: value) : throw new ArgumentOutOfRangeException(nameof(value));
}
