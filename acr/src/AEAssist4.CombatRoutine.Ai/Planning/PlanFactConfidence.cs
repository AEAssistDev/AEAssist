namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 状态字段的置信度：四档有序，<see cref="Unknown"/> 是一等值而不是 0。
/// 契约禁止"满时长冒充未知"，读一个未知的量必须走这一档配一个数值哨兵，而不是给一个看着合理的默认值。
/// 有序（Unknown &lt; Estimated &lt; Measured &lt; Exact），所以"取更可信的那个"就是取字节较大者。
/// </summary>
public enum PlanFactConfidence : byte
{
    /// <summary>未知：读不到、也推不出来。配套的数值必须是 <see cref="PlannerClock.UnknownMs"/> 这一档的哨兵。</summary>
    Unknown = 0,
    /// <summary>估计值：跨帧推断或区间中点。只能说"大概"，不能进硬可行性判定。</summary>
    Estimated = 1,
    /// <summary>测量值：宿主帧直接给出的读数（可能有采样误差，但不是猜的）。</summary>
    Measured = 2,
    /// <summary>精确值：规划器自己施加并已确认的效果（施加时刻与时长都是自己写的）。</summary>
    Exact = 3
}
