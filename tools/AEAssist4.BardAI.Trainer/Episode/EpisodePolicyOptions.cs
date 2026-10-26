using AEAssist.ACR.BardAI.Ai;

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
    public static BardPolicyOptions ToPolicyOptions(this EpisodeOptions episode, float[]? weights = null) => new()
    {
        Weights = weights,
        BeamDepth = episode.BeamDepth,
        BeamWidth = episode.BeamWidth,
        OgcdPerSlot = episode.OgcdPerSlot,
        GcdBranches = episode.GcdBranches,
        WindowPlan = episode.WindowPlan,
        SongPlan = episode.SongPlan,
        ForceWindowMs = episode.ForceWindowMs,
        // D3：价格层是 opt-in 的纯值；null（默认）时策略叶子与没有这一层时逐位相同。
        Prices = episode.Prices,
        // D4：价值层同一条纪律——null（默认）时叶分与没有这一层时逐位相同。
        Utility = episode.Utility,
    };
}
