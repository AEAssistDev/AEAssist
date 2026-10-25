using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 五原则 KPI 计算器（A3）：把一场 episode 的 <see cref="BardKpiInput"/> 折成一份
/// <see cref="BardKpiReport"/>。指标定义、分母与未测写法以
/// <c>docs/contracts/brd-kpi-v1.md</c> 为准；这里只做算术，不读世界、不读时钟、不读文件。
/// 帧下标 0..N-1，<c>dt(i) = frames[i+1].AtMs - frames[i].AtMs</c>（最后一帧 0），
/// <c>activeDt(i) = dt(i) - max(0, forcedIdle[i+1] - forcedIdle[i])</c>；积分类指标只在 activeDt 上积。
/// 采样不足两帧（没有可用采样）时所有本来可测的指标都写 <c>untested</c> + "no KPI samples"，不补 0。
/// </summary>
public static class BardKpiCalculator
{
    /// <summary>公式版本：定义（分母 / 窗口 / 加权方式）一变就升版本，实现重构不升。</summary>
    public const string FormulaVersion = "brd-kpi-v1";

    internal const string NoSamplesReason = "no KPI samples";

    internal const string MuseGcdsReason =
        "Army's Muse (10 s status, id 1932) is not exposed by BardState or the gauge fields.";

    internal const string MuseGcdVariantReason =
        "burst-overlap-gcds 8-GCD variant is untested: Army's Muse is not exposed by BardState or the gauge fields.";

    internal const string ControlBlockedGcdsReason =
        "needs a counterfactual decision channel; the KPI sample set has no second decision path.";

    internal const string IdleAlignedFallbackReason =
        "no reference set (A6); wait-to-next-burst-window fallback not implemented";

    internal const string AbcUptimeApproximation =
        "abc-uptime uses the world's effective GCD recast; the reference side derives it from the replayed GCD intervals";

    // 每个爆发窗期望的 GCD 数（契约 v1 恒 7；8 GCD 的军神变体未测）。
    internal const int ExpectedGcdsPerBurstWindow = 7;

    /// <summary>
    /// 计算一场 episode 的五原则报告。各原则的读数分别由
    /// <see cref="BardKpiBurstCalculator"/> / <see cref="BardKpiIdleCalculator"/> /
    /// <see cref="BardKpiDotCalculator"/> / <see cref="BardKpiDetailCalculator"/> 产出，
    /// 本方法只负责排序、汇总与"没有采样"这一条退化路径。
    /// </summary>
    /// <param name="input">这一场的输入；<see cref="BardKpiInput.Samples"/> 必须非 null。</param>
    public static BardKpiReport Calculate(BardKpiInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Samples is null)
            throw new ArgumentException("KPI input carries no samples.", nameof(input));

        var draft = new Draft(input);
        if (input.Samples.Frames.Count < 2)
        {
            AddNoSamples(draft);
            return draft.Build();
        }

