using System.Globalization;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一条持续伤害在**施加（或刷新）那一刻**锁定的面板快照：锁定时刻、增伤倍率，以及暴击/直击的
/// 发动率与倍率。全部用千分比整数存。
///
/// <para>
/// 存在的理由只有一条：DoT 的每跳伤害按**挂上去那一刻**的面板结算，面板之后怎么变都不影响已经挂着的 DoT。
/// 所以"倍率是多少"与"它是什么时候定的"必须一起进状态：只存倍率会让"10 秒前锁的 1.25"与
/// "刚锁的 1.25"变成同一个状态；只存时刻则算不出伤害。世界侧同一件事由
/// <c>StatusRuntime</c>（`test/AEAssist4.Simulation`）承担，两份快照都在施加时拍下：
/// 增伤倍率与暴击/直击的发动率。
/// </para>
/// <para>
/// <b>这里锁的是面板，不是每跳威力本身。</b>威力与跳伤间隔由状态自身的机制事实给出，不随面板变化，
/// 所以它们不在快照里——合同"状态"一节列的快照内容也正是"施加那一刻锁定的倍率与发动率"。
/// </para>
/// <para>
/// <b>未知不是满值。</b>从未锁定、或锁定但某个数读不到时，对应的千分比是
/// <see cref="UnknownMilli"/>，而不是 1.0（1000）、也不是 0。"没锁"与"锁到 1.0"必须是两个不同的状态：
/// 前者是"我不知道它按多少结算"，后者是"我知道它按原样结算"。
/// </para>
/// <para>
/// <b>锁定之后不可改。</b>数值不对调用方开放写入口：唯一的写路径是 <see cref="Lock"/>（必须给出锁定时刻与
/// 来源/置信度）与 <see cref="Unlock"/>（回到从未锁定）。这样"施加后过一个 GCD 又按当下的面板重读一遍"
/// 在数据模型里就没有位置可放，而不是靠代码评审去拦。
/// </para>
/// <para>
/// 用千分比整数而不是 <c>float</c>：状态要能被复制、比较、折进缓存键，浮点的表示差异会让
/// "同一个状态"变成两个节点（与 <see cref="PlanTarget"/> 不用浮点存位置是同一条理由）。
/// </para>
/// </summary>
public struct PlanDotSnapshot
{
    /// <summary>千分比的"读不到"哨兵。**0 不是哨兵**：0 是真实读数（0% 发动率）。</summary>
    public const int UnknownMilli = int.MinValue;

    /// <summary>满值 1.0 的千分比写法。断言与测试用，不参与"未知"的判断。</summary>
    public const int OneMilli = 1_000;

    // 锁定时刻（战斗毫秒）；未锁定时无意义。声明在最前是为了让 8 字节字段先占位、少一层填充。
    private long _lockedAtMs;
    // 锁定时的增伤/易伤倍率（千分比）。
    private int _damageMultiplierMilli;
    // 锁定时的暴击发动率（千分比，0..1000）。
    private int _criticalHitRateMilli;
    // 锁定时的暴击倍率（千分比）。
    private int _criticalHitMultiplierMilli;
    // 锁定时的直击发动率（千分比，0..1000）。
    private int _directHitRateMilli;
    // 锁定时的直击倍率（千分比）。
    private int _directHitMultiplierMilli;
    // 这份快照的来源与置信度。
    private PlanFactStamp _stamp;
    // 是否已经锁定过。零值（从未写过）是"未锁定"——0 毫秒是真实时刻，所以不能用时刻本身当这个判断。
    private bool _isLocked;

    /// <summary>从未锁定过的快照（也**就是** <c>default</c> 值）：每个数都是未知。</summary>
    public static PlanDotSnapshot Unlocked => default;

    /// <summary>是否已经锁定过。未锁定时所有读数都是 <see cref="UnknownMilli"/>。</summary>
    public readonly bool IsLocked => _isLocked;

