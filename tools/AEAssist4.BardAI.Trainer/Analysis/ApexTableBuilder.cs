using AEAssist.ACR.BardAI.Decision;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 建一个点的结果：表项 + 重放次数 + 叶子数 + 失败原因（失败不抛，交给报告记一行）。
/// <c>OutsideWindow</c> 表示这个点在 prefixes 窗口之外，前缀差额结构性为 0，根本没跑重放。
/// </summary>
internal sealed record ApexPointOutcome(
    ApexTableEntry? Entry,
    int Replays,
    int Leaves,
    string? Error,
    bool OutsideWindow = false);

/// <summary>
/// 可达状态表的构建：对**每一个真实出现过的决策点**跑一遍与 `analyze apex` 相同的三槽穷举，
/// 把"这三格的最优序列"连同它的键一起收进表。
///
/// <para>
/// 与 `analyze apex` 的口径完全一致（同一套 DFS、同一把前缀尺子、同一条 identity 检查），
/// 唯一的区别是**入口键**：穷举的起点是基线轨迹上这一段的段首时刻，而键取段尾那次决策的状态
/// （段尾才是真正交出去的决策，见 <see cref="ApexCastSegment"/>）。因此表里每一行都是
/// "在状态 K 下，这三格最优是 S，量到 +Δ"—— 键是可达的（它来自一条真轨迹），值是重放量出来的。
/// </para>
/// </summary>
internal static class ApexTableBuilder
{
    /// <summary>一次重放读数（内部用）。</summary>
    private sealed record Probe(double Prefix, GreedyCandidate[]? CapturedDomain, long[] SlotAtMs);

    /// <summary>建一个点的表项（默认三槽，与 `analyze apex` 同口径）。</summary>
    internal static ApexPointOutcome Build(
        FflogsReferenceSequence parse,
        string set,
        ScenarioLandscape scale,
        ApexCastSegment segment,
        IReadOnlyList<ApexCastSegment> casts,
        long prefixMs,
        int advanceSlackMs,
        int maxReplays,
        bool verifyFullLength,
        Action<string>? log) =>
        Build(parse, set, scale, segment, casts, prefixMs, advanceSlackMs, maxReplays, verifyFullLength, 3, log);

    /// <summary>建一个点的表项，链长由 <paramref name="slots"/> 指定（1..3）。</summary>
    internal static ApexPointOutcome Build(
        FflogsReferenceSequence parse,
        string set,
        ScenarioLandscape scale,
        ApexCastSegment segment,
        IReadOnlyList<ApexCastSegment> casts,
        long prefixMs,
        int advanceSlackMs,
        int maxReplays,
        bool verifyFullLength,
        int slots,
        Action<string>? log)
    {
        if (segment.Candidates.Length == 0)
            return new ApexPointOutcome(null, 0, 0, "the decision point has an empty domain.");

        // 决策时刻已经在前缀窗口之后：伤害不可能倒流到窗口里，这个点对前缀的差额结构性为 0。
        // 这类点不进表（进表只会带来 0 收益的强制），也不算失败。
        if (prefixMs > 0 && segment.FirstAtMs >= prefixMs)
        {
            return new ApexPointOutcome(
                null,
                0,
                0,
                "the decision point sits at or after the prefix window; its prefix delta is structurally zero.",
                OutsideWindow: true);
        }

        var order = new GreedyCandidate[slots];
        var best = new GreedyCandidate[slots];
        var bestSlots = new long[slots];
        var bestPrefix = double.NegativeInfinity;
        var leaves = 0;
        var replays = 0;
        string? failure = null;

        void Walk(int depth, GreedyCandidate[] domain)
        {
            foreach (var candidate in domain)
            {
                if (failure is not null)
                    return;
                if (replays >= maxReplays)
                {
                    failure = $"the point exceeded --max-replays ({maxReplays}).";
                    return;
                }

                order[depth] = candidate;
                var sequence = order.Take(depth + 1).ToArray();
                var probe = Replay(parse, set, scale, sequence, segment.FirstAtMs,
                    depth < slots - 1 ? depth + 1 : -1, prefixMs, advanceSlackMs);
                replays++;
                if (probe is null)
                    continue;

                if (depth < slots - 1)
                {
                    if (probe.CapturedDomain is { Length: > 0 } captured)
                        Walk(depth + 1, captured);
                    continue;
                }

                if (!IsGcdSpaced(probe.SlotAtMs))
                    continue;

                leaves++;
                if (probe.Prefix <= bestPrefix)
                    continue;

                bestPrefix = probe.Prefix;
                Array.Copy(order, best, slots);
                Array.Copy(probe.SlotAtMs, bestSlots, slots);
            }
        }

        Walk(0, segment.Candidates);

        if (failure is not null)
            return new ApexPointOutcome(null, replays, leaves, failure);
        if (leaves == 0)
            return new ApexPointOutcome(null, replays, leaves, "the point produced no legal three-cast sequence.");

        // 基线三连必须能逐位复现基线前缀：这是"搜到的赢家确实比基线好"的前提，
        // 也是把"解错了"和"尺子错了"分开的唯一办法（m5 §6.3）。
        var baselinePrefix = double.NaN;
        var baseline = BaselineSequence(casts, segment.Index, slots);
        if (baseline is not null)
        {
            var probe = Replay(parse, set, scale, baseline, segment.FirstAtMs, -1, prefixMs, advanceSlackMs);
            replays++;
            if (probe is not null && IsGcdSpaced(probe.SlotAtMs))
                baselinePrefix = probe.Prefix;
        }

        if (double.IsNaN(baselinePrefix))
        {
            return new ApexPointOutcome(null, replays, leaves,
                $"the baseline three-cast sequence at {set} cast#{segment.Index} did not replay.");
        }

        if (verifyFullLength)
        {
            // 只用前缀尺子量的赢家，必须用"整场重放"再量一遍**同一个前缀窗口**：
            // 截断跑省掉的是时间轴后半段，不是尺子。
            var full = Replay(parse, set, scale, best, segment.FirstAtMs, -1, prefixMs, advanceSlackMs, fullLength: true);
            replays++;
            if (full is null)
            {
                return new ApexPointOutcome(null, replays, leaves,
                    $"the winner at {set} cast#{segment.Index} did not replay full length.");
            }

            if (Math.Abs(full.Prefix - bestPrefix) > 1e-6)
            {
                return new ApexPointOutcome(null, replays, leaves,
                    $"the winner at {set} cast#{segment.Index} reads {full.Prefix:F4} on the full-length ruler "
                    + $"and {bestPrefix:F4} on the truncated ruler; the two rulers must agree.");
            }
        }

        var steps = new ApexTableStep[slots];
        for (var slot = 0; slot < slots; slot++)
            steps[slot] = ApexTableStep.FromCandidate(best[slot], bestSlots[slot]);

        log?.Invoke($"  {set} cast#{segment.Index} leaves={leaves} replays={replays} "
            + $"prefix {baselinePrefix:F1} -> {bestPrefix:F1}");

        var entry = new ApexTableEntry(
            set,
            segment.Index,
            segment.LastAtMs,
            segment.Key,
            segment.CoarseKey,
            segment.Candidates.Length,
            baselinePrefix,
            bestPrefix,
            leaves,
            bestSlots,
            steps);
        return new ApexPointOutcome(entry, replays, leaves, null);
    }

