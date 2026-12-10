namespace AEAssist4.CombatRoutine;

/// <summary>
/// 时间轴的固定上限。放在单独的静态类里而不是 <see cref="TimelineInterpreter"/> 上，
/// 是因为主构造函数参数的默认值引用不到正在声明的那个类自己的成员。
/// 这些数字是当前 host profile，不是 ABI 永久常量；改动要同步实现、校验、测试与
/// <c>docs/combat-routine-capacity-and-overflow.md</c>。
/// </summary>
public static class TimelineLimits
{
    /// <summary>节点总数上限。</summary>
    public const int NodeCapacity = 1024;
    /// <summary>所有节点携带的动作总数上限。</summary>
    public const int ActionCapacity = 1024;
    /// <summary>变量声明数上限。</summary>
    public const int VariableCapacity = 64;
    /// <summary>单个循环节点的最大重复次数；0 表示无限循环。</summary>
    public const int MaxLoopTimes = 1024;
    /// <summary>单个延迟节点的最大毫秒数（1 小时）。</summary>
    public const long MaxDelayMs = 3_600_000;
    /// <summary>单帧最多推进多少个节点。防自旋兜底，正常树远达不到。</summary>
    public const int MaxStepsPerFrame = 1024;
}
