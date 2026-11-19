namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 状态字段的**置信度**：四档有序，<see cref="Unknown"/> 是**一等值**而不是 0。
///
/// <para>
/// 契约要求"满时长冒充未知"是禁止的（<c>docs/contracts/planner-v1.md</c> "状态"）。所以读一个未知的量
/// 必须走 <see cref="Unknown"/> 这一档，配一个未知的数值哨兵，而不是给一个"看起来很合理"的默认值。
/// </para>
/// <para>
/// 排序：<see cref="Unknown"/> &lt; <see cref="Estimated"/> &lt; <see cref="Measured"/> &lt; <see cref="Exact"/>。
/// "取更可信的那个"因此可以写成 <c>Math.Max((byte)a, (byte)b)</c> 再转回来。
/// </para>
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