    /// <summary>基线在这一段起的连续 <paramref name="slots"/> 格（段 i / i+1 / … 各自选中的候选）。</summary>
    private static GreedyCandidate[]? BaselineSequence(IReadOnlyList<ApexCastSegment> casts, int index, int slots)
    {
        if (index + slots - 1 >= casts.Count)
            return null;

        var sequence = new GreedyCandidate[slots];
        for (var slot = 0; slot < slots; slot++)
        {
            if (casts[index + slot].Selected is not { } selected)
                return null;
            sequence[slot] = selected;
        }

        return sequence;
    }

    // 每一格必须真的落在不同的 GCD 上：相邻 ≥1 秒且首格不是 0 时刻。
    private static bool IsGcdSpaced(long[] slotAtMs)
    {
        if (slotAtMs.Length == 0 || slotAtMs[0] <= 0)
            return false;
        for (var index = 1; index < slotAtMs.Length; index++)
        {
            if (slotAtMs[index] - slotAtMs[index - 1] < SequencePolicy.CastGapMs)
                return false;
        }

        return true;
    }

    // 一条序列的重放；异常/世界报错都折成 null（与 spike 的 Probe.Failed 同口径）。
    // `fullLength` 只影响推进上限（null = 跑完整场），前缀窗口始终按 prefixMs 读。
    private static Probe? Replay(
        FflogsReferenceSequence parse,
        string set,
        ScenarioLandscape scale,
        GreedyCandidate[] sequence,
        long firstAtMs,
        int captureSlot,
        long prefixMs,
        int advanceSlackMs,
        bool fullLength = false)
    {
        try
        {
            var policy = new SequencePolicy(new GreedyPolicy(), PlanActionKind.Gcd, firstAtMs, sequence, captureSlot);
            var reading = ScenarioRunner.Run(
                parse,
                set,
                policy,
                landscape: scale,
                windowMs: DeviationPrefix.Window(prefixMs),
                advanceLimitMs: fullLength || prefixMs <= 0 ? null : prefixMs + advanceSlackMs,
                includeReference: false);
            if (reading.Error is not null)
                return null;

            return new Probe(
                DeviationPrefix.Of(reading),
                policy.CapturedDomain,
                policy.SlotAtMs.ToArray());
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }
}
