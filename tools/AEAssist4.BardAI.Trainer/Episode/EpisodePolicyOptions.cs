using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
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
/// 这里只剩两项：基因组与歌轴。束搜索的深度/束宽/oGCD 每槽/GCD 分支/开窗时机/强制开窗/
/// 候选先验都不在训练器里——两层的选择由 L1 的即时收益与 L2 的十位 Directive 决定，
/// 没有可以调的搜索宽度。
/// </para>
/// </summary>
internal static class EpisodePolicyOptions
{
    /// <summary>
    /// 这一场的策略选项。`weights` 省略 = 先验；歌轴开关照搬，`IronJawsSafetyMs` 不在
    /// <see cref="EpisodeOptions"/> 里（训练器不碰设置同步），保持包内默认。
    /// </summary>
    /// <param name="episode">推演参数。</param>
    /// <param name="weights">10 维基因组；null = 先验。</param>
    public static BardPolicyOptions ToPolicyOptions(
        this EpisodeOptions episode,
        float[]? weights = null,
        DirectiveNet? net = null) => new()
    {
        Weights = weights,
        SongPlan = episode.SongPlan,
        Net = net,
        // `--single-target` 评测：覆盖圆半径归零，覆盖数恒为 1；距离/可选中性/射程不动。
        AoeCoverageRadiusYalms = SingleTargetScope.Enabled ? 0f : BardStateProjector.DefaultAoeCoverageRadiusYalms,
    };
}

