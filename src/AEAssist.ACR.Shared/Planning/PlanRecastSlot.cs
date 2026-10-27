namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 复唱组/充能的一个槽位：层数、单次时长、已过去多少、下一层何时恢复。
///
/// <para>
/// 契约的"每个复唱组/充能（层数、单次、剩余、下一层）"就是这四个数，外加"组是谁"。
/// P0 用 **动作 id 当组键**（一个动作一组）；P1 接真实复唱组时把 <see cref="GroupKey"/>
/// 换成复唱组下标即可，字段语义不变。
/// </para>
/// </summary>
public struct PlanRecastSlot
{
    /// <summary>组键（P0 = 动作 id；0 表示这个槽位没用）。</summary>
    public int GroupKey;

    /// <summary>当前层数。</summary>
    public byte Charges;

    /// <summary>满层数。</summary>
    public byte MaxCharges;

    /// <summary>单次复唱时长（毫秒）。</summary>
    public long PerChargeMs;

    /// <summary>下一层恢复的时刻（战斗毫秒）；满层时为 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long NextChargeAtMs;

    /// <summary>这一组读数的来源与置信度。</summary>
    public PlanFactStamp Stamp;

    /// <summary>这个槽位是否承载一个真实的复唱组。</summary>
    public readonly bool IsUsed => GroupKey != 0;

    /// <summary>这一组此刻是否至少有一层可用。</summary>
    public readonly bool HasCharge(long nowMs) => Charges > 0;

    /// <summary>距离下一层还有多少毫秒；满层返回 0。</summary>
    public readonly long RemainingToNextChargeMs(long nowMs) =>
        Charges >= MaxCharges ? 0 : PlannerClock.Remaining(NextChargeAtMs, nowMs);

    /// <summary>用掉一层：扣层数，并在从满层掉下来时按此刻开始计下一层。</summary>
    public void ConsumeCharge(long nowMs)
    {
        if (Charges == 0)
            throw new InvalidOperationException("No charge left to consume.");
        var wasFull = Charges >= MaxCharges;
        Charges--;
        if (wasFull && MaxCharges > 1)
            NextChargeAtMs = nowMs + PerChargeMs;
        Stamp = PlanFactStamp.Applied;
    }
}
