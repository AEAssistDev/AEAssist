using AEAssist4.JobPack.Bard;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练器唯一的策略装配映射：<see cref="EpisodeOptions"/> 的决策开关 → <see cref="BardPolicyOptions"/>。
/// 只搬字段不改语义；时长、时间轴、起手、运气脚本、观察窗由 <see cref="BardEpisodeRunner"/> 自己消费。
/// </summary>
internal static class EpisodePolicyOptions
{
    /// <summary>
    /// 这一场的策略选项：歌轴开关照搬，`IronJawsSafetyMs` 保持包内默认（训练器不碰设置同步）。
    /// <paramref name="assembly"/> 为 null 时写回排班面出厂默认，非 null 时把 <c>Plan</c> / <c>Parameters</c> 原样搬进策略。
    /// </summary>
    /// <param name="assembly">可选的策略装配（排班表 + 两个容差）；null = 出厂默认。</param>
    public static BardPolicyOptions ToPolicyOptions(
        this EpisodeOptions episode,
        Scenario.PolicyAssembly? assembly = null)
    {
        var schedule = assembly?.Plan ?? SchedulePlan.Default;
        // `--song-cycle-slack` 默认 -1 = 不换歌轴；只动切点提前量，爆发窗头/暂缓/扣留不动。
        if (episode.SongCycleSlackMs >= 0)
            schedule = schedule.WithSongCycleSlack(episode.SongCycleSlackMs);

        return new()
        {
            SongPlan = episode.SongPlan,
            Schedule = schedule,
            Parameters = assembly?.Parameters ?? BardPolicyParameters.Default,
            // `--single-target` 评测：覆盖圆半径归零，覆盖数恒为 1；距离/可选中性/射程不动。
            AoeCoverageRadiusYalms = SingleTargetScope.Enabled ? 0f : BardStateProjector.DefaultAoeCoverageRadiusYalms,
            // 起手期望只搬拍数（期望不是序列）：显式给了 `TargetBurstGcd` 就用它，否则从 plan key 推。
            OpenerTargetBurstGcd = episode.TargetBurstGcd > 0
                ? episode.TargetBurstGcd
                : BardOpenerExpectation.For(episode.OpenerPlanKey).TargetBurstGcd,
            OpenerUsePotion = episode.OpenerUsePotion,
            SuppressPotion = episode.SuppressPotion,
            // 队伍支援窗相位：与世界侧同源的同一个数（`N × BardJobFacts.GcdSlotMs`）。
            PartyWindowStartMs = episode.BurstStartGcd * BardJobFacts.GcdSlotMs,
        };
    }
}
