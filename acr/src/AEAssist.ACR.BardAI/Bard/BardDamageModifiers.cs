using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>诗人内核对自身增伤的定价：把「这一发在某个时刻该乘多少」从一处算出来。</summary>
/// <para>与 <see cref="BardHitScalings"/>（打几段）、<see cref="BardPotencyScalings"/>（一段值多少）是同一条链上的第三处。世界侧另有一份逐条声明的倍率表
/// （<c>SimulatedActionSpecs.BardDamageModifiers</c>）：猛者 125 ×1.15、光明神 2964 ×(1 + 2%×层数)、贤者 2217 ×1.01、药水 49 ×1.10（不在事实表里）。</para>
/// <para>前三条的状态 id 都在生成事实的 statuses 表里、也都能进 <see cref="PlannerState.SelfStatuses"/>；倍率本身不在表里，所以缺的只有「哪个 id 乘多少」这一层。</para>
/// <para>缺它的症状与档位威力同一类：爆发窗内的一次转移在搜索眼里与窗外同价，「攒着爆发等下一格」与「现在就打掉」分不开，而推进边会结算被动，
/// 于是它反而偏爱「先推进再看」，爆发从「该抓住的窗口」退化成「随手打的技能」。</para>
public static class BardDamageModifiers
{
    /// <summary>猛者强击：自身伤害 ×1.15。</summary>
    public const uint RagingStrikes = BardJobStatusIds.RagingStrikes;

    /// <summary>光明神的最终乐章：自身与队伍伤害 1 + 2%×层数。</summary>
    public const uint RadiantFinale = BardJobStatusIds.RadiantFinale;

    /// <summary>贤者的叙事谣：自身与队伍伤害 ×1.01。</summary>
    public const uint MagesBallad = BardJobStatusIds.MagesBallad;

    /// <summary>药水「强化药」：自身伤害 ×1.10。规划状态里没有这一条（药水是道具不是动作，<c>facts.json</c> 只导动作表，<see cref="PlannerState.SelfStatuses"/> 永远读不到 49）。</summary>
    /// <remarks>内核不按这个 id 去乘：药水是否挂着由 <c>BardPlanningKernel.PotionActive</c> 这个运行时参数带进来，
    /// 只有「此刻」的倍率用它；到期时刻与 T+45 的倍率不能假设药水还在。</remarks>
    public const uint Potion = BardJobStatusIds.Potion;

    /// <summary>药水的倍率；只由运行时参数决定用不用，不扫状态槽。</summary>
    public const float PotionMultiplier = 1.10f;

    /// <summary>猛者强击的倍率。</summary>
    public const float RagingStrikesMultiplier = 1.15f;

    /// <summary>光明神的最终乐章每层尾声的加成。</summary>
    public const float RadiantFinalePerCoda = 0.02f;

    /// <summary>贤者的叙事谣的倍率。</summary>
    public const float MagesBalladMultiplier = 1.01f;

    /// <summary>状态给出的增伤倍率；不是上表里的状态返回 1（不乘）。</summary>
    /// <para>返回 1 而不是 0、也不返回 NaN：这一层的输入是「这个状态在不在身上」，不在就是没加成——那是读数（世界侧 <c>SingleModifierMultiplier</c> 同样返回 1），
    /// 与「读不到面板数」那种未知不是一回事。层数从 <paramref name="stacks"/> 取：光明神按尾声种类数线性加成，其余三条与层数无关；
    /// 层数为 0 时按 1 层算（照世界侧 <c>status.Stacks ?? 1</c> 的口径），状态挂着却读不到层数不该把加成乘成 1.0。</para>
    public static float MultiplierOf(uint statusId, byte stacks) => statusId switch
    {
        RagingStrikes => RagingStrikesMultiplier,
        RadiantFinale => 1f + (RadiantFinalePerCoda * (stacks <= 0 ? 1 : stacks)),
        MagesBallad => MagesBalladMultiplier,
        _ => 1f
    };

    /// <summary>这一刻身上所有自身增伤的乘积。</summary>
    /// <para>直伤在生效那一刻结算，所以传哪个时刻就乘哪一刻；DoT 不读这里——它的倍率在施加时已锁进 <see cref="PlanDotSnapshot"/>（<c>BardMechanics.PlanStatusBonus</c>），
    /// 每跳都用那份快照。不要把这份加成也算进 DoT 的每跳收益，那会把同一份加成算两遍。</para>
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
