using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L2 交给 L1 的一帧指挥：12 个二值位打包成一个 <see cref="ushort"/>。
///
/// <para>
/// 位含义随组的方向变（见 <see cref="BardDirectiveMode"/>）：Fire 组 1 = 现在打，Release 组
/// 1 = 放行、0 = 蓄着。**同一个位不承载两种语义**是这套设计的关键——学习层只回答"这组开不开"，
/// 不回答"这一发值多少"，后者由 L1 的精确威力期望负责。
/// </para>
/// <para>
/// 它是纯值：可复制、可序列化、可在一帧里翻转任意位做反事实。任何"从世界读数推出来的默认值"
/// 都不该进这里，否则反事实实验会把默认值当成策略的一部分。
/// </para>
/// </summary>
public readonly record struct BardDirective(ushort Bits)
{
    /// <summary>12 个二值位，对应 <see cref="BardDirectiveGroup"/> 的 1..12。</summary>
    public const int BitCount = 12;

    /// <summary>一位都不开：Fire 组全灭，Release 组全关。</summary>
    public static BardDirective Empty => new(0);

    /// <summary>
    /// G0 的默认指挥：Fire 组全 0（不开爆发/不唱歌），Release 组全 1（L1 可以自由用其余动作）。
    /// 它回答的是"完全没有 L2 时 R 是多少"。
    /// </summary>
    public static BardDirective ReleaseEverything => new(ReleaseMask);

    /// <summary>
    /// Release 组那几位全 1 的掩码。
    ///
    /// <para>
    /// **按方向算，不按位号猜**：§7 把歌拆成三组之后，Fire 位不再连续（贤者 3、军神 11、放浪神 12），
    /// 旧的 `(1 &lt;&lt; BitCount) - 1 &amp; ~0xF` 会把军神/放浪神也放行，于是 G0 基线会"自己唱歌"。
    /// 方向只有 <see cref="BardDirectiveGroups.ModeOf"/> 一处定义，这里直接用那份定义。
    /// </para>
    /// </summary>
    public static readonly ushort ReleaseMask = BuildReleaseMask();

    /// <summary>原始位向量；审计与报告用它，不要用它做算术。</summary>
    public ushort Value => Bits;

    /// <summary>某一位是否开着。</summary>
    public bool Has(BardDirectiveGroup group)
    {
        AssertGroup(group);
        return (Bits & BitOf(group)) != 0;
    }

    /// <summary>翻转某一位。</summary>
    public BardDirective With(BardDirectiveGroup group, bool on)
    {
        AssertGroup(group);
        return new(on ? (ushort)(Bits | BitOf(group)) : (ushort)(Bits & ~BitOf(group)));
    }

    /// <summary>是否只有 Release 位（G0 的口径）。</summary>
    public bool IsReleaseEverything => Bits == ReleaseMask;

    /// <summary>按位向量构造；越界位必须抛，不能静默截断。</summary>
    public static BardDirective FromBits(ushort bits)
    {
        if (bits >= 1 << BitCount)
            throw new ArgumentOutOfRangeException(nameof(bits), bits, "The directive only has 12 bits.");
        return new(bits);
    }

    /// <summary>某组一位的位掩码。</summary>
    public static ushort BitOf(BardDirectiveGroup group) => (ushort)(1 << ((int)group - 1));

    private static ushort BuildReleaseMask()
    {
        var mask = 0;
        for (var group = 1; group <= BitCount; group++)
        {
            if (BardDirectiveGroups.ModeOf((BardDirectiveGroup)group) == BardDirectiveMode.Release)
                mask |= 1 << (group - 1);
        }

        return (ushort)mask;
    }

    // 只有 None 之外的组才有位；None 不是一位，它是"没有组"。
    private static void AssertGroup(BardDirectiveGroup group)
    {
        if (group is BardDirectiveGroup.None || (int)group > BitCount)
            throw new ArgumentOutOfRangeException(nameof(group), group, "None carries no bit and groups stop at SongMinuet.");
    }
}
