using System.Globalization;
using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-c 候选词表：由训练集标签的候选键（Kind|ActionId|Target|TimingOffsetMs）去重后按字典序排序得到，下标即模型的类下标。
/// 只收录闭环可实现的候选：NONE；或无目标切换、动作非 AoE 且在模拟技能表中的动作（Reference / Timing / Delay）。
/// Target（换目标）候选因闭环为单目标而排除。
/// </summary>
public sealed class LearnedPolicyCandidateVocabulary
{
    private readonly LearnedLabelCandidate[] _candidates;
    private readonly Dictionary<string, int> _index;

    private LearnedPolicyCandidateVocabulary(LearnedLabelCandidate[] candidates, Dictionary<string, int> index)
    {
        _candidates = candidates;
        _index = index;
    }

    /// <summary>词表大小（类数）。</summary>
    public int Count => _candidates.Length;

    /// <summary>按下标取候选的代表（同键的第一个出现）。</summary>
    public LearnedLabelCandidate Candidate(int index) => _candidates[index];

    /// <summary>全部键（按下标顺序，报告用）。</summary>
    public IReadOnlyList<string> Keys => _candidates.Select(KeyOf).ToList();

    /// <summary>候选的键字符串（四元组的稳定文本形式）。</summary>
    public static string KeyOf(LearnedLabelCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return FormattableString.Invariant($"{candidate.Kind}|{candidate.ActionId}|{candidate.Target ?? string.Empty}|{candidate.TimingOffsetMs}");
    }

    /// <summary>闭环可实现的候选（按当前进程口径 <see cref="AoeHandlingScope.Current"/>）。</summary>
    public static bool IsRealizable(LearnedLabelCandidate candidate) => IsRealizable(candidate, AoeHandlingScope.Current);

    /// <summary>
    /// 闭环可实现的候选：NONE，或无目标切换、且在模拟技能表中的动作；AoE 动作在 <see cref="AoeHandling.Excluded"/> 下排除，
    /// 在 <see cref="AoeHandling.SingleTargetUniform"/> 下按单体进入词表。
    /// </summary>
    public static bool IsRealizable(LearnedLabelCandidate candidate, AoeHandling mode)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.Kind == LearnedCeilingCandidateKind.None)
            return true;
        if (candidate.Target is not null)
            return false;
        return Pi0Candidates.TryActionOf(candidate.ActionId, out var action) && Pi0Candidates.IsEligible(action, mode);
    }

    /// <summary>由标签行构建词表（只取可实现候选，去重，字典序）。</summary>
    public static LearnedPolicyCandidateVocabulary FromRows(IEnumerable<LearnedLabelRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var map = new SortedDictionary<string, LearnedLabelCandidate>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            foreach (var candidate in row.Candidates)
            {
                if (!IsRealizable(candidate))
                    continue;
                var key = KeyOf(candidate);
                if (!map.ContainsKey(key))
                    map[key] = candidate;
            }
        }

        var candidates = map.Values.ToArray();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < candidates.Length; i++)
            index[KeyOf(candidates[i])] = i;
        return new LearnedPolicyCandidateVocabulary(candidates, index);
    }

    /// <summary>候选是否在词表内，在则给出下标。</summary>
    public bool TryIndexOf(LearnedLabelCandidate candidate, out int index)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return _index.TryGetValue(KeyOf(candidate), out index);
    }
}