    /// <summary>锁定时刻；未锁定时是 <see cref="PlannerClock.UnknownMs"/>，而不是 0（0 是一个真实时刻）。</summary>
    public readonly long LockedAtMs => _isLocked ? _lockedAtMs : PlannerClock.UnknownMs;

    /// <summary>
    /// 锁定的增伤/易伤倍率（千分比，1.25 记 1250）。读不到时 <see cref="UnknownMilli"/>，
    /// **绝不返回 1000**："没锁"与"锁到 1.0"必须能分开。
    /// </summary>
    public readonly int DamageMultiplierMilli => _isLocked ? _damageMultiplierMilli : UnknownMilli;

    /// <summary>锁定的暴击发动率（千分比，0..1000）。读不到时 <see cref="UnknownMilli"/>。</summary>
    public readonly int CriticalHitRateMilli => _isLocked ? _criticalHitRateMilli : UnknownMilli;

    /// <summary>锁定的暴击倍率（千分比）。读不到时 <see cref="UnknownMilli"/>。</summary>
    public readonly int CriticalHitMultiplierMilli => _isLocked ? _criticalHitMultiplierMilli : UnknownMilli;

    /// <summary>锁定的直击发动率（千分比，0..1000）。读不到时 <see cref="UnknownMilli"/>。</summary>
    public readonly int DirectHitRateMilli => _isLocked ? _directHitRateMilli : UnknownMilli;

    /// <summary>锁定的直击倍率（千分比）。读不到时 <see cref="UnknownMilli"/>。</summary>
    public readonly int DirectHitMultiplierMilli => _isLocked ? _directHitMultiplierMilli : UnknownMilli;

    /// <summary>这份快照的来源与置信度；未锁定时是 <see cref="PlanFactStamp.Unknown"/>（零值即未知）。</summary>
    public readonly PlanFactStamp Stamp => _isLocked ? _stamp : PlanFactStamp.Unknown;

    /// <summary>
    /// 在某个时刻锁定快照。**这是唯一的写入口**：锁定时刻与来源/置信度都必须给出，
    /// 于是"什么时候定的、凭什么可信"不会缺一半。
    ///
    /// <para>
    /// 单个数值允许是 <see cref="UnknownMilli"/>（施加看得到、面板读不到是很常见的半知情形），
    /// 但不允许 0 倍率这类"填了默认值看起来像读数"的值：传 0 会立刻抛，
    /// 而不是安静地把每跳伤害算成 0。
    /// </para>
    /// </summary>
    public void Lock(
        long lockedAtMs,
        int damageMultiplierMilli,
        int criticalHitRateMilli,
        int criticalHitMultiplierMilli,
        int directHitRateMilli,
        int directHitMultiplierMilli,
        PlanFactStamp stamp)
    {
        if (!PlannerClock.IsKnown(lockedAtMs))
            throw new ArgumentOutOfRangeException(
                nameof(lockedAtMs), lockedAtMs, "A DoT snapshot must state the instant it was locked at.");
        if (!stamp.IsKnown)
            throw new ArgumentOutOfRangeException(
                nameof(stamp), stamp, "A locked DoT snapshot must state where its numbers came from; unread numbers stay unlocked rather than borrowed from a default.");

        RequirePositiveOrUnknown(damageMultiplierMilli, nameof(damageMultiplierMilli));
        RequirePositiveOrUnknown(criticalHitMultiplierMilli, nameof(criticalHitMultiplierMilli));
        RequirePositiveOrUnknown(directHitMultiplierMilli, nameof(directHitMultiplierMilli));
        RequireRateOrUnknown(criticalHitRateMilli, nameof(criticalHitRateMilli));
        RequireRateOrUnknown(directHitRateMilli, nameof(directHitRateMilli));

        _lockedAtMs = lockedAtMs;
        _damageMultiplierMilli = damageMultiplierMilli;
        _criticalHitRateMilli = criticalHitRateMilli;
        _criticalHitMultiplierMilli = criticalHitMultiplierMilli;
        _directHitRateMilli = directHitRateMilli;
        _directHitMultiplierMilli = directHitMultiplierMilli;
        _stamp = stamp;
        _isLocked = true;
    }

