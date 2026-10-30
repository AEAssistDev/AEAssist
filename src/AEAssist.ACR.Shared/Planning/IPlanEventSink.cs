namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 结算事件的接收端：纯机制把这次转移真正落账的每一条变化推给它
/// （<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.2）。
///
/// <para>
/// <b>为什么是 sink 而不是返回值里的数组。</b>一次 45 秒歌的推进可能发几十条事件，
/// 而调用方（搜索的每个节点）绝大多数只看 <c>nextState</c>。把事件塞进返回值等于
/// 让每个节点都付一次分配的代价；§6.5 要求"稳态零分配"。
/// 所以事件是"可选旁路"：不传 sink 就不产生任何分配，传了就按顺序收到。
/// </para>
/// <para>
/// <b>溢出不是异常。</b>容量有限时后面的条目被丢弃，但
/// <see cref="Overflowed"/> 必须置真——一个静默截断的 sink 会让"我看到 8 条"与
/// "其实发生了 80 条"无法区分，这正是 §4.4 拒绝的那类"分母被悄悄缩小"。
/// </para>
/// </summary>
public interface IPlanEventSink
{
    /// <summary>追加一条事件。</summary>
    /// <param name="stateEvent">事件值（按值传，避免调用方持有引用）。</param>
    /// <returns>是否收下；返回 <c>false</c> 表示容量已满，调用方应置 <see cref="Overflowed"/>。</returns>
    bool Add(in PlanStateEvent stateEvent);

    /// <summary>是否发生过溢出（收下失败）。一旦为真就不该再被当成"这是全部事件"。</summary>
    bool Overflowed { get; }
}
