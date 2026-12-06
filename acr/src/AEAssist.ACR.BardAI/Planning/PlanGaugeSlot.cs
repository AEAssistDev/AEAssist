namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 量谱的一个具名槽位：字段身份 + 当前值 + 这个值还会持续多久 + 它凭什么可信。
/// 用"字段身份 + 值"的表而不是职业专用字段：状态是职业无关的，加职业时新增的是
/// <see cref="PlanGaugeField"/> 的成员，<c>PlannerState</c> 的形状与字节预算都不变。
/// 值统一用 <c>int</c> 承载（量谱字段全是整数：层数、剩余毫秒、量表点数），由 <see cref="Field"/> 解释它。
/// </summary>
public struct PlanGaugeSlot
{
    /// <summary>字段身份（见 <see cref="PlanGaugeField"/>）。0 必须是"没用过"：状态是 <c>default</c> 初始化出来的，
    /// 一张全零的槽表必须读作空表，而不是"有一格叫 0 号的字段"。</summary>
    public int Field;

    /// <summary>
    /// 字段当前值。含义由 <see cref="Field"/> 决定（层数 / 毫秒 / 量表点数）。
    /// 未知不写成 0：值这一侧留未知哨兵，判据只能是 <see cref="Stamp"/>——
    /// "明明是 0 层"与"根本不知道几层"在这一个整数上必然同形。
    /// </summary>
    public int Value;

    /// <summary>这个值还会持续多久（到哪个时刻为止，战斗毫秒）。没有时间维度时为 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long ExpiresAtMs;

    /// <summary>这个读数的来源与置信度。</summary>
    public PlanFactStamp Stamp;

    /// <summary>这个槽位是否承载一个真实字段。</summary>
    public readonly bool IsUsed => Field != 0;

    /// <summary>距离到期还有多少毫秒；没有到期时刻或已过期返回 0。</summary>
    public readonly long RemainingMs(long nowMs) =>
        PlannerClock.IsKnown(ExpiresAtMs) ? PlannerClock.Remaining(ExpiresAtMs, nowMs) : 0;

    /// <summary>写一个新值并顺带刷新标记与到期时刻。</summary>
    public void Set(int value, long expiresAtMs, PlanFactStamp stamp)
    {
        Value = value;
        ExpiresAtMs = expiresAtMs;
        Stamp = stamp;
    }
}
