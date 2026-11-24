using System.Globalization;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 从一份 v2 数据集推出运气脚本（<see cref="SimulatedProcScript"/>），两条缝分标等级。
/// 鹰眼 = `exact(buff)`：`applybuff` 1003861 的时刻紧邻的上一发 GCD 序号（1-based）。
/// 诗心 = `exact(gauge)`（量谱属诗人时），否则 `repertoire:full` 最大值假设（复用 `ProcScriptDeriver`）。
/// 量谱路径有锚点落不到槽时降回 `derived` 并写 `repertoireDropped=N`，不把残缺脚本标成 exact。
/// </summary>
public static class FflogsV2ProcScript
{
    /// <summary>推一份脚本。</summary>
    public static Result Derive(FflogsV2Import import)
    {
        ArgumentNullException.ThrowIfNull(import);

        var gcds = new List<long>();
        foreach (var row in import.Sequence.Actions)
        {
            if (string.Equals(row.Kind, "gcd", StringComparison.Ordinal))
                gcds.Add(row.T);
        }

        var hawksEye = new SortedSet<int>();
        var degenerate = false;
        foreach (var at in import.HawksEyeAtMs)
        {
            var ordinal = OrdinalBefore(gcds, at);
            if (ordinal <= 0)
            {
                // 记录里第一发 GCD 之前就有鹰眼：1-based 下限是 1，给一份能跑的脚本并标退化。
                degenerate = true;
                hawksEye.Add(1);
                continue;
            }

            hawksEye.Add(ordinal);
        }

        IReadOnlyList<IReadOnlyList<bool>> repertoire;
        var droppedAnchors = 0;
        if (import.RepertoireFromGauge && import.Gauge is { OwnerIsBard: true } gauge)
        {
            repertoire = FromGauge(import, gauge, out droppedAnchors);
        }
        else
        {
            // 最大值假设：每首歌每一跳都给（`repertoire:full`）。
            repertoire = ProcScriptDeriver.DeriveWithDiagnostics(import.Sequence.Actions).Script.RepertoirePerSong;
        }

        var script = new SimulatedProcScript(hawksEye, repertoire);
        var grants = 0;
        foreach (var song in repertoire)
        {
            foreach (var tick in song)
            {
                if (tick)
                    grants++;
            }
        }

        return new Result(
            script,
            import.RepertoireFromGauge,
            hawksEye.Count,
            grants,
            repertoire.Count,
            import.ProcCasts,
            degenerate,
            droppedAnchors);
    }

    /// <summary>记录里"这个时刻之前最后一次 GCD"的 1-based 序号；没有则 0。</summary>
    public static int OrdinalBefore(IReadOnlyList<long> gcdTimes, long atMs)
    {
        ArgumentNullException.ThrowIfNull(gcdTimes);
        var ordinal = 0;
        for (var index = 0; index < gcdTimes.Count; index++)
        {
            if (gcdTimes[index] > atMs)
                break;
            ordinal = index + 1;
        }

        return ordinal;
    }

