using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **训练器唯一的策略装配映射**：<see cref="EpisodeOptions"/> 里真有的决策开关 → <see cref="BardPolicyOptions"/>。
/// 只搬字段，不改语义；没映射的字段（时长、时间轴、起手、运气脚本、观察窗）不是策略装配参数，
/// 由 <see cref="BardEpisodeRunner"/> 自己消费。
/// </summary>
internal static class EpisodePolicyOptions
{
    /// <summary>
    /// 这一场的策略选项。`weights` 省略 = 先验；束搜索与开窗开关逐项照搬，`IronJawsSafetyMs` 不在
    /// <see cref="EpisodeOptions"/> 里（训练器不碰设置同步），保持包内默认。
    /// </summary>
    /// <param name="episode">推演参数。</param>
    /// <param name="weights">10 维基因组；null = 先验。</param>
    /// <param name="valueModel">
    /// 装上去的离线价值模型；null = 闭式兜底。
    ///
    /// <para>
    /// **默认 null，只有 <c>plan-model-reading</c> 的候选臂传非 null。** 训练与评估的读数要与历史
    /// 逐位可比，而给了模型就会换掉 <c>EstimateReturnToGo</c> 那一支、整体平移读数；于是"装模型"
    /// 必须是一条显式的对照臂，不能是某个开关顺手带上的副作用。
    /// </para>
    /// </param>
    public static BardPolicyOptions ToPolicyOptions(
        this EpisodeOptions episode, float[]? weights = null, LoadedPlanModel? valueModel = null) => new()
    {
        Weights = weights,
        BeamDepth = episode.BeamDepth,
        BeamWidth = episode.BeamWidth,
        OgcdPerSlot = episode.OgcdPerSlot,
        GcdBranches = episode.GcdBranches,
        WindowPlan = episode.WindowPlan,
        SongPlan = episode.SongPlan,
        ForceWindowMs = episode.ForceWindowMs,
        ValueModel = valueModel,
        CandidatePrior = episode.CandidatePrior,
    };
}

