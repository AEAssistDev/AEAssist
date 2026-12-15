namespace AEAssist4.CombatRoutine;

/// <summary>时间轴发布或提交被拒绝的原因类别。</summary>
public enum TimelineRejectionReason : byte
{
    /// <summary>无错误。</summary>
    None,
    /// <summary>结构校验或绑定校验未通过。</summary>
    InvalidValue,
    /// <summary>发布者不是当前包会话——陈旧发布，不得覆盖。</summary>
    StaleOwner,
    /// <summary>超出固定容量。整次拒绝，不扩容也不截断。</summary>
    CapacityExceeded
}
