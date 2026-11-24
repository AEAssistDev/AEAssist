namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 结算事件的可选接收端：不传 sink 就不产生分配，传了按顺序收到。
/// 容量满时丢弃条目，但 <see cref="Overflowed"/> 必须置真——否则"看到 8 条"与"其实发生 80 条"无法区分。
/// </summary>
public interface IPlanEventSink
{
    /// <summary>
    /// 追加一条事件。
    /// </summary>
    /// <param name="stateEvent">事件值（按值传，避免调用方持有引用）。</param>
    /// <returns>是否收下；<c>false</c> 表示容量已满，调用方应置 <see cref="Overflowed"/>。</returns>
    bool Add(in PlanStateEvent stateEvent);

    /// <summary>是否发生过溢出；为真时这份事件序列不再代表全部事件。</summary>
    bool Overflowed { get; }
}
