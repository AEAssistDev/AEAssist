namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 量谱的一个具名槽位：字段身份 + 当前值 + 这个值还会持续多久 + 它凭什么可信。
///
/// <para>
/// <b>为什么是"具名槽位表"而不是给诗人写一组专用字段</b>：规划器的状态是职业无关的，
/// 而每个职业的量谱字段集合都不一样（诗人有战歌/诗心/灵魂之声/尾声，机工士有电热表与电池）。
/// 用一张"字段身份 + 值"的表，第二职业落地时加的是**字段身份枚举的成员**，不是 `PlannerState`
/// 的成员——状态结构体不因为加职业而变形状，容量与字节预算也不会每次重新谈。
/// </para>
/// <para>
/// <b>值为什么是 <c>int</c> 而不是每种字段一个类型</b>：量谱字段全都是整数（层数、剩余毫秒、量表点数）。
/// 用一个整数承载、用 <see cref="Field"/> 解释它，比给每种字段开一个联合类型简单得多，
/// 也让"这张表"能内联进结构体。
/// </para>
/// </summary>
public struct PlanGaugeSlot
{
    /// <summary>
    /// 字段身份（见 <see cref="PlanGaugeField"/>）。0 = 这个槽位没被用过。
    ///
    /// <para>
    /// **0 必须是"没用过"**：状态是 `default` 初始化出来的，一张全零的槽表必须读作"空表"，
    /// 而不是"有一格叫 0 号的字段"。
    /// </para>
    /// </summary>
    public int Field;

    /// <summary>
    /// 字段当前值。含义由 <see cref="Field"/> 决定（层数 / 毫秒 / 量表点数）。
    ///
    /// <para>
    /// **未知不写成 0**：读不到的事实由 <see cref="Stamp"/> 标成未知，值这一侧留
    /// <see cref="PlannerClock.UnknownMs"/>（对时间类字段）或由消费者的 `Stamp` 判定。
    /// 一个"明明是 0 层"与"根本不知道几层"的量在这一个整数上必然同形，
    /// 所以判据只能是 <see cref="Stamp"/>，不能是值。
    /// </para>
    /// </summary>
    public int Value;

    /// <summary>
    /// 这个值还会持续多久（到哪个时刻为止，战斗毫秒）。没有时间维度时为
    /// <see cref="PlannerClock.UnknownMs"/>。
    /// </summary>
    public long ExpiresAtMs;

    /// <summary>这个读数的来源与置信度。</summary>
    public PlanFactStamp Stamp;

    /// <summary>这个槽位是否承载一个真实字段。</summary>
    public readonly bool IsUsed => Field != 0;

    /// <summary>这个槽位是否还活着（未使用，或未到期）。</summary>
    public readonly bool IsLiveAt(long nowMs) =>
        IsUsed && (!PlannerClock.IsKnown(ExpiresAtMs) || ExpiresAtMs > nowMs);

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

    /// <summary>把到期时刻往前推（贤者歌的诗心把复唱提前，就是这个形状）。</summary>
    public void ShiftExpiry(long byMs)
    {
        if (!PlannerClock.IsKnown(ExpiresAtMs))
            return;
        ExpiresAtMs = Math.Max(0, ExpiresAtMs - byMs);
    }
}
