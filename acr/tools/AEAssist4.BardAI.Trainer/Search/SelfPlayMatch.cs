using System.Globalization;

using AEAssist.ACR.BardAI.Decision;

using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>一道门的判决：过没过，以及一句能贴进决策记录的理由。</summary>
/// <param name="Passed">是否通过。</param>
/// <param name="Detail">读数与判据（一行，固定文化）。</param>
internal sealed record GateVerdict(bool Passed, string Detail);

/// <summary>
/// 一次自对弈匹配：候选对某个联赛成员，同一批副本上配对，给出 G1（威力不劣）、G2（窗伤害更好）
/// 与 G3（原则账不劣）三道判决；给了 hard set 时再加 G4（难点副本上不劣）。
///
/// <para>
/// 三条门的尺子不同，是刻意的：<br/>
/// G1 读 <c>ΔPolicyPotency</c>（**原始威力**，ACT 口径；现行训练目标是加权威力 `WeightedPotency`，两者不可混）——它保证"没有变弱"；<br/>
/// G2 读 <c>ΔPolicyDamageDealt</c>（世界结算伤害，含队伍支援窗乘区）——它让"更多技能吃爆发、
/// 爆发对得更齐"第一次变成可观测量。只加观测，不改 <c>ObjectiveValue</c>；<br/>
/// G3 读同一次重放的六条原则账（浪费 / DoT 裁剪 / 爆发覆盖 / 限制违反），原则是裁判，不是事后审计。
/// </para>
/// <para>
/// 三条都过才接受。G2 是**严格版**（2026-11-20 定）：中位伤害必须严格大于 0，
/// 威力涨、伤害跌的那一类会被拒——那正是"用对齐换威力"的反面。
/// </para>
/// </summary>
/// <param name="Challenger">候选指纹。</param>
/// <param name="Opponent">对手指纹。</param>
/// <param name="Eval">配对读数。</param>
/// <param name="Potency">G1 判决。</param>
/// <param name="Damage">G2 判决。</param>
/// <param name="Principles">G3 判决。</param>
/// <param name="HardSet">G4 判决；没有 hard set 时为 null（不参与总判决）。</param>
internal sealed record SelfPlayMatch(
    string Challenger,
    string Opponent,
    SearchEval Eval,
    GateVerdict Potency,
    GateVerdict Damage,
    GateVerdict Principles,
    GateVerdict? HardSet = null)
{
    /// <summary>门全过才算接受；给了 hard set 时 G4 也在内。</summary>
    public bool Accepted =>
        Potency.Passed && Damage.Passed && Principles.Passed && (HardSet?.Passed ?? true);
}

/// <summary>hard set 上的一条读数：哪个硬点、候选比对手多/少多少威力。</summary>
/// <param name="Entry">硬点。</param>
/// <param name="DeltaPotency">该副本上的 Δ威力（候选 − 对手）。</param>
internal sealed record HardSetObservation(HardSetEntry Entry, double DeltaPotency);

/// <summary>自对弈的判决器与执行入口。</summary>
internal static class SelfPlayJudge
{
    /// <summary>显著性阈值（与 <c>ChampionLoop</c> 的两道闸同一条）。</summary>
    public const double Alpha = 0.05d;

    /// <summary>纯判决：给一份配对读数，出两道门。</summary>
    /// <param name="challenger">候选指纹。</param>
    /// <param name="opponent">对手指纹。</param>
    /// <param name="eval">配对读数。</param>
    public static SelfPlayMatch Decide(string challenger, string opponent, SearchEval eval)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(challenger);
        ArgumentException.ThrowIfNullOrWhiteSpace(opponent);
        ArgumentNullException.ThrowIfNull(eval);