    /// <summary>
    /// 清空成"从未锁定"。到期或目标重生时用它：残留的倍率绝不能被当成"刚锁定过"。
    /// </summary>
    public void Unlock() => this = default;

    /// <summary>
    /// 逐字段比较。锁定时刻参与比较：同一个倍率但锁定时刻不同，是两个不同的状态
    /// （"还剩 2 跳的 1.25"与"还剩 8 跳的 1.25"不是一回事）。
    /// </summary>
    public readonly bool ValueEquals(in PlanDotSnapshot other) =>
        _isLocked == other._isLocked
        && LockedAtMs == other.LockedAtMs
        && DamageMultiplierMilli == other.DamageMultiplierMilli
        && CriticalHitRateMilli == other.CriticalHitRateMilli
        && CriticalHitMultiplierMilli == other.CriticalHitMultiplierMilli
        && DirectHitRateMilli == other.DirectHitRateMilli
        && DirectHitMultiplierMilli == other.DirectHitMultiplierMilli
        && Stamp == other.Stamp;

    /// <summary>
    /// 折进一个便宜的整数（供 <see cref="PlannerState.ComputeCheapKey"/> 用）。
    /// **方向与 <see cref="ValueEquals"/> 一致**：两份快照相等 ⇒ 这个数相等。
    /// 反向不要求（可以撞，撞了退化成一次逐字段复检）。
    /// </summary>
    public readonly long ComputeCheapKey()
    {
        var hash = 1469598103934665603UL;
        hash = Mix(hash, _isLocked ? 1UL : 0UL);
        hash = Mix(hash, (ulong)LockedAtMs);
        hash = Mix(hash, (ulong)(uint)DamageMultiplierMilli);
        hash = Mix(hash, (ulong)(uint)CriticalHitRateMilli);
        hash = Mix(hash, (ulong)(uint)CriticalHitMultiplierMilli);
        hash = Mix(hash, (ulong)(uint)DirectHitRateMilli);
        hash = Mix(hash, (ulong)(uint)DirectHitMultiplierMilli);
        hash = Mix(hash, (ulong)(byte)Stamp.Origin);
        hash = Mix(hash, (ulong)(byte)Stamp.Confidence);
        return (long)hash;
    }

    /// <summary>一条可读摘要（不含中文，符合 AEAS0001；数值走不变文化以保持逐字节确定）。</summary>
    public readonly string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"dotSnapshot locked={_isLocked} at={LockedAtMs} multiplier={DamageMultiplierMilli} critRate={CriticalHitRateMilli} critMultiplier={CriticalHitMultiplierMilli} directRate={DirectHitRateMilli} directMultiplier={DirectHitMultiplierMilli} stamp={Stamp.Origin}/{Stamp.Confidence}");

    // 倍率：要么未知，要么必须为正（0 倍率是"默认值冒充读数"，一定不是真观测）。
    private static void RequirePositiveOrUnknown(int value, string name)
    {
        if (value == UnknownMilli)
            return;
        if (value <= 0)
            throw new ArgumentOutOfRangeException(
                name, value, "A locked DoT multiplier must be positive, or the unknown sentinel; zero is not a reading.");
    }

    // 发动率：要么未知，要么落在 0..1000 千分比之内（超过 100% 的发动率不成立）。
    private static void RequireRateOrUnknown(int value, string name)
    {
        if (value == UnknownMilli)
            return;
        if (value < 0 || value > OneMilli)
            throw new ArgumentOutOfRangeException(
                name, value, "A locked hit rate must be within 0..1000 per-mille, or the unknown sentinel.");
    }

    // FNV-1a 的 64 位混合；纯算术，与区域设置/平台无关（与 `PlannerState.Mix` 同一常数）。
    private static ulong Mix(ulong hash, ulong value)
    {
        hash ^= value;
        return unchecked(hash * 1099511628211UL);
    }
}
