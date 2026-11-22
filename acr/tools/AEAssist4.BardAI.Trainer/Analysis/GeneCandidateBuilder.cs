using System.Globalization;

using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 模式 → 基因候选的唯一分类规则。规则只用三样事实：模式自己的车道 / 族对 / 动作对、
/// 出厂排班里"哪些动作是窗头 / 歌轴 / 绝峰箭"、以及 ledger 有没有给贪心动作。
///
/// <para>
/// 顺序是刻意排的，读起来就是判据：
/// <list type="number">
/// <item>贪心这一帧没出手（`idle`）→ 没有可覆盖的对象，只能等机制。</item>
/// <item>oGCD 车道、贪心打的是窗头、重解选了别的 → `burst-offset`：窗头这一件落在了不该落的拍上。</item>
/// <item>oGCD 车道其余情况 → `weave-order`：同一 GCD 内两发的先后（族不同就写族级，同族写动作级）。</item>
/// <item>GCD 车道且涉及绝峰箭 → `apex-hold`：贪心先兑现就加宽暂缓门槛，重解想兑现就收窄。</item>
/// <item>GCD 车道且涉及歌 → `song-cut-lead`（今天到不了：歌是 oGCD，ledger 里没有 GCD 车道的歌）。</item>
/// <item>其余 GCD 车道 → 只能等机制：这四档基因都不表达"GCD 该打哪一发"。</item>
/// </list>
/// 步长固定一个 GCD 槽位（2500 ms）：排班的偏移本来就是按拍写的，这是最小的、可解释的一格；
/// 不按悔值大小反推阈值——那等于拿报告里的数字当参数，配对验证就失去意义。
/// </para>
/// </summary>
internal static class GeneCandidateBuilder
{
    /// <summary>参数步长：一个 GCD 槽位（与 `SchedulePlan` 的偏移单位同一口径）。</summary>
    private const long StepMs = 2_500;

    // 三组动作从出厂排班读：窗头、歌轴、绝峰箭。改排班就跟着改，不另写一份名单。
    private static readonly HashSet<uint> BurstHeadIds =
        [.. SchedulePlan.Default.BurstHead.Select(static step => step.ActionId)];

    private static readonly HashSet<uint> SongIds =
        [.. SchedulePlan.Default.SongAxis.Select(static step => step.ActionId)];

    private static readonly uint ApexId = SchedulePlan.Default.ApexHold?.ActionId ?? 0;

    /// <summary>把通过门槛的模式分类成候选（按总悔值排序、按参数去重、按上限截断）。</summary>
    public static GeneCandidateSet Build(IReadOnlyList<GenePattern> patterns, int maxCandidates)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        if (maxCandidates < 1)
            throw new ArgumentOutOfRangeException(nameof(maxCandidates), maxCandidates, "At least one candidate.");

        var mechanisms = new List<GeneCandidate>();
        var order = new List<string>(patterns.Count);
        var drafts = new Dictionary<string, GeneDraft>(StringComparer.Ordinal);
        var evidence = new Dictionary<string, List<GenePattern>>(StringComparer.Ordinal);
        var noDifference = 0;

        foreach (var pattern in patterns)
        {
            // 贪心与重解选了同一个动作：模式成立但没有可挖掘的差异（regret 恒 0），不产生候选。
            if (string.Equals(pattern.GreedyKey, pattern.BestKey, StringComparison.Ordinal))
            {
                noDifference++;
                continue;
            }

            if (Classify(pattern) is not { } draft)
            {
                mechanisms.Add(new GeneCandidate(
                    mechanisms.Count + 1,
                    GeneCandidateKind.NeedsMechanism,
                    "n/a",
                    null,
                    null,
                    [pattern],
                    MechanismReason(pattern)));
                continue;
            }

            if (!drafts.ContainsKey(draft.Key))
            {
                drafts[draft.Key] = draft;
                evidence[draft.Key] = [];
                order.Add(draft.Key);
            }

            evidence[draft.Key].Add(pattern);
        }

        var ranked = order
            .Select(key => new GeneCandidate(
                0,
                drafts[key].Kind,
                drafts[key].Parameter,
                drafts[key].Order,
                drafts[key].Schedule,
                evidence[key],
                null))
            .OrderByDescending(static candidate => candidate.TotalRegret)
            .ThenByDescending(static candidate => candidate.Support)
            .ThenBy(static candidate => candidate.KindName, StringComparer.Ordinal)
            .ThenBy(static candidate => candidate.Parameter, StringComparer.Ordinal)
            .ToList();

        var kept = new List<GeneCandidate>(Math.Min(ranked.Count, maxCandidates));
        for (var index = 0; index < ranked.Count && index < maxCandidates; index++)
            kept.Add(ranked[index] with { Index = index + 1 });

