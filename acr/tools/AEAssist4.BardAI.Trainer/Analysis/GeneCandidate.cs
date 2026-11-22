using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个基因候选：种类 + 参数 + 依据（哪些 ledger 模式、多少条、多少悔值）。
///
/// <para>
/// 同一条基因（种类 + 参数相同）即使由多条模式分别提出，也只留一个候选、把模式并进依据：
/// 否则配对会重复跑同一个基因，而报告看起来像"有五条结论"。合并后的排序仍按总悔值降序。
/// </para>
/// <para>
/// 触发条件与"为什么等机制"不存字符串：两者都能从 <see cref="Evidence"/> 与
/// <see cref="Mechanism"/> 复原，文案只在报告渲染器里出现一次（数据层不带中文）。
/// </para>
/// </summary>
internal sealed record GeneCandidate(
    int Index,
    GeneCandidateKind Kind,
    string Parameter,
    GeneWeaveOrder? Order,
    GeneScheduleEdit? Schedule,
    IReadOnlyList<GenePattern> Evidence,
    GeneMechanismReason? Mechanism)
{
    /// <summary>候选编号（报告里的 `C01`）。</summary>
    public string Id => string.Create(CultureInfo.InvariantCulture, $"C{Index:00}");

    /// <summary>报告里的种类名。</summary>
    public string KindName => Kind switch
    {
        GeneCandidateKind.WeaveOrder => "weave-order",
        GeneCandidateKind.BurstOffset => "burst-offset",
        GeneCandidateKind.ApexHold => "apex-hold",
        GeneCandidateKind.SongCutLead => "song-cut-lead",
        _ => "needs-mechanism"
    };

    /// <summary>可评条目合计（= 支持度）。</summary>
    public int Support
    {
        get
        {
            var support = 0;
            foreach (var pattern in Evidence)
                support += pattern.ScoredCount;
            return support;
        }
    }

    /// <summary>总悔值合计。</summary>
    public double TotalRegret
    {
        get
        {
            var total = 0d;
            foreach (var pattern in Evidence)
                total += pattern.TotalRegret;
            return total;
        }
    }

    /// <summary>依据的可读摘要：每条模式一段 `动作对 ×条数 @相位桶`。</summary>
    public string EvidenceSummary => string.Join(
        "; ",
        Evidence.Select(pattern => string.Create(
            CultureInfo.InvariantCulture,
            $"{pattern.ActionPair} x{pattern.Count} @ {pattern.Phase}")));

    /// <summary>依据覆盖的相位桶（去重、保持首次出现顺序）。</summary>
    public IReadOnlyList<string> Phases
    {
        get
        {
            var phases = new List<string>(Evidence.Count);
            foreach (var pattern in Evidence)
            {
                if (!phases.Contains(pattern.Phase, StringComparer.Ordinal))
                    phases.Add(pattern.Phase);
            }

            return phases;
        }
    }
}
