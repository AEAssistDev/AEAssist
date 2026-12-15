namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>机制监听锚点：从机制事件起始时刻或判定命中时刻起算提前量。</summary>
public enum TimelineAnchor : byte
{
    /// <summary>机制事件起始时刻（<c>OffsetMs</c>）。</summary>
    Start = 0,

    /// <summary>机制实际判定命中时刻（<c>ImpactAtMs</c>）。</summary>
    Impact = 1,
}

/// <summary>状态监听的目标作用域。</summary>
public enum TimelineStatusScope : byte
{
    /// <summary>本地玩家自身。</summary>
    Player = 0,

    /// <summary>玩家当前选中目标。</summary>
    CurrentTarget = 1,

    /// <summary>Boss 实体。</summary>
    Boss = 2,

    /// <summary>任一小队成员（含本地玩家）。</summary>
    AnyParty = 3,
}

/// <summary>受控职业时间轴脚本的一次性动作/判定回调委托（稳态热路径应避免托管堆分配）。</summary>
public delegate void TimelineActionCallback(in CombatFrame frame, ITimelineJobContext context);

/// <summary>受控职业时间轴脚本的持续轮询回调委托；返回 <see langword="true"/> 表示轮询已满足条件并结束本次监听。</summary>
public delegate bool TimelinePollingCallback(in CombatFrame frame, ITimelineJobContext context);
