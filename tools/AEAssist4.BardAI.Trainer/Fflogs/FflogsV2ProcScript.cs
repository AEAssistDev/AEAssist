using System.Globalization;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 从一份 **v2** 数据集推出那份运气脚本（<see cref="SimulatedProcScript"/>）。与 v1 的
/// `ProcScriptDeriver` 的分工：两条缝的证据来源不同，**逐缝标等级**。
///
///   * **鹰眼 —— `exact(buff)`**：`applybuff`/`refreshbuff` 1003861 的时刻就是"发这一发 GCD 的那一刻"
///     （6 份实测里与诗人上一发 cast 的间隔是 0ms，最多 1ms）。脚本的坐标是"第几次武器技能提交之后"
///     （1-based），所以序号 = 该时刻**紧邻之前**那次 GCD 在记录里的序号 —— 观测决定，不再靠回看窗口补。
///   * **诗心 —— `exact(gauge)` 或 `derived`**：`gaugeupdate` 的 `data2` 高位字节是诗心层数，
///     但**只有量谱属于诗人自己时**（`data1` 最低字节 = 23，且主人就是 `meta.BardActorId`）才是读数；
///     否则退回 v1 的 `repertoire:full` 最大值假设（复用 `ProcScriptDeriver`，不另写一份）。
///     量谱路径上若有发放锚点找不到空槽、或落在所有歌的跨度之外，发数就不完整：等级降回 `derived`
///     并在报告里写 `repertoireDropped=N`，不把残缺的脚本标成 `exact(gauge)`。
///
/// 报告必须带 <see cref="Result.Describe"/> 那一行；它把两条缝等级、发数、歌数与假设逐项写出来。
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
                // 记录里第一发 GCD 之前就有鹰眼（不可能来自武器技能，只可能是记录缺了前文）：
                // 1-based 契约的下限是 1，给一份能跑的脚本并在报告里标退化。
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
            // v1 同一条假设：每首歌每一跳都给（`repertoire:full`）。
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
    /// 诗心逐首脚本：**发数从量谱读（exact(gauge)），落在第几跳是推的（derived）**。
    ///
    /// 为什么落点只能推：`gaugeupdate` 的样本时刻**不在 DoT 跳节拍上**——实测发放样本相对前一跳
    /// DoT 伤害的偏移在 0~3000ms 里散着（中位约 1.6 秒），而相邻两次发放的间隔又是稳定的 ~2990ms。
    /// 也就是"节拍保住了、相位没保住"（客户端把量谱快照攒着发）。所以只能按"本首歌的跨度 ÷ 本首歌的
    /// 跳数"把发放时刻折算成槽号；同一首歌内相对位置可信，整体可能整体错开一跳。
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

                // 就近找空槽：先往后找、再往前找。发数因此**一个不丢**（除了一首歌里发放比跳数还多的
                // 退化情形），相对先后也保住了。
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

        // 丢掉锚点意味着脚本的诗心发数不完整，报告与证据等级都要看得见（见 `Result.RepertoireEvidence`）。
        droppedAnchors = anchors.Count - placed.Count;
        return songs;
    }

    private static bool IsSong(long actionId) =>
        actionId is ProcScriptDeriver.WanderersMinuet or ProcScriptDeriver.MagesBallad or ProcScriptDeriver.ArmysPaeon;

    /// <summary>
    /// 推出来的脚本与它的诊断。`Script` 交给 `FflogsReplay`；其余字段只给报告/测试读。
    /// 两条缝的证据等级分开记，因为"鹰眼是读数、诗心是假设"这种混合必须在报告里看得出来。
    /// </summary>
    /// <param name="Script">推出来的运气脚本。</param>
    /// <param name="RepertoireFromGauge">诗心是否由量谱直接读出（false = `repertoire:full` 假设）。</param>
    /// <param name="HawksEyeGrants">鹰眼序号个数（去重后）。</param>
    /// <param name="RepertoireGrants">诗心 true 的个数。</param>
    /// <param name="Songs">逐首脚本的行数（= 记录里唱过几首歌）。</param>
    /// <param name="ProcCasts">记录里辉煌箭/影噬箭的发数（鹰眼的证据数）。</param>
    /// <param name="DegenerateHawksEye">是否出现过"第一发 GCD 之前就有鹰眼"（已退到序号 1）。</param>
    /// <param name="DroppedRepertoireAnchors">量谱里有发放、但找不到落点（无空槽或不在任何歌跨度内）的锚点数。</param>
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
        /// 诗心那一缝的证据等级：发数是读数、落点是推的。**有锚点没落槽时降回 `derived`**：
        /// 发数已经不完整，不能再把整份脚本标成 `exact(gauge)`。
        /// </summary>
        public string RepertoireEvidence => RepertoireFromGauge && DroppedRepertoireAnchors == 0
            ? "exact(gauge)"
            : "derived";

        /// <summary>落点（第几跳）的证据等级；没从量谱读时不适用，返回空串。</summary>
        public string PlacementEvidence => RepertoireFromGauge ? "derived(slot)" : string.Empty;

        /// <summary>
        /// 报告行：`script=exact(buff)+exact(gauge) placement=derived(slot) grants=NN songs=N ...`；
        /// 诗心是假设时额外带 `assumption=repertoire:full`（逐字，不许省）；有锚点丢掉时带
        /// `repertoireDropped=N`（逐字，不许省）。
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
