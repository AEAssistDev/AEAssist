namespace AEAssist4.CombatRoutine;

// 时间轴的基础值：三值真值、比较运算符、拒绝原因、变量值。
// 原 Strategy/StrategyTimelineContracts.cs 里与"策略控制"相关的一整族类型已随策略控制子系统一并删除
// （那个子系统只有发布、没有任何读取方，外部 JSON 也表达不了它）。

/// <summary>时间轴条件的真值三态。缺数据一律是 <see cref="Unknown"/>，不是 <see cref="False"/>。</summary>
public enum TimelineTruth : byte
{
    /// <summary>假。</summary>
    False,
    /// <summary>真。</summary>
    True,
    /// <summary>未知（事实缺失时）。</summary>
    Unknown
}

/// <summary>时间轴比较运算符。</summary>
public enum TimelineCompareOperator : byte
{
    /// <summary>等于。</summary>
    Equal,
    /// <summary>不等于。</summary>
    NotEqual,
    /// <summary>小于。</summary>
    Less,
    /// <summary>小于等于。</summary>
    LessOrEqual,
    /// <summary>大于。</summary>
    Greater,
    /// <summary>大于等于。</summary>
    GreaterOrEqual
}

/// <summary>时间轴发布或提交被拒绝的原因类别。</summary>
public enum TimelineRejectionReason : byte
{
    /// <summary>无错误。</summary>
    None,
    /// <summary>结构校验没过（节点非法、条件超上限等）。</summary>
    InvalidValue,
    /// <summary>发布者不是当前包会话——陈旧发布，不得覆盖。</summary>
    StaleOwner,
    /// <summary>超出固定容量。整次拒绝，不扩容也不截断。</summary>
    CapacityExceeded
}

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
