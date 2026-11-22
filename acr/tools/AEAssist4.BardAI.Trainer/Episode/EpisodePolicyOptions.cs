using AEAssist4.JobPack.Bard;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练器唯一的策略装配映射：<see cref="EpisodeOptions"/> 里真有的决策开关 → <see cref="BardPolicyOptions"/>。
/// 只搬字段，不改语义；没映射的字段（时长、时间轴、起手、运气脚本、观察窗）不是策略装配参数，
/// 由 <see cref="BardEpisodeRunner"/> 自己消费。
///
/// <para>
/// 这里只剩决策开关：歌轴、起手期望、AoE 覆盖半径，以及可选的排班面
/// （<c>SchedulePlan</c> + <c>BardPolicyParameters</c>，见 <paramref name="assembly"/>）。
/// 位策略模型已随两层架构一起删除，策略以 <c>IPolicyProvider</c> 从宿主侧注入，训练器不再装载任何模型文件。
/// </para>
/// </summary>
internal static class EpisodePolicyOptions
{
    /// <summary>
    /// 这一场的策略选项。歌轴开关照搬，`IronJawsSafetyMs` 不在
    /// <see cref="EpisodeOptions"/> 里（训练器不碰设置同步），保持包内默认。
    ///
    /// <para>
    /// <paramref name="assembly"/> 是**可选的排班面**：null 时写回两项各自的出厂默认，与引入前逐位相同；
    /// 非 null 时把装配里的 <c>Plan</c> / <c>Parameters</c> 原样搬进策略——基因组搜索
    /// （`search run --optimizer=discrete|cmaes`）靠这一个口把"一个搜索点"变成"一场 episode"，
    /// 装配本身仍由 `SearchPoint.Apply` 产出，这里不另造一条装配通路。
    /// </para>
    /// </summary>
    /// <param name="episode">推演参数。</param>
    /// <param name="assembly">可选的策略装配（排班表 + 两个容差）；null = 出厂默认。</param>
    public static BardPolicyOptions ToPolicyOptions(
        this EpisodeOptions episode,
        Scenario.PolicyAssembly? assembly = null)
    {
        // 装配给了就用它，没给就是出厂默认（显式写出来只为让"两条路"在同一行可读）。
        var schedule = assembly?.Plan ?? SchedulePlan.Default;
        // `--song-cycle-slack` 是诊断旋钮：只在显式给了才换歌轴（默认 -1 = 原样），
        // 换的只有切点提前量，爆发窗头/暂缓/扣留一律不动（见 `SchedulePlan.WithSongCycleSlack`）。
        if (episode.SongCycleSlackMs >= 0)
            schedule = schedule.WithSongCycleSlack(episode.SongCycleSlackMs);

        return new()
        {
            SongPlan = episode.SongPlan,
            Schedule = schedule,
            Parameters = assembly?.Parameters ?? BardPolicyParameters.Default,
            // `--single-target` 评测：覆盖圆半径归零，覆盖数恒为 1；距离/可选中性/射程不动。
            AoeCoverageRadiusYalms = SingleTargetScope.Enabled ? 0f : BardStateProjector.DefaultAoeCoverageRadiusYalms,
            // 起手期望：从 plan key 推出"双团辅落在第几拍"。口径是**期望不是序列**，
            // 所以这里只搬拍数——`OpenerPlanKey` 仍会交给 `PolicyRotationHost` 去驱动固定序列（离线对照），
            // 两条路各自独立：序列存在时由 plan 的步骤占位，不存在时由起手读出器压住团辅直到目标拍。
            // 显式给了 `TargetBurstGcd` 就用它（训练器搜的就是这一维），否则从 plan key 推。
            OpenerTargetBurstGcd = episode.TargetBurstGcd > 0
                ? episode.TargetBurstGcd
                : BardOpenerExpectation.For(episode.OpenerPlanKey).TargetBurstGcd,
            OpenerUsePotion = episode.OpenerUsePotion,
            SuppressPotion = episode.SuppressPotion,
            // 队伍支援窗相位：与世界侧同源的**同一个数**（`N × 2500`）。训练器这里是唯一接缝，
            // 世界那边由 `BardEpisodeRunner` 用 `PartyPhaseShift` 平移同一份偏移量。
            PartyWindowStartMs = episode.BurstStartGcd * BardJobFacts.GcdSlotMs,
        };
    }
}
