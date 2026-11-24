using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>起手期望里执行面还需要的那一半：这一段起手要不要喝爆发药。</summary>
/// <para>起手是玩家按队伍需求选的配置项（默认 3G）；团辅什么时候开由时间轴与约束集表达，执行面不按拍数压制候选。</para>
/// <para>剩下的是药水时点——它不在动作目录里（<c>CanonicalId = 0</c>），收益算术永远选不中它，只能由这条硬规则回答。</para>
/// <para>过期就退回稳态：目标拍之后 <see cref="IsExpired"/> 为真、压制全部解除；否则起手被打断时等于整场不喝药。</para>
public readonly record struct BardOpenerGate
{
    /// <summary>没有起手期望（0 拍 = 稳态）：不压任何组，与没有这条规则逐位相同。</summary>
    public static readonly BardOpenerGate None = default;

    /// <summary>构造一份落点。</summary>
    /// <param name="targetBurstGcd">双团辅落在第几个 GCD（1 起算）；0 = 没有期望。</param>
    /// <param name="ordinal">当前是起手的第几个 GCD（1 起算）；0 = 这条读数不存在。</param>
    /// <param name="usePotion">这一段起手要不要喝爆发药。</param>
    /// <param name="suppressPotion">本场是否整段禁用爆发药（训练器 <c>--potion=off</c> 的落点）：true 时稳态的药水规则也一起压住。</param>
    public BardOpenerGate(byte targetBurstGcd, int ordinal, bool usePotion = true, bool suppressPotion = false)
    {
        TargetBurstGcd = targetBurstGcd;
        Ordinal = ordinal;
        UsePotion = usePotion;
        SuppressPotion = suppressPotion;
    }

    /// <summary>双团辅（战斗之声 + 光明神）落在第几个 GCD；0 = 没有期望。</summary>
    public byte TargetBurstGcd { get; }

    /// <summary>当前是起手的第几个 GCD（1 起算）；0 = 读数不存在。</summary>
    public int Ordinal { get; }

    /// <summary>这一段起手要不要喝爆发药。默认要（与 <see cref="BardPotionRule"/> 的既有行为一致）。</summary>
    public bool UsePotion { get; } = true;

    /// <summary>本场整段禁用爆发药：与起手期望无关，稳态规则也一起压住。</summary>
    public bool SuppressPotion { get; }

    /// <summary>这一段有没有起手期望（false = 稳态）。</summary>
    public bool IsActive => TargetBurstGcd > 0 && Ordinal > 0;

    /// <summary>目标拍已过：期望作废，压制全部解除。</summary>
    public bool IsExpired => IsActive && Ordinal > TargetBurstGcd;

    /// <summary>这一段起手要不要喝药：只压整段起手爆发窗（目标拍起 <see cref="BurstWindowGcds"/> 拍内）。</summary>
    /// <para>起手不喝 ≠ 整场不喝：压制终点是第一个爆发窗结束，之后第一瓶落在下一个窗头。</para>
    /// <para>不能只压到目标拍：<see cref="BardPotionRule"/> 本来就要求双团辅已落地才喝，而那正好发生在目标拍。</para>
    /// <para>整场禁用（<see cref="SuppressPotion"/>）优先于以上两条：它不看有没有起手期望，也不看目标拍是否已过。</para>
    public bool AllowsPotion => !SuppressPotion && (!HoldsPotion || UsePotion);

    /// <summary>第一个爆发窗还没走完（药水被压住的那一段）。</summary>
    public bool HoldsPotion => IsActive && Ordinal <= TargetBurstGcd + BurstWindowGcds;

    /// <summary>一个爆发窗按 20 秒 / 2.5 秒一格算出来的 GCD 发数（与 8-GCD 清单同源）。</summary>
    public const int BurstWindowGcds = 8;
}
