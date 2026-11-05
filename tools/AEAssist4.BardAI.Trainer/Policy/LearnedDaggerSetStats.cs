namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>一轮某集的计数：副本数、探索错误数、ε/贪心/NONE 次数、标签行的保留与丢弃。</summary>
/// <param name="Set">集名。</param>
/// <param name="Parses">参与探索的副本（parse）数。</param>
/// <param name="ExploreErrors">探索抛异常而跳过的副本数（应为 0）。</param>
/// <param name="EpsilonPicks">ε 随机偏离次数（全集合计）。</param>
/// <param name="GreedyPicks">argmax 次数。</param>
/// <param name="NoneChoices">NONE 次数。</param>
/// <param name="DecisionRecords">提交决策点记录数。</param>
/// <param name="MissedSubmissions">无法单独记录的同帧提交次数。</param>
/// <param name="LabelRows">标签行总数（= 切点数）。</param>
/// <param name="Kept">括号保留行数。</param>
/// <param name="Discarded">括号丢弃行数（BracketDisagree）。</param>
public sealed record LearnedDaggerSetStats(
    string Set,
    int Parses,
    int ExploreErrors,
    int EpsilonPicks,
    int GreedyPicks,
    int NoneChoices,
    int DecisionRecords,
    int MissedSubmissions,
    int LabelRows,
    int Kept,
    int Discarded);
