using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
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
/// 这里只剩决策开关：歌轴、起手期望与 AoE 覆盖半径。位策略模型已随两层架构一起删除，
/// 策略以 <c>IPolicyProvider</c> 从宿主侧注入，训练器不再装载任何模型文件。
/// </para>
/// </summary>
internal static class EpisodePolicyOptions
{
    /// <summary>
    /// 这一场的策略选项。歌轴开关照搬，`IronJawsSafetyMs` 不在
    /// <see cref="EpisodeOptions"/> 里（训练器不碰设置同步），保持包内默认。
    /// </summary>
    /// <param name="episode">推演参数。</param>
    public static BardPolicyOptions ToPolicyOptions(
        this EpisodeOptions episode) => new()
    {
        SongPlan = episode.SongPlan,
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
    };
}
