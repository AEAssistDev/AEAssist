using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-d 一集一轮：每份 parse 先做一次 ε-贪心探索得到探索轨迹，再在轨迹上按 P2-b 同一切点采样（每 parse 上限 <see cref="LearnedDaggerRoundOptions.StatesPerParse"/>）
/// 与同一套反事实标签（M = <see cref="LearnedDaggerRoundOptions.Seeds"/> CRN 续跑、括号判定）打标。
/// 状态来源只有调用方传入的 parse；本类不读任何文件。
/// </summary>
public static class LearnedDaggerSetRunner
{
    /// <summary>对一集的全部 parse 跑一轮探索 + 打标。<paramref name="setIndex"/> 决定 CRN 种子家族（与 <see cref="LearnedDaggerConstants.CanonicalSets"/> 对齐）。</summary>
    public static LearnedDaggerSetRun Run(
        string set,
        int setIndex,
        IReadOnlyList<FflogsReferenceSequence> parses,
        LearnedPolicyModel model,
        LearnedPolicyCandidateVocabulary vocabulary,
        LearnedDaggerRoundOptions options)
    {
        ArgumentException.ThrowIfNullOrEmpty(set);
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(options);

        var rows = new List<LearnedLabelRow>();
        var errors = 0;
        var epsilon = 0;
        var greedy = 0;
        var none = 0;
        var decisions = 0;
        var missed = 0;
        foreach (var parse in parses)
        {
            LearnedDaggerExplorationResult explored;
            try
            {
                var exploreSeed = LearnedCeilingSeeds.For(
                    LearnedDaggerConstants.BaseSeed, setIndex, parse.Rank, LearnedDaggerConstants.ExploreGcdIndex, 0);
                explored = LearnedDaggerExplorer.Explore(parse, model, vocabulary, options.EpsilonPercent, exploreSeed);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
            {
                errors++;
                continue;
            }

            epsilon += explored.EpsilonPicks;
            greedy += explored.GreedyPicks;
            none += explored.NoneChoices;
            decisions += explored.DecisionRecords;
            missed += explored.MissedSubmissions;

            // 切点取自探索轨迹（策略实际到达的状态），种子键与探索种子不重叠。
            var trajectory = explored.Trajectory;
            var cutSeed = LearnedCeilingSeeds.For(
                LearnedDaggerConstants.BaseSeed, setIndex, parse.Rank, LearnedDaggerConstants.CutGcdIndex, 0);
            var cuts = LearnedLabelCutSampler.Select(trajectory, options.StatesPerParse, cutSeed);
            rows.AddRange(LearnedLabelEvaluator.EvaluateCuts(
                trajectory, set, setIndex, cuts, options.Seeds, LearnedDaggerConstants.BaseSeed));
        }

        var kept = rows.Count(row => row.Bracket == LearnedLabelBracketStatus.Kept);
        var stats = new LearnedDaggerSetStats(
            set,
            parses.Count,
            errors,
            epsilon,
            greedy,
            none,
            decisions,
            missed,
            rows.Count,
            kept,
            rows.Count - kept);
        return new LearnedDaggerSetRun(rows, stats);
    }
}
