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
