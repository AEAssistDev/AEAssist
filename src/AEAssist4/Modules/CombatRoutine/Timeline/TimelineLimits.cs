namespace AEAssist4.CombatRoutine;

/// <summary>
/// 时间轴执行引擎的固定容量上限（避免运行期热路径动态扩容）。
/// 这些数字是当前宿主配置，不是 ABI 永久常量；改动需同步实现、测试与
/// <c>docs/combat-routine-capacity-and-overflow.md</c>。
/// </summary>
public static class TimelineLimits
{
    /// <summary>单份计划监听项总数上限。</summary>
    public const int WatchCapacity = 1024;

    /// <summary>单帧派发缓冲与动作上限。</summary>
    public const int ActionCapacity = 1024;

    /// <summary>单份计划声明的运行期标志与整数状态总数上限。</summary>
    public const int StateCapacity = 256;

    /// <summary>同时在途的命令确认槽位上限。</summary>
    public const int PendingConfirmCapacity = 64;
}