        BardKpiBurstCalculator.Calculate(input, draft);
        BardKpiIdleCalculator.Calculate(input, draft);
        BardKpiDotCalculator.Calculate(input, draft);
        BardKpiDetailCalculator.Calculate(input, draft);
        return draft.Build();
    }

    // 没有可用采样：所有本来可测的指标一律 untested（不补 0、不产出窗口 / 逐动作行），
    // 两条本来就未测的指标保留契约原因。顺序与正常路径一致，报告 diff 才可比。
    private static void AddNoSamples(Draft draft)
    {
        draft.AddMetric(BardKpiMetric.Untested("burst-overlap-gcds", BardKpiDirection.Higher, "count", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("burst-window-actions", BardKpiDirection.Lower, "count", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("party-align-share", BardKpiDirection.Higher, "ratio", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("own-buff-align-share", BardKpiDirection.Higher, "ratio", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("muse-gcds", BardKpiDirection.Higher, "count", MuseGcdsReason));
        draft.AddMetric(BardKpiMetric.Untested("abc-uptime", BardKpiDirection.Higher, "ratio", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("idle-free", BardKpiDirection.Lower, "casts", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("idle-aligned", BardKpiDirection.Lower, "casts", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("empyreal-drift", BardKpiDirection.Lower, "count", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("first-use-offset", BardKpiDirection.Lower, "count", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("dot-uptime", BardKpiDirection.Higher, "ratio", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("dot-clip-per-min", BardKpiDirection.Lower, "seconds/min", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("dot-snapshot-net", BardKpiDirection.Higher, "potency", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("refulgent-proc-waste", BardKpiDirection.Lower, "count", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("aoe-choice", BardKpiDirection.Lower, "count", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("resource-waste", BardKpiDirection.Report, "count", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("wasted-burst-ms", BardKpiDirection.Lower, "ms", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("control-violations", BardKpiDirection.Lower, "count", NoSamplesReason));
        draft.AddMetric(BardKpiMetric.Untested("control-blocked-gcds", BardKpiDirection.Lower, "count", ControlBlockedGcdsReason));
        draft.AddUntestedReason(MuseGcdVariantReason);
        draft.AddUntestedReason(IdleAlignedFallbackReason);
    }

    // ── 帧口径的公共算术（所有原则共用，避免各写一份分母）────────────────────────

    // 第 index 帧到下一帧的时长；最后一帧 0。
    internal static long Dt(IReadOnlyList<BardKpiFrame> frames, int index) =>
        index + 1 < frames.Count ? frames[index + 1].AtMs - frames[index].AtMs : 0L;

    // 第 index 帧到下一帧之间世界累计的被迫空转增量（负增量夹 0）。
    internal static long ForcedDelta(IReadOnlyList<BardKpiFrame> frames, int index) =>
        index + 1 < frames.Count
            ? Math.Max(0L, frames[index + 1].ForcedIdleMs - frames[index].ForcedIdleMs)
            : 0L;

    // 有效时长：dt 扣掉被迫空转（不可选中 / 锁行动 / 死亡）。
    internal static long ActiveDt(IReadOnlyList<BardKpiFrame> frames, int index) =>
        Math.Max(0L, Dt(frames, index) - ForcedDelta(frames, index));

    /// <summary>
    /// 按时刻取帧：最后一个 <c>frames[i].AtMs &lt;= atMs</c> 的下标；早于第一帧时取第 0 帧。
    /// 二分查找（帧严格递增），不在逐帧循环里分配。
    /// </summary>
    internal static int FrameIndexAt(IReadOnlyList<BardKpiFrame> frames, long atMs)
    {
        if (frames.Count == 0)
            return 0;
        if (atMs <= frames[0].AtMs)
            return 0;

        var low = 0;
        var high = frames.Count - 1;
        while (low < high)
        {
            var middle = low + ((high - low + 1) / 2);
            if (frames[middle].AtMs <= atMs)
                low = middle;
            else
                high = middle - 1;
        }

        return low;
    }

    /// <summary>
    /// 计算过程中的可变报告草稿：指标 / 逐动作 / 窗口 / 近似 / 未测五条清单各一份。
    /// 只有计算器内部用；<see cref="AddMetric"/> 会把未测原因自动登记进未测清单。
    /// </summary>
    internal sealed class Draft
    {
        private readonly List<string> _untestedReasons = new(4);

        internal Draft(BardKpiInput input) => Input = input;

        internal BardKpiInput Input { get; }

        internal List<BardKpiMetric> Metrics { get; } = new(20);

        internal List<BardKpiActionMetric> PerAction { get; } = new(32);

        internal List<BardKpiWindow> Windows { get; } = new(4);

        internal List<string> Approximate { get; } = new(2);

        internal void AddMetric(BardKpiMetric metric)
        {
            Metrics.Add(metric);
            if (metric.Status == BardKpiStatus.Untested)
                AddUntestedReason(metric.Detail);
        }

        internal void AddAction(string metric, string action, double value, string unit) =>
            PerAction.Add(new BardKpiActionMetric(metric, action, value, unit));

        internal void AddWindow(in BardKpiWindow window) => Windows.Add(window);

        internal void AddApproximate(string note)
        {
            if (!string.IsNullOrEmpty(note) && !Approximate.Contains(note))
                Approximate.Add(note);
        }

        internal void AddUntestedReason(string reason)
        {
            if (!string.IsNullOrEmpty(reason) && !_untestedReasons.Contains(reason))
                _untestedReasons.Add(reason);
        }

        internal BardKpiReport Build()
        {
            // 输入面自带的两条清单在这里合并（**只有这一处**，四个子计算器各写一份就必然漂）：
            //   1. 掩码：把该指标原地换成 untested（direction / unit 不动）、丢掉它的逐动作行；
            //   2. 近似：计算器自己的笔记在前，输入自带的追加在后（去重、保序）。
            ApplyUnmeasured();
            for (var index = 0; index < Input.ApproximateNotes.Count; index++)
                AddApproximate(Input.ApproximateNotes[index]);
            for (var index = 0; index < Input.UntestedNotes.Count; index++)
                AddUntestedReason(Input.UntestedNotes[index]);

            var metrics = Metrics.ToArray();
            var perAction = PerAction.ToArray();
            var report = new BardKpiReport
            {
                Scenario = Input.Scenario,
                Schedule = Input.Schedule,
                DurationMs = Input.DurationMs,
                ActiveMs = Input.ActiveMs,
                ForcedIdleMs = Input.ForcedIdleMs,
                InvulnerableMs = Input.InvulnerableMs,
                FrameCount = Input.Samples.Frames.Count,
                Truncated = Input.Samples.Truncated,
                GapCount = Input.Samples.GapCount,
                MaxGapMs = Input.Samples.MaxGapMs,
                FormulaVersion = FormulaVersion,
                FormulaHash = ComputeFormulaHash(metrics),
                Metrics = metrics,
                PerAction = perAction,
                Windows = Windows.ToArray(),
                Approximate = Approximate.ToArray(),
                UntestedReasons = _untestedReasons.ToArray(),
            };
            report.Validate();
            return report;
        }

        // 掩码：id 必须真的在报告里（拼错当场抛，不能静默丢掉一条掩码）。
        // 位置不变、direction / unit 不变——这样两侧的 formulaHash 仍然相等。
        private void ApplyUnmeasured()
        {
            var unmeasured = Input.Unmeasured;
            if (unmeasured.Count == 0)
                return;

            foreach (var pair in unmeasured)
            {
                if (!ContainsMetric(pair.Key))
                {
                    throw new ArgumentException(
                        $"Unmeasured id '{pair.Key}' is not a metric of this report.", nameof(Input.Unmeasured));
                }
            }

            for (var index = 0; index < Metrics.Count; index++)
            {
                var metric = Metrics[index];
                if (!unmeasured.TryGetValue(metric.Id, out var reason))
                    continue;
                Metrics[index] = BardKpiMetric.Untested(metric.Id, metric.Direction, metric.Unit, reason);
                AddUntestedReason(reason);
            }

            // 逐动作行全部丢掉：掩码之后这些行没有父指标，留着会让 perAction 指向一条不存在的读数。
            for (var index = PerAction.Count - 1; index >= 0; index--)
            {
                if (unmeasured.ContainsKey(PerAction[index].Metric))
                    PerAction.RemoveAt(index);
            }
        }

        private bool ContainsMetric(string id)
        {
            for (var index = 0; index < Metrics.Count; index++)
            {
                if (string.Equals(Metrics[index].Id, id, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        // 公式面哈希：用**报告自己的指标行**（不是常量表），所以掩码不会改变它，
        // 而"两侧指标集合漂了"会立刻表现为两个不同的哈希。
        private static string ComputeFormulaHash(IReadOnlyList<BardKpiMetric> metrics)
        {
            var text = new StringBuilder(FormulaVersion.Length + (metrics.Count * 32));
            text.Append(FormulaVersion);
            for (var index = 0; index < metrics.Count; index++)
            {
                text.Append('\n')
                    .Append(metrics[index].Id)
                    .Append('|')
                    .Append(metrics[index].Direction.ToString())
                    .Append('|')
                    .Append(metrics[index].Unit);
            }

            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
            return Convert.ToHexStringLower(digest);
        }
    }
}
