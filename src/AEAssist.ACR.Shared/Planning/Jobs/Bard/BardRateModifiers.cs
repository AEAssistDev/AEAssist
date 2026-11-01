using AEAssist.ACR.Shared;

namespace AEAssist.ACR.Shared.Planning.Jobs.Bard;

/// <summary>
/// 诗人内核对**发动率增益**的定价：把"这一刻直伤该按多少倍期望结算"从一处算出来。
///
/// <para>
/// 它与 <see cref="BardHitScalings"/>（打几段）、<see cref="BardPotencyScalings"/>（一段值多少）、
/// <see cref="BardDamageModifiers"/>（这一刻乘多少）是**同一条链上的第四处**，也是最后补的一处：
/// 世界侧还有一份按状态逐条声明的发动率表（<c>SimulatedActionSpecs.BardRateModifiers</c>）：
/// </para>
/// <list type="bullet">
/// <item><description>放浪神的小步舞曲 2216：暴击发动率 +2%；</description></item>
/// <item><description>军神的赞美歌 2218：直击发动率 +3%；</description></item>
/// <item><description>战斗之声 141：直击发动率 +20%。</description></item>
/// </list>
/// <para>
/// <b>缺它的症状比前三处更硬：它是"让窗口里的每一发都值更多"这件事完全不存在。</b>
/// 战斗之声 <c>118</c> 的威力是 0（见 <c>facts.json</c>），141 又不在
/// <see cref="BardDamageModifiers"/> 的增伤表里（它改的是**判定概率**不是伤害倍率），
/// 于是 <see cref="BardRewardModel.TransitionReward"/> 给这一发本身算出 0 分，
/// 而 <b>它开出来的 5% 也从未计入后续任何一发</b>——两头都没有，搜索便没有任何理由唱它，
/// 只能靠 <c>BardResolver</c> 的 <c>structuralSongPlan</c> 豁免兜底。
/// 旧链 <c>BardDamageModel</c> 明确算过这一项（<c>0.20 × (1.25 − 1) = 5%</c> 的窗口增量），
/// 新奖励模型在改写时把它丢了。
/// </para>
/// <para>
/// <b>修的是后半头，不是前半头。</b> 这一层给的是"窗口里每一发值多少"，
/// 所以 <c>118</c> 自己仍然是 0 分；它能被选中靠的是搜索的**前视**——
/// 唱完 141 之后 20 秒内的动作都乘上这 5%，累计回报才高于不唱。
/// 这与"给团辅动作本身加一个 θ 权重"是不同的做法，后者会把一个模型参数塞进定价，
/// 而这里只是把世界已经声明的事实算进去。
/// </para>
/// <para>
/// <b>为什么用比值而不是绝对值。</b> 这里的公式给的是"相对于无增益时刻的倍数"：
/// 没有这三条状态时恒为 1。基础面板的暴击/直击期望（裸装 5% / 0%）**不进**直伤定价，
/// 理由是那条差今天已经存在且与增益无关：它是一份对所有直伤一视同仁的常数，
/// 加进来会凭空改变"直伤 vs DoT 已锁定快照"的相对权重——那是另一件事，不该混在这次修复里。
/// 用比值只补"这三条状态让下一刻值多少"，既不改无增益时的任何读数，也不必给全世界重新定标。
/// </para>
/// </summary>
public static class BardRateModifiers
{
    /// <summary>战斗之声：直击发动率 +20%（20 秒，团辅）。</summary>
    public const uint BattleVoice = 141u;

    /// <summary>放浪神的小步舞曲：暴击发动率 +2%（45 秒，团辅）。</summary>
    public const uint WanderersMinuet = 2_216u;

    /// <summary>军神的赞美歌：直击发动率 +3%（45 秒，团辅）。</summary>
    public const uint ArmysPaeon = 2_218u;

    /// <summary>裸装 100 级的暴击发动率（<c>SimulatedCombatStats.CriticalHitRate</c> 的基准值）。</summary>
    public const float BaseCriticalRate = 0.05f;

    /// <summary>裸装 100 级的暴击倍率（<c>SimulatedCombatStats.CriticalHitMultiplier</c> 的基准值）。</summary>
    public const float CriticalMultiplier = 1.4f;

    /// <summary>裸装 100 级的直击发动率（<c>SimulatedCombatStats.DirectHitRate</c> 的基准值）。</summary>
    public const float BaseDirectRate = 0f;

