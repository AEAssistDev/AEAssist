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
/// 当年只能靠 <c>BardResolver</c> 的 <c>structuralSongPlan</c> 豁免兜底（两条都已在 T4 删除）。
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
/// <b>两个口径，别再混用（2026-11-04 用户定）。</b>
/// </para>
/// <list type="bullet">
/// <item><description><see cref="ExpectedFactorAt"/> = <b>绝对</b>期望系数，
/// <c>(1 + 暴击率 × 0.4) × (1 + 直击率 × 0.25)</c>。直伤定价用它：世界侧每一发都实打实乘了
/// 这 1.02（裸装 5% 暴击），把基准约掉等于让规划器的伤害尺度与世界差 2%。
/// 用户原话：「技能威力应该按照实际生效价值 × 当前获得的所有 buff 的总增益来计算」。</description></item>
/// <item><description><see cref="MultiplierAt"/> = <b>相对</b>倍数（无增益时恒 1）。
/// 只有旧链的 <c>BardValueEstimator.BuffCarryValue</c> 用过它（已在 T4 删除）——那算的是"已挂增益还能多打多少"，
/// 是增量，基准必须约掉。</description></item>
/// </list>
/// <para>
/// 旧文档写过「用比值只补增益、不动无增益读数」，那是一个**标定选择**而不是事实；
/// 它的代价正是用户指出的那条：直伤与世界差 2%，而 DoT 快照按绝对口径走，
/// 于是"直伤 vs DoT"的相对权重被这 2% 悄悄扭了一下。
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
    /// 这一刻 <paramref name="state"/> 身上的**绝对**暴击/直击发动率（含裸装基准，钳在 0..1）。
    ///
    /// <para>
    /// 它是"这一发按多少判定概率结算"的唯一出处：直伤定价（<see cref="ExpectedFactorAt"/>）
    /// 与 DoT 快照（<c>BardMechanics.PlanStatusBonus</c>）都从这里取数，不再各写一遍。
    /// </para>
    /// </summary>
    public static void RatesAt(in PlannerState state, long atMs, out float criticalRate, out float directRate)
    {
        var critical = BaseCriticalRate;
        var direct = BaseDirectRate;

        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsUsed)
                continue;

            // 已过期的状态不算：与世界侧 `AdvanceStatuses` 到点即清同一口径
            // （与 `BardDamageModifiers.ProductAt` 的判据逐字一致）。
            if (slot.HasKnownExpiry && atMs >= slot.ExpiresAtMs)
                continue;

            critical += CriticalRateBonusOf(slot.StatusId);
            direct += DirectRateBonusOf(slot.StatusId);
        }

        criticalRate = Math.Clamp(critical, 0f, 1f);
        directRate = Math.Clamp(direct, 0f, 1f);
    }

    /// <summary>
    /// 这一刻的**绝对**期望伤害系数：<c>(1 + 暴击率 × 0.4) × (1 + 直击率 × 0.25)</c>。
    ///
    /// <para>
    /// 这与世界侧逐条伤害事件的期望结算逐字同形（<c>SimulatedCombatWorld.Damage.cs</c> 的
    /// <c>(1 + 暴击率 × (暴击倍率 − 1)) × (1 + 直击率 × (直击倍率 − 1))</c>），
    /// <b>不约掉裸装基准</b>：没有任何发动率增益时它读 **1.02**（5% × 1.4 那一条），
    /// 而不是 1。理由与用户 2026-11-04 的要求同源——"按实际生效价值算，不与实际脱钩"：
    /// 世界每一发都实打实乘了这 1.02，把分母约掉等于让规划器的伤害尺度与世界差 2%。
    /// </para>
    /// <para>
    /// 与 <see cref="MultiplierAt"/> 的分工：那一个是**相对**无增益时刻的比值（给
    /// "已挂增益还能多打多少"这种增量记账用），这里是**绝对**系数（给"这一发值多少"用）。
    /// 两者不能互换：增量记账用绝对值会恒多出 2%。
    /// </para>
    /// </summary>
    public static float ExpectedFactorAt(in PlannerState state, long atMs)
    {
        RatesAt(in state, atMs, out var criticalRate, out var directRate);
        return ExpectedFactor(criticalRate, directRate);
    }

    /// <summary>裸装基准下的期望伤害系数（5% 暴击 ⇒ <b>1.02</b>），即"一点增益都没有"那一档。</summary>
    public static float BaseExpectedFactor => ExpectedFactor(BaseCriticalRate, BaseDirectRate);

    /// <summary>
    /// 这一刻 <paramref name="state"/> 身上所有发动率增益折算出的**相对**倍数（无增益时恒为 1）。
    ///
    /// <para>
    /// 当年唯一的消费者是 <c>BardValueEstimator.BuffCarryValue</c>（已在 T4 删除）：它算的是"已挂增益还能多打多少"，
    /// 那是**增量**，基准必须约掉。直伤定价走 <see cref="ExpectedFactorAt"/>（绝对值），不读这里。
    /// </para>
    /// <para>
    /// <b>DoT 两条都不读</b>：它的发动率在施加那一刻就锁进了 <see cref="PlanDotSnapshot"/>
    /// （<c>CriticalHitRateMilli</c> / <c>DirectHitRateMilli</c>），每跳都用那份快照。
    /// 顺手把它也算进 DoT 每跳收益会把同一份增益算两遍。
    /// </para>
    /// </summary>
    public static float MultiplierAt(in PlannerState state, long atMs)
    {
        var liveExpected = ExpectedFactorAt(in state, atMs);
        var baseExpected = BaseExpectedFactor;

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