        var verdict = PrincipleGate.Judge(eval.ChallengerPrinciples, eval.OpponentPrinciples);
        return new SelfPlayMatch(
            challenger,
            opponent,
            eval,
            JudgePotency(eval),
            JudgeDamage(eval),
            new GateVerdict(verdict.Passed, verdict.Detail));
    }

    /// <summary>带 hard set 的判决：G1–G3 之外再加 G4。</summary>
    /// <param name="challenger">候选指纹。</param>
    /// <param name="opponent">对手指纹。</param>
    /// <param name="eval">配对读数。</param>
    /// <param name="hardSet">hard set 上的逐点读数。</param>
    public static SelfPlayMatch Decide(
        string challenger,
        string opponent,
        SearchEval eval,
        IReadOnlyList<HardSetObservation> hardSet)
    {
        var match = Decide(challenger, opponent, eval);
        return match with { HardSet = JudgeHardSet(hardSet) };
    }

    /// <summary>
    /// G4：hard set 上逐点不劣。n 很小（≤8），所以用逐点硬门而不是再取中位——
    /// 允许"在一个已知难点上掉一点、总体赢更多"，hard set 就失去意义了。
    /// </summary>
    /// <param name="rows">逐点读数。</param>
    public static GateVerdict JudgeHardSet(IReadOnlyList<HardSetObservation> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
            return new GateVerdict(false, "hard-set: empty (no point above the noise line)");

        var worse = rows.Where(row => row.DeltaPotency < 0d).ToList();
        var worst = rows.MinBy(row => row.DeltaPotency)!;
        var summary = string.Create(
            CultureInfo.InvariantCulture,
            $"hard-set: {(worse.Count == 0 ? "not worse" : "worse")} n={rows.Count} "
            + $"worst={worst.DeltaPotency:0.###} at={worst.Entry.Set}#{worst.Entry.Rank}");

        if (worse.Count == 0)
            return new GateVerdict(true, summary);

        var detail = string.Join(
            " | ",
            worse.Select(row => string.Create(
                CultureInfo.InvariantCulture,
                $"{row.Entry.Set}#{row.Entry.Rank} {row.Entry.Category}/{row.Entry.Lane}[{row.Entry.LaneIndex}] d={row.DeltaPotency:0.###}")));
        return new GateVerdict(false, $"{summary} {detail}");
    }

    /// <summary>在 hard set 的每个副本上配对重放，返回逐点读数（不打总判决）。</summary>
    /// <param name="dataRoot">参考序列数据根（绝对路径）。</param>
    /// <param name="hardSet">hard set。</param>
    /// <param name="landscape">`--landscape` 的值。</param>
    /// <param name="challenger">候选装配。</param>
    /// <param name="opponent">对手装配。</param>
    /// <param name="profile">基线侧的约束档。</param>
    /// <param name="threads">并行度。</param>
    /// <param name="axisFile">钉死的轴文件；null = 按集走 `--landscape`。</param>
    /// <param name="candidateProfile">候选侧的约束档；null = 与 <paramref name="profile"/> 相同（既有调用不变）。</param>
    public static IReadOnlyList<HardSetObservation> EvaluateHardSet(
        string dataRoot,
        HardSet hardSet,
        string landscape,
        PolicyAssembly challenger,
        PolicyAssembly opponent,
        BardConstraintProfile profile,
        int threads,
        string? axisFile = null,
        BardConstraintProfile? candidateProfile = null)
    {
        ArgumentNullException.ThrowIfNull(hardSet);

        var byRank = new Dictionary<(string Set, int Rank), double>();
        foreach (var group in hardSet.Entries.GroupBy(entry => entry.Set, StringComparer.Ordinal))
        {
            var ranks = group.Select(entry => entry.Rank).Distinct().ToList();
            var eval = PairedEvaluator.EvaluateRanks(
                dataRoot,
                group.Key,
                ranks,
                landscape,
                opponent,
                challenger,
                profile,
                threads,
                axisFile: axisFile,
                candidateProfile: candidateProfile);

            foreach (var replica in eval.Replicas)
                byRank[(group.Key, replica.Rank)] = replica.DeltaPotency;
        }

        return hardSet.Entries
            .Select(entry => new HardSetObservation(entry, byRank[(entry.Set, entry.Rank)]))
            .ToList();
    }

    /// <summary>在同一批副本上跑候选与对手，再判决。</summary>
    /// <param name="dataRoot">参考序列数据根（绝对路径）。</param>
    /// <param name="set">集名。</param>
    /// <param name="copies">副本数。</param>
    /// <param name="landscape">`--landscape` 的值。</param>
    /// <param name="challenger">候选装配。</param>
    /// <param name="opponent">对手装配。</param>
    /// <param name="profile">基线侧的约束档。</param>
    /// <param name="threads">并行度。</param>
    /// <param name="candidateProfile">候选侧的约束档；null = 与 <paramref name="profile"/> 相同（既有调用不变）。</param>
    public static SelfPlayMatch Evaluate(
        string dataRoot,
        string set,
        int copies,
        string landscape,
        PolicyAssembly challenger,
        PolicyAssembly opponent,
        BardConstraintProfile profile,
        int threads,
        BardConstraintProfile? candidateProfile = null)
    {
        var eval = PairedEvaluator.Evaluate(
            dataRoot, set, copies, landscape, opponent, challenger, profile, threads, candidateProfile: candidateProfile);
        return Decide(challenger.Hash, opponent.Hash, eval);
    }

    /// <summary>G1：中位威力不劣，且符号检验不支持"更差"。</summary>
    private static GateVerdict JudgePotency(SearchEval eval)
    {
        var delta = eval.PotencyDelta;
        if (!double.IsFinite(delta.Median))
            return new GateVerdict(false, "potency: no paired replicas");

        var significantlyWorse = delta.SignTestPValue <= Alpha && delta.Negative > delta.Positive;
        var passed = delta.Median >= 0d && !significantlyWorse;
        return new GateVerdict(passed, string.Create(
            CultureInfo.InvariantCulture,
            $"potency: {(passed ? "not worse" : "worse")} median={delta.Median:0.###} "
            + $"dRatio={eval.RatioDelta.Median:0.#####} p={delta.SignTestPValue:0.####} "
            + $"pos={delta.Positive} neg={delta.Negative} zero={delta.Zero}"));
    }

    /// <summary>G2（严格版）：中位结算伤害严格大于 0。</summary>
    private static GateVerdict JudgeDamage(SearchEval eval)
    {
        var delta = eval.DamageDelta;
        if (!double.IsFinite(delta.Median))
            return new GateVerdict(false, "damage: no paired replicas");

        var passed = delta.Median > 0d;
        return new GateVerdict(passed, string.Create(
            CultureInfo.InvariantCulture,
            $"damage: {(passed ? "more" : "not more")} median={delta.Median:0.###} "
            + $"p={delta.SignTestPValue:0.####} pos={delta.Positive} neg={delta.Negative} zero={delta.Zero}"));
    }
}