    /// <summary>
    /// 诗心逐首脚本：发数从量谱读（exact(gauge)），落点是推的（derived）。`gaugeupdate` 的样本时刻
    /// 不在 DoT 跳节拍上（相位散、节拍稳），只能按"本首歌跨度 ÷ 跳数"折算槽号，整体可能错开一跳。
    /// </summary>
    private static List<IReadOnlyList<bool>> FromGauge(FflogsV2Import import, FflogsV2Gauge gauge, out int droppedAnchors)
    {
        var actions = import.Sequence.Actions;
        var starts = new List<long>();
        var lastAt = 0L;
        foreach (var row in actions)
        {
            if (IsSong(row.Id))
                starts.Add(row.T);
            if (row.T > lastAt)
                lastAt = row.T;
        }

        var anchors = FflogsV2Importer.GrantAnchors(gauge);
        anchors.Sort();
        var placed = new HashSet<int>();
        var songs = new List<IReadOnlyList<bool>>(starts.Count);
        for (var index = 0; index < starts.Count; index++)
        {
            var start = starts[index];
            var end = index + 1 < starts.Count ? starts[index + 1] : lastAt;
            var span = Math.Min(FflogsV2Importer.SongSpanMs, end - start);
            if (span <= 0)
            {
                songs.Add([]);
                continue;
            }

            var ticks = 0;
            foreach (var tick in import.DotTickAtMs)
            {
                if (tick >= start && tick < start + span)
                    ticks++;
            }

            if (ticks <= 0)
                ticks = (int)(span / FflogsV2Gauge.RollIntervalMs) + 1;

            var flags = new bool[ticks];
            var period = (double)span / ticks;
            for (var anchorIndex = 0; anchorIndex < anchors.Count; anchorIndex++)
            {
                var anchor = anchors[anchorIndex];
                if (anchor < start || anchor >= start + span)
                    continue;

                // 就近找空槽：先往后、再往前；发数一个不丢（除发放比跳数多的退化情形），相对先后保留。
                var desired = Math.Clamp((int)((anchor - start) / period), 0, ticks - 1);
                var slot = -1;
                for (var offset = 0; offset < ticks; offset++)
                {
                    var up = desired + offset;
                    if (up < ticks && !flags[up])
                    {
                        slot = up;
                        break;
                    }

                    var down = desired - offset;
                    if (down >= 0 && !flags[down])
                    {
                        slot = down;
                        break;
                    }
                }

                // 没空槽（发放比跳数多）或整个落在歌跨度外：这一发没有落点，只能记一笔丢掉。
                if (slot < 0)
                    continue;
                flags[slot] = true;
                placed.Add(anchorIndex);
            }

            songs.Add(flags);
        }

        // 丢掉锚点 = 诗心发数不完整，报告与证据等级都要看得见（见 `Result.RepertoireEvidence`）。
        droppedAnchors = anchors.Count - placed.Count;
        return songs;
    }

    private static bool IsSong(long actionId) =>
        actionId is ProcScriptDeriver.WanderersMinuet or ProcScriptDeriver.MagesBallad or ProcScriptDeriver.ArmysPaeon;

/// <summary>
/// 推出来的脚本与诊断。`Script` 交给 `FflogsReplay`，其余字段只给报告/测试读；
/// 两条缝的等级分开记，混合必须在报告里看得出来。
/// </summary>
    public sealed record Result(
        SimulatedProcScript Script,
        bool RepertoireFromGauge,
        int HawksEyeGrants,
        int RepertoireGrants,
        int Songs,
        int ProcCasts,
        bool DegenerateHawksEye,
        int DroppedRepertoireAnchors)
    {
        /// <summary>鹰眼那一缝的证据等级。</summary>
        public string HawksEyeEvidence => "exact(buff)";

        /// <summary>
        /// 诗心证据等级：发数是读数、落点是推的。有锚点没落槽时降回 `derived`（发数已不完整）。
        /// </summary>
        public string RepertoireEvidence => RepertoireFromGauge && DroppedRepertoireAnchors == 0
            ? "exact(gauge)"
            : "derived";

        /// <summary>落点（第几跳）的证据等级；没从量谱读时不适用，返回空串。</summary>
        public string PlacementEvidence => RepertoireFromGauge ? "derived(slot)" : string.Empty;

        /// <summary>
        /// 报告行。逐字不许省：`script=…+…`；假设时 `assumption=repertoire:full`；
        /// 丢锚点时 `repertoireDropped=N`。
        /// </summary>
        public string Describe()
        {
            var assumption = RepertoireFromGauge
                ? string.Empty
                : " assumption=" + ProcScriptDeriver.RepertoireAssumption;
            var placement = RepertoireFromGauge
                ? " placement=" + PlacementEvidence
                : string.Empty;
            var dropped = DroppedRepertoireAnchors > 0
                ? string.Format(CultureInfo.InvariantCulture, " repertoireDropped={0}", DroppedRepertoireAnchors)
                : string.Empty;
            return string.Format(
                CultureInfo.InvariantCulture,
                "script={0}+{1}{2} grants={3} songs={4} hawksEye={5} repertoire={6} refulgents={7}{8}{9}{10}",
                HawksEyeEvidence,
                RepertoireEvidence,
                placement,
                Script.ScriptedGrantCount,
                Songs,
                HawksEyeGrants,
                RepertoireGrants,
                ProcCasts,
                DegenerateHawksEye ? " degenerateHawksEye=yes" : string.Empty,
                assumption,
                dropped);
        }
    }
}