        return new GeneCandidateSet(kept, mechanisms, noDifference, ranked.Count - kept.Count);
    }

    // 一条模式的分类；null = 只能等机制。不是 private：报告要拿它判断"这条模式是可执行的、
    // 只是 ledger 覆盖不足"，否则"不能判"与"没机制"会混成一句。
    internal static GeneDraft? Classify(GenePattern pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (!GeneFamilies.TryResolve(pattern.GreedyKey, out var greedy)
            || !GeneFamilies.TryResolve(pattern.BestKey, out var best))
            return null;

        var greedyId = BardActions.Of(greedy).CanonicalId;
        var bestId = BardActions.Of(best).CanonicalId;
        var greedyKey = BardActions.Of(greedy).Key.Value;
        var bestKey = BardActions.Of(best).Key.Value;

        if (pattern.IsOgcd)
        {
            return ClassifyOgcd(
                greedy,
                best,
                pattern.GreedyFamily,
                pattern.BestFamily,
                greedyId,
                bestId,
                greedyKey,
                bestKey);
        }

        return ClassifyGcd(greedyId, bestId);
    }

    private static GeneDraft ClassifyOgcd(
        BardAction greedy,
        BardAction best,
        GeneFamily greedyFamily,
        GeneFamily bestFamily,
        uint greedyId,
        uint bestId,
        string greedyKey,
        string bestKey)
    {
        // 窗头某一件被重解换掉 → 它落在了不该落的拍上：往后再挪一拍。
        if (BurstHeadIds.Contains(greedyId) && !BurstHeadIds.Contains(bestId))
        {
            var edit = GeneScheduleEdit.Offset(greedyId, delta: 1);
            return new GeneDraft(
                string.Create(CultureInfo.InvariantCulture, $"offset:{greedyId}:+1"),
                GeneCandidateKind.BurstOffset,
                edit.Describe(),
                null,
                edit);
        }

        // 重解想在这里交窗头、贪心交的是别的 → 先后偏好（不是偏移：窗头这一拍本来就用得上）。
        if (BurstHeadIds.Contains(bestId) && !BurstHeadIds.Contains(greedyId))
        {
            var order = GeneWeaveOrder.Action(best, greedy);
            return new GeneDraft(
                string.Create(CultureInfo.InvariantCulture, $"order-action:{bestKey}:{greedyKey}"),
                GeneCandidateKind.WeaveOrder,
                order.Describe(),
                order,
                null);
        }

        // 其余 oGCD 模式：族不同写族级先后，同族写具体动作先后。
        if (bestFamily != greedyFamily)
        {
            var familyLevel = GeneWeaveOrder.Family(bestFamily, greedyFamily);
            return new GeneDraft(
                string.Create(CultureInfo.InvariantCulture,
                    $"order-family:{GeneFamilies.Name(bestFamily)}:"
                    + $"{GeneFamilies.Name(greedyFamily)}"),
                GeneCandidateKind.WeaveOrder,
                familyLevel.Describe(),
                familyLevel,
                null);
        }

        var actionLevel = GeneWeaveOrder.Action(best, greedy);
        return new GeneDraft(
            string.Create(CultureInfo.InvariantCulture, $"order-action:{bestKey}:{greedyKey}"),
            GeneCandidateKind.WeaveOrder,
            actionLevel.Describe(),
            actionLevel,
            null);
    }

    private static GeneDraft? ClassifyGcd(uint greedyId, uint bestId)
    {
        if (ApexId != 0 && (greedyId == ApexId || bestId == ApexId))
        {
            // 贪心先兑现绝峰箭、重解想再等 → 加宽暂缓；重解想兑现、贪心没打 → 收窄。
            var delta = greedyId == ApexId ? StepMs : -StepMs;
            var edit = GeneScheduleEdit.Apex(ApexId, delta);
            return new GeneDraft(
                string.Create(CultureInfo.InvariantCulture, $"apex:{delta:+0;-0}"),
                GeneCandidateKind.ApexHold,
                edit.Describe(),
                null,
                edit);
        }

        if (SongIds.Contains(greedyId) || SongIds.Contains(bestId))
        {
            var songId = SongIds.Contains(greedyId) ? greedyId : bestId;
            var delta = SongIds.Contains(greedyId) ? -StepMs : StepMs;
            var edit = GeneScheduleEdit.CutLead(songId, delta);
            return new GeneDraft(
                string.Create(CultureInfo.InvariantCulture, $"cut:{songId}:{delta:+0;-0}"),
                GeneCandidateKind.SongCutLead,
                edit.Describe(),
                null,
                edit);
        }

        return null;
    }

    // 只能等机制的理由分类（文案在报告渲染器里）。
    private static GeneMechanismReason MechanismReason(GenePattern pattern)
    {
        if (pattern.GreedyFamily == GeneFamily.Dot || pattern.BestFamily == GeneFamily.Dot)
            return GeneMechanismReason.DotTrade;
        if (pattern.GreedyFamily == GeneFamily.Proc || pattern.BestFamily == GeneFamily.Proc)
            return GeneMechanismReason.ProcTrade;
        return GeneMechanismReason.GcdOrdering;
    }
}
