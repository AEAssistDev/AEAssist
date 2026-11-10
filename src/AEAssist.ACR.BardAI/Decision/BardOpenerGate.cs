using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 起手期望在候选域上的落点：**目标拍之前压住团辅，目标拍及以后交给 L1/L2**。
///
/// <para>
/// 用户 2026-11-10 的口径：起手是玩家按队伍需求选的配置项（默认 3G），训练只产出**期望**——
/// "第 N 个 GCD 附近把双团辅开完"，具体打哪个动作、什么时候打仍由 L1 的精确收益与 L2 的位决定。
/// 所以这里不改候选的收益、不排序、不含序列，只回答"这件零威力的开关**现在还不到点**吗"。
/// </para>
/// <para>
/// **为什么必须由候选门来压**：猛者 / 战斗之声 / 光明神三件威力为零，<see cref="BardExpectedGain"/>
/// 给它们定价是 0；它们的"开不开"全归 L2 的位。而位是学出来的、没有"第几拍"这个概念——
/// 实测（`--opener=none` 与 `--opener=3g100` 三场对照）双团辅在开打后 3.8 秒就打完了，
/// 猛者只包住 15.6 秒而不是 20 秒。期望是**外部意图**，只能用硬门表达，与伶牙俐齿安全冗余、
/// 防御规则同一形状（都是"这不是决策，是别把窗打散"）。
/// </para>
/// <para>
/// **过期就退回稳态**：目标拍之后 <see cref="IsExpired"/> 为真，压制全部解除——起手被打断、
/// 玩家手动改了顺序时，继续等一个永远不会来的"第 3 拍"等于整场不开爆发，比没起手更糟。
/// </para>
/// </summary>
public readonly record struct BardOpenerGate
{
    /// <summary>没有起手期望（0 拍 = 稳态）：不压任何组，与没有这条规则逐位相同。</summary>
    public static readonly BardOpenerGate None = default;

    /// <summary>构造一份落点。</summary>
    /// <param name="targetBurstGcd">双团辅落在第几个 GCD（1 起算）；0 = 没有期望。</param>
    /// <param name="ordinal">当前是起手的第几个 GCD（1 起算）；0 = 这条读数不存在。</param>
    /// <param name="usePotion">这一段起手要不要喝爆发药（用户 2026-11-10 的第二个期望维度）。</param>
    public BardOpenerGate(byte targetBurstGcd, int ordinal, bool usePotion = true)
    {
        TargetBurstGcd = targetBurstGcd;
        Ordinal = ordinal;
        UsePotion = usePotion;
    }

    /// <summary>双团辅（战斗之声 + 光明神）落在第几个 GCD；0 = 没有期望。</summary>
    public byte TargetBurstGcd { get; }

    /// <summary>当前是起手的第几个 GCD（1 起算）；0 = 读数不存在（读数缺失一律不压，见类型注释）。</summary>
    public int Ordinal { get; }

    /// <summary>这一段起手要不要喝爆发药。默认要（与 <see cref="BardPotionRule"/> 的既有行为一致）。</summary>
    public bool UsePotion { get; } = true;

    /// <summary>这一段有没有起手期望（false = 稳态）。</summary>
    public bool IsActive => TargetBurstGcd > 0 && Ordinal > 0;

    /// <summary>目标拍已过：期望作废，压制全部解除。</summary>
    public bool IsExpired => IsActive && Ordinal > TargetBurstGcd;

    /// <summary>双团辅还不到点、要压住（战斗之声 / 光明神）。</summary>
    public bool HoldsPartyBuffs => IsActive && !IsExpired && Ordinal < TargetBurstGcd;

    /// <summary>
    /// 猛者的允许窗：`[max(1, target − 2), target − 1]`。
    ///
    /// <para>
    /// 20 秒自身增伤要包住 15 秒双团辅，所以猛者必须先落地；真机上"前一拍"可能被 DoT 刷新或机制占掉，
    /// 退到再前一拍仍然覆盖 8 个 GCD。窗口与 <see cref="BardOpenerExpectation.RagingStrikesDueAt"/>
    /// **同源**（同一组边界），两处不各写一份。
    /// </para>
    /// </summary>
    public bool InRagingStrikesWindow =>
        IsActive && Ordinal >= Math.Max(1, TargetBurstGcd - 2) && Ordinal <= TargetBurstGcd - 1;

    /// <summary>
    /// 猛者还不到允许窗（或已经晚于它）、要压住。
    ///
    /// <para>
    /// 窗后那一拍也压：猛者与双团辅同拍开，20 秒增伤的头 5 秒落在双团辅之前、尾 5 秒落在窗外，
    /// 等于白开半条。真正的稳态需求由 <see cref="BardWindowHold"/> 与 L2 的位接管，这里只保证
    /// 起手不把它放在错的位置上。过期之后（<see cref="IsExpired"/>）整段解除，不再压。
    /// </para>
    /// </summary>
    public bool HoldsRagingStrikes => IsActive && !IsExpired && !InRagingStrikesWindow;

    /// <summary>
    /// 这一段起手要不要喝药：只压**整段起手爆发窗**（目标拍起 <see cref="BurstWindowGcds"/> 拍内）。
    ///
    /// <para>
    /// 起手不喝 ≠ 整场不喝——压制的终点是第一个爆发窗结束，之后第一瓶落在下一个窗头，与 Icy Veins
    /// 的"留到更大的爆发再喝，别用别的东西填空档"同向。
    /// </para>
    /// <para>
    /// 为什么不能只压到目标拍：<see cref="BardPotionRule"/> 本来就要求双团辅已落地才喝，而那正好发生在
    /// 目标拍——若压制在目标拍就解除，这个开关等于没有（实测 `--opener-potion=off` 与 `on` 逐位相同）。
    /// </para>
    /// </summary>
    public bool AllowsPotion => !HoldsPotion || UsePotion;

    /// <summary>第一个爆发窗还没走完（药水被压住的那一段）。</summary>
    public bool HoldsPotion => IsActive && Ordinal <= TargetBurstGcd + BurstWindowGcds;

    /// <summary>一个爆发窗按 20 秒 / 2.5 秒一格算出来的 GCD 发数（与 8-GCD 清单同源）。</summary>
    public const int BurstWindowGcds = 8;

    /// <summary>
    /// 这个动作在这一拍是否被起手期望压住。
    ///
    /// <para>
    /// 只认三件自带增伤：猛者与战斗之声同属 <see cref="BardDirectiveGroup.Party"/>，
    /// 但允许窗不同（猛者要更早落地）；光明神是 <see cref="BardDirectiveGroup.Finale"/>。
    /// 动作 id 从目录取，不另写一份字面量（目录是唯一出处）。
    /// </para>
    /// </summary>
    /// <param name="actionId">规范动作 id。</param>
    public bool Holds(int actionId)
    {
        if (!IsActive || IsExpired)
            return false;

        if (actionId == (int)BardActions.Of(BardAction.RagingStrikes).CanonicalId)
            return HoldsRagingStrikes;

        if (actionId == (int)BardActions.Of(BardAction.BattleVoice).CanonicalId
            || actionId == (int)BardActions.Of(BardAction.RadiantFinale).CanonicalId)
            return HoldsPartyBuffs;

        return false;
    }
}
