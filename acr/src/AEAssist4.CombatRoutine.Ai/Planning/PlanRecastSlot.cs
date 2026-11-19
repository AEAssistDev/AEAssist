namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 复唱组/充能的一个槽位：层数、单次时长、已过去多少、下一层何时恢复。
///
/// <para>
/// 契约的"每个复唱组/充能（层数、单次、剩余、下一层）"就是这四个数，外加"组是谁"。
/// 组键当前用 **动作 id**（一个动作一组）；接真实复唱组时把 <see cref="GroupKey"/>
/// 换成复唱组下标即可，字段语义不变。
/// </para>
/// </summary>
public struct PlanRecastSlot
{
    /// <summary>组键（当前 = 动作 id；0 表示这个槽位没用）。</summary>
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
        Charges >= MaxCharges || !PlannerClock.IsKnown(NextChargeAtMs)
            ? 0
            : PlannerClock.Remaining(NextChargeAtMs, nowMs);

    /// <summary>
    /// 用掉一层：扣层数，并从此刻起算下一层。
    ///
    /// <para>
    /// **扣完不满层就要记下一层的时刻，单充能技能也一样。** 只在 <c>MaxCharges &gt; 1</c> 时记是错的：
    /// 于是所有单充能的 oGCD（补毒、猛者、光明神…）扣完就永远停在 0 层、<c>NextChargeAtMs</c> 还是未知——
    /// 它们在推演里**再也用不了第二次**。症状与"机制算错"同级：没有任何断言会红，
    /// 只是搜索域少掉一大半。
    /// </para>
    /// </summary>
    public void ConsumeCharge(long nowMs) => ConsumeCharge(nowMs, PerChargeMs);

    /// <summary>
    /// 用掉一层，并把这一发的**单次复唱**改成 <paramref name="perChargeMs"/>（动作速度会变）。
    ///
    /// <para>
    /// <b>这是"动作速度"唯一的落点。</b> 只把速度写进 <c>GcdDurationMs</c> 是不够的：
    /// 真正决定"下一发什么时候能按"的是本槽位的层数与 <see cref="NextChargeAtMs"/>，
    /// 于是速度算完之后会被复唱门禁原样盖掉——军神 4 层诗心时 <c>GcdDurationMs</c> 报 2 100，
    /// 而第二发 GCD 实际要等 2 500，世界那边 2 100 就能按。
    /// </para>
    /// <para>
    /// 算法与 <c>SimulatedCombatWorld.Recast.cs</c> 的 <c>UseRecastCharge</c> 逐条一致：
    /// 先由 <c>(Charges, NextChargeAtMs)</c> 反推"这一条已经攒了多少"，把已过去量按**新的总时长**
    /// 夹住，再扣掉新的一次复唱，最后重新派生层数与下一层时刻。夹这一步不能省：
    /// 条已经攒满时已过去量停在旧总时长上，直接减新的一次复唱会留下
    /// <c>旧Total − 新PerCharge</c> 的假进度，下一发因此提前（2500 → 2100 的切换处会冒出 1900 ms 的间隔）。
    /// </para>
    /// </summary>
    public void ConsumeCharge(long nowMs, long perChargeMs)
    {
        if (Charges == 0)
            throw new InvalidOperationException("No charge left to consume.");
        if (perChargeMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(perChargeMs), perChargeMs, "A recast must be positive.");

        var max = Math.Max(1, (int)MaxCharges);

        // ① 反推"这条已经攒了多少毫秒"。满层时停在旧总时长上。
        long elapsed;
        if (Charges >= MaxCharges)
        {
            elapsed = PerChargeMs * max;
        }
        else if (PlannerClock.IsKnown(NextChargeAtMs))
        {
            var remaining = Math.Max(0, NextChargeAtMs - nowMs);
            // 不满层时剩余一定 <= 旧单次复唱；钳一下防止时钟倒推造成的负数进度。
            remaining = Math.Min(remaining, PerChargeMs);
            elapsed = (Charges * PerChargeMs) + (PerChargeMs - remaining);
        }
        else
        {
            elapsed = Charges * PerChargeMs;
        }

        // ② 按新的总时长夹住，再扣这一发。
        elapsed = Math.Min(elapsed, perChargeMs * max);
        elapsed = Math.Max(0, elapsed - perChargeMs);

        PerChargeMs = perChargeMs;

        // ③ 重新派生层数与"下一层还有多久"。
        Charges = (byte)Math.Clamp(elapsed / perChargeMs, 0, max);
        if (Charges >= MaxCharges)
        {
            NextChargeAtMs = PlannerClock.UnknownMs;
        }
        else
        {
            var progress = elapsed % perChargeMs;
            // 刚好整除 = 刚用掉一层，得等满一整轮。
            var nextInMs = progress <= 0 ? perChargeMs : perChargeMs - progress;
            NextChargeAtMs = nowMs + nextInMs;
        }

        Stamp = PlanFactStamp.Applied;
    }

    /// <summary>
    /// 把"下一层恢复"的时刻提前（贤者歌的诗心把碎心箭那一组减 7.5 秒就是这条）。
    ///
    /// <para>
    /// 提前到**已经过去**时立刻补层，并且一次只补一层、余量留给下一次：
    /// 世界侧那本账是"已过去量 += 提前量"，层数从已过去量派生，所以提前量跨过两个充能间隔就该补两层。
    /// 这里按同样口径循环，跨几层补几层。
    /// </para>
    /// </summary>
    public void AdvanceNextCharge(long byMs, long nowMs)
    {
        if (byMs <= 0 || Charges >= MaxCharges || !PlannerClock.IsKnown(NextChargeAtMs))
            return;

        var next = NextChargeAtMs - byMs;
        while (Charges < MaxCharges && next <= nowMs)
        {
            Charges++;
            next += PerChargeMs;
        }

        NextChargeAtMs = Charges >= MaxCharges ? PlannerClock.UnknownMs : next;
        Stamp = PlanFactStamp.Applied;
    }
}
