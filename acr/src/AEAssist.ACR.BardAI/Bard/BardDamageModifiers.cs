using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.JobFacts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 诗人内核对**自身增伤**的定价：把"这一发在某个时刻该乘多少"从一处算出来。
///
/// <para>
/// 它补的是与 <see cref="BardHitScalings"/>（打几段）、<see cref="BardPotencyScalings"/>（一段值多少）
/// **同一条链上的第三处**：世界侧还有一份按状态逐条声明的倍率表
/// （<c>SimulatedActionSpecs.BardDamageModifiers</c>），标题分别是
/// </para>
/// <list type="bullet">
/// <item><description>猛者强击 125：×1.15（自身，20 秒）；</description></item>
/// <item><description>光明神的最终乐章 2964：×1 + 2%×层数（层数 = 尾声种类数，20 秒，团辅）；</description></item>
/// <item><description>贤者的叙事谣 2217：×1.01（团辅，45 秒）；</description></item>
/// <item><description>药水 49：×1.10（自身，30 秒——**不在事实表里**，见下）。</description></item>
/// </list>
/// <para>
/// 这四条里前三条的状态 id 都在生成事实的 <c>statuses</c> 表里（101 施加 125、25785 施加 2964、
/// 114 施加 2217），也都能进 <see cref="PlannerState.SelfStatuses"/>；倍率本身不在表里，
/// 所以缺的只有"哪个 id 乘多少"这一层。
/// </para>
/// <para>
/// <b>缺它的症状与档位威力同一类、方向上更隐蔽</b>：爆发窗内的一次转移在搜索眼里与窗外同价，
/// 于是"攒着爆发等下一条 GCD"与"现在就把爆发打掉"分不开——而 <c>PlanDeadlineSearch</c> 的
/// 推进边会结算被动，于是它反而偏爱"先推进再看"，爆发从"该抓住的窗口"退化成"随手打的技能"。
/// 更难发现的是：它**在 fidelity 上完全不可见**（三场走脚本回放、不经过 MPC），
/// 而 <c>--combat-run</c> 的读数也只在爆发轨与 GCD 的相对顺序上体现，不会有任何断言指向这一行。
/// </para>
/// </summary>
public static class BardDamageModifiers
{
    /// <summary>猛者强击：自身伤害 ×1.15。</summary>
    public const uint RagingStrikes = 125u;

    /// <summary>光明神的最终乐章：自身与队伍伤害 1 + 2%×层数。</summary>
    public const uint RadiantFinale = 2_964u;

    /// <summary>贤者的叙事谣：自身与队伍伤害 ×1.01。</summary>
    public const uint MagesBallad = 2_217u;

    /// <summary>药水「强化药」：自身伤害 ×1.10。</summary>
    /// <remarks>
    /// <b>规划状态里没有这一条</b>：药水是道具不是动作，<c>facts.json</c> 只导动作表，所以
    /// <see cref="PlannerState.SelfStatuses"/> 永远读不到 49。这个常量与对应的倍率是**为对账而留**：
    /// 世界侧有它、内核读不到它，这条差要写在代码里，而不是让读者以为"两边一致"。
    /// 想让它生效得先把道具状态导进事实表（那是另一次导出，会改 <c>FactsHash</c>），
    /// 所以这里**不**凭一个规划状态里不存在的 id 去乘。
    /// </remarks>
    public const uint Potion = 49u;

    /// <summary>猛者强击的倍率。</summary>
    public const float RagingStrikesMultiplier = 1.15f;

    /// <summary>光明神的最终乐章每层尾声的加成。</summary>
    public const float RadiantFinalePerCoda = 0.02f;

    /// <summary>贤者的叙事谣的倍率。</summary>
    public const float MagesBalladMultiplier = 1.01f;

    /// <summary>
    /// 状态 <paramref name="statusId"/> 给出的增伤倍率；不是上表里的状态返回 1（不乘）。
    ///
    /// <para>
    /// <b>返回 1 而不是 0，也不返回 NaN</b>：这一层的输入是"这个状态在不在身上"，
    /// 不在就是没加成——那是**读数**（世界侧 <c>SingleModifierMultiplier</c> 同样返回 1），
    /// 与"读不到面板数"那种未知完全不是一回事。
    /// </para>
    /// <para>
    /// 层数从 <paramref name="stacks"/> 取：光明神的最终乐章按尾声种类数线性加成，
    /// 其余三条与层数无关（世界侧对它们也读 <c>PerStackBonus = 0</c>）。
    /// 层数为 0 时按 1 层算——照世界侧 <c>status.Stacks ?? 1</c> 的口径，
    /// 状态挂着却读不到层数不该把加成乘成 1.0。
    /// </para>
    /// </summary>
    public static float MultiplierOf(uint statusId, byte stacks) => statusId switch
    {
        RagingStrikes => RagingStrikesMultiplier,
        RadiantFinale => 1f + (RadiantFinalePerCoda * (stacks <= 0 ? 1 : stacks)),
        MagesBallad => MagesBalladMultiplier,
        _ => 1f
    };

    /// <summary>
    /// 这一刻 <paramref name="state"/> 身上所有自身增伤的乘积。
    ///
    /// <para>
    /// <b>只乘"结束时仍然挂着"的那一层的口径要分清</b>：直伤在生效那一刻结算，所以传哪个时刻就乘哪一刻；
    /// DoT 不读这里——它的倍率在施加时已锁进 <see cref="PlanDotSnapshot"/>（<c>BardMechanics.PlanStatusBonus</c>），
    /// 每跳都用那份快照。两条路的差别正是"爆发里挂的 DoT 值钱"这件事的来源，
    /// 所以这里**不要**顺手把它也算进 DoT 的每跳收益，那会把同一份加成算两遍。
    /// </para>
    /// </summary>
    public static float ProductAt(in PlannerState state, long atMs)
    {
        var product = 1f;
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsUsed)
                continue;

            // 已过期的状态不算：规划状态里到期是"这一刻之后不再生效"，
            // 世界侧在 `AdvanceStatuses` 里到点即清，两边必须同一口径。
            if (slot.HasKnownExpiry && atMs >= slot.ExpiresAtMs)
                continue;

            product *= MultiplierOf(slot.StatusId, slot.Stacks);
        }

        return product;
    }
}