    /// <summary>直击倍率：**固定 1.25**，直击属性只加发动率（<c>SimulatedCombatStats.cs:46</c>）。</summary>
    public const float DirectMultiplier = 1.25f;

    /// <summary>战斗之声给出的直击发动率增量。</summary>
    public const float BattleVoiceDirectBonus = 0.20f;

    /// <summary>放浪神的小步舞曲给出的暴击发动率增量。</summary>
    public const float WanderersMinuetCriticalBonus = 0.02f;

    /// <summary>军神的赞美歌给出的直击发动率增量。</summary>
    public const float ArmysPaeonDirectBonus = 0.03f;

    /// <summary>
    /// 状态 <paramref name="statusId"/> 给出的暴击发动率增量；不是上表里的状态返回 0。
    ///
    /// <para>
    /// <b>返回 0 而不是 NaN</b>：这一层的输入是"这个状态在不在身上"，不在就是没加成——那是**读数**
    /// （世界侧把未命中的 <c>SimulatedRateModifier</c> 直接忽略，同一口径），
    /// 与"读不到面板数"那种未知不是一回事。
    /// </para>
    /// </summary>
    public static float CriticalRateBonusOf(uint statusId) => statusId switch
    {
        WanderersMinuet => WanderersMinuetCriticalBonus,
        _ => 0f
    };

    /// <summary>状态 <paramref name="statusId"/> 给出的直击发动率增量；不在表里返回 0（同 <see cref="CriticalRateBonusOf"/>）。</summary>
    public static float DirectRateBonusOf(uint statusId) => statusId switch
    {
        BattleVoice => BattleVoiceDirectBonus,
        ArmysPaeon => ArmysPaeonDirectBonus,
        _ => 0f
    };

    /// <summary>
    /// 这一刻 <paramref name="state"/> 身上所有发动率增益折算出的**期望伤害倍数**（相对无增益时刻）。
    ///
    /// <para>
    /// 判据与世界侧逐条伤害事件的期望结算同形（<c>SimulatedCombatWorld.Damage.cs</c> 的
    /// <c>(1 + 暴击率 × (暴击倍率 − 1)) × (1 + 直击率 × (直击倍率 − 1))</c>），
    /// 差别只有一处：这里取的是**相对无增益时刻的比值**，所以没有这三条状态时恒为 1。
    /// </para>
    /// <para>
    /// <b>DoT 不读这里</b>：DoT 的发动率在施加那一刻就锁进了 <see cref="PlanDotSnapshot"/>
    /// （<c>CriticalHitRateMilli</c> / <c>DirectHitRateMilli</c>），每跳都用那份快照。
    /// 顺手把它也算进 DoT 每跳收益会把同一份增益算两遍。
    /// </para>
    /// </summary>
    public static float MultiplierAt(in PlannerState state, long atMs)
    {
        var criticalRate = BaseCriticalRate;
        var directRate = BaseDirectRate;

        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsUsed)
                continue;

            // 已过期的状态不算：与世界侧 `AdvanceStatuses` 到点即清同一口径
            // （与 `BardDamageModifiers.ProductAt` 的判据逐字一致）。
            if (slot.HasKnownExpiry && atMs >= slot.ExpiresAtMs)
                continue;

            criticalRate += CriticalRateBonusOf(slot.StatusId);
            directRate += DirectRateBonusOf(slot.StatusId);
        }

        var baseExpected = ExpectedFactor(BaseCriticalRate, BaseDirectRate);
        var liveExpected = ExpectedFactor(criticalRate, directRate);

        // 分母恒为有限正数（基准暴击率 5% ⇒ 1.02），不必防 0。仍然显式判一次，
        // 免得以后有人把基准改成 0 / 负数时得到 NaN 并污染整条奖励路径。
        if (!(baseExpected > 0f) || !float.IsFinite(baseExpected) || !float.IsFinite(liveExpected))
            return 1f;

        return liveExpected / baseExpected;
    }

    // 一份 (暴击率, 直击率) 下的期望伤害系数，与世界侧同形。
    private static float ExpectedFactor(float criticalRate, float directRate) =>
        (1f + (criticalRate * (CriticalMultiplier - 1f)))
        * (1f + (directRate * (DirectMultiplier - 1f)));
}
