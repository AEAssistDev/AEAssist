using System.Collections.Frozen;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 从一条**记录下来的施法序列**推导出那份运气脚本（<see cref="SimulatedProcScript"/>），让重放里的
/// proc 门按记录判，而不是按模拟世界的内置节拍判（内置节拍是"每第 3 次武器技能给鹰眼"、
/// "每 5 跳给 4 跳诗心"，与真实记录的相位对不上——那正是重放丢掉 ~600 发 proc 类动作的原因）。
///
/// 两处运气、两种证据强度：
///   * **鹰眼——能推**：记录里打出了 <see cref="RefulgentArrow"/> / <see cref="Shadowbite"/>，就说明
///     那一刻鹰眼（或纷乱箭）是有的。脚本记成"第 k 次**武器技能**提交之后给一次"，k 取**这一发之前**
///     的武器技能序号；世界只在该序号对应的动作自己声明了 `Proc: HawksEye` 时才真的发放，所以当直接
///     前驱不是 proc 源（绝峰箭/爆破箭/共鸣箭/返场余音）时，回看 30 秒内的 proc 源一起补上——
///     鹰眼持续 30 秒，在窗口里更早的 proc 源上发是**同一条声明**，不是多给一次运气。
///   * **诗心——只能声明上界**：国服 FFLogs v1 的 parse 只有 `casts`，没有 `applybuff` / `damage`
///     事件，所以"某一跳 DoT 判定到底给没给诗心"**不可知**。推导器取**最大值** `repertoire:full`
///     （每首歌里的每一跳都给 1 层），重放因此把 <see cref="PitchPerfect"/> 按最高档计价。
///     这是一份**假设**而不是从数据读出的事实；报告必须逐字带上 `assumption=repertoire:full`。
///
/// **不抛**：数据退化（第一发就是辉煌箭、没有歌、时长读不出来）时给一份能跑的脚本并记进诊断，
/// 由报告说明"这条 parse 的哪些假设是退化的"；推导器不是数据校验器。
/// </summary>
public static class ProcScriptDeriver
{
    /// <summary>辉煌箭：吃鹰眼/纷乱箭的武器技能，是"这一刻鹰眼可用"的直接证据。</summary>
    public const uint RefulgentArrow = 7_409;

    /// <summary>影噬箭：与辉煌箭共用同一条 proc（鹰眼 3861 或纷乱箭 128），所以同样是证据。</summary>
    public const uint Shadowbite = 16_494;

    /// <summary>放浪神的小步舞曲。</summary>
    public const uint WanderersMinuet = 3_559;

    /// <summary>贤者的叙事谣。</summary>
    public const uint MagesBallad = 114;

    /// <summary>军神的赞美歌。</summary>
    public const uint ArmysPaeon = 116;

    /// <summary>一首歌最长 45 秒：跨度取"到下一首的间隔"与这个上限的较小者。</summary>
    private const long SongDurationMs = 45_000;

    /// <summary>目标身上的 DoT 判定是全局 3 秒一跳（世界从 `Reset` 起算，不随施加时刻走）。</summary>
    private const long DotTickIntervalMs = 3_000;

    /// <summary>鹰眼持续 30 秒 ≈ 12 个 GCD（2500ms 基准）：回看窗口的上限。</summary>
    private const int HawksEyeLookbackGcds = 12;

    /// <summary>
    /// 诗心那一侧的口径，报告里**逐字**带这一行：不是"读出每跳结果"，而是"按最大值假设"。
    /// </summary>
    public const string RepertoireAssumption = "repertoire:full";

    // 哪些动作在世界里**可能**触发鹰眼：直接从技能表读 `Proc: HawksEye` 的声明，不在这里再抄一份 id 表。
    // 抄件的失效方式很隐蔽：技能表改了而抄件没改，症状是"推导器给了序号、世界却无处可挂"，
    // 重放仍然丢动作，而没有任何东西会红。`CanonicalId` 一并收：低等级形态在记录里可能是旧 id。
    private static readonly FrozenSet<long> HawksEyeProcActions = SimulatedActionSpecs.BardDefaults
        .Where(static spec => spec.AppliedStatuses is { } statuses
            && statuses.Any(static status => status.Proc == SimulatedProcKind.HawksEye))
        .SelectMany(static spec => spec.CanonicalId == 0
            ? new[] { (long)spec.ActionId }
            : new[] { (long)spec.ActionId, (long)spec.CanonicalId })
        .ToFrozenSet();

    /// <summary>
    /// 推一份脚本。有辉煌箭/影噬箭时鹰眼接缝非空；有歌时诗心接缝非空。两个接缝都推不出来时
    /// （既没有证据也没有歌）脚本退化成 <see cref="SimulatedProcScript.Empty"/>，世界继续用内置节拍。
    /// </summary>
    public static SimulatedProcScript Derive(IReadOnlyList<FflogsReferenceSequence.ActionRow> actions) =>
        DeriveWithDiagnostics(actions).Script;

    /// <summary>
    /// 与 <see cref="Derive"/> 同一份推导，另外把诊断带出来（报告用）：发放数、歌数、
    /// 记录里有没有"第一发就是辉煌箭"这种退化情形。
    /// </summary>
    public static Derivation DeriveWithDiagnostics(IReadOnlyList<FflogsReferenceSequence.ActionRow> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);

        // **武器技能序号的定义与世界一致**：只数记录里 `kind=gcd` 的条目，oGCD/道具/unknown 不推进。
        // （世界那边是 `_weaponUseCount`，只在成功的 GCD 提交上 +1；记录侧没有"成功"这个概念，
        // 所以这里数的是记录下来的 GCD 条目。重放漏掉一发 GCD 会让后续序号整体前移一位——
        // 这是从记录推序号时唯一无法消除的偏差，回看窗口就是为它留的余量。）
        var gcdIds = new List<long>(actions.Count);
        foreach (var row in actions)
        {
            if (row.Kind == "gcd")
                gcdIds.Add(row.Id);
        }

        var hawksEye = new SortedSet<int>();
        var degenerate = false;
        var refulgents = 0;
        for (var index = 0; index < gcdIds.Count; index++)
        {
            if (gcdIds[index] is not (RefulgentArrow or Shadowbite))
                continue;

            refulgents++;
            // 1-based：这一发是第 index+1 次武器技能，所以"在这一发之前"的序号是 index。
            var ordinalBefore = index;
            if (ordinalBefore < 1)
            {
                // 退化：整条记录的第一发就是辉煌箭/影噬箭，前面没有武器技能可挂。不抛——
                // 1-based 契约的下限是 1，给一份能跑的脚本，让报告把这条 parse 标成退化。
                degenerate = true;
                hawksEye.Add(1);
                continue;
            }

            hawksEye.Add(ordinalBefore);

            // 直接前驱若不是 proc 源（绝峰箭/爆破箭/共鸣箭/返场余音/又一发辉煌箭），序号 ordinalBefore
            // 落在一条**没有** `Proc: HawksEye` 声明的动作上，世界不会发。鹰眼持续 30 秒，所以在回看窗口里
            // 任何一个 proc 源上发都等效：补上它们，别让这一发因为"前驱恰好是资源 GCD"而白白打不出去。
            // 窗口外的更早 proc 源不补：那时挂上的鹰眼已经过期，补了也不能让这一发合法。
            if (!HawksEyeProcActions.Contains(gcdIds[ordinalBefore - 1]))
            {
                var earliest = Math.Max(1, ordinalBefore - HawksEyeLookbackGcds + 1);
                for (var lookback = ordinalBefore - 1; lookback >= earliest; lookback--)
                {
                    if (HawksEyeProcActions.Contains(gcdIds[lookback - 1]))
                        hawksEye.Add(lookback);
                }
            }
        }

        var repertoire = DeriveRepertoire(actions, out var repertoireGrants);
        var script = new SimulatedProcScript(hawksEye, repertoire);
        return new Derivation(script, hawksEye.Count, repertoireGrants, repertoire.Count, refulgents, degenerate);
    }

    /// <summary>
    /// 诗心逐首脚本：**最大值假设**。每首歌唱出来的那一刻到下一首（或记录末尾）的跨度取
    /// `min(45s, 间隔)`，判定数 = `floor((跨度 − 1) / 3000)`（第 0 项 = 歌起唱后 3 s 那次判定；
    /// 45 s 14 次、43 s 14 次、34 s 11 次），每一项都给 true。
    /// 国服 FFLogs v1 没有 buff/damage 事件，逐次判定的真实结果读不出来——这份脚本说的是
    /// "如果每次判定都命中"，重放因此把 Pitch Perfect 按最高档计价。
    /// </summary>
    private static List<IEnumerable<bool>> DeriveRepertoire(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        out int grants)
    {
        var songStarts = new List<long>();
        var lastRecordedAt = 0L;
        foreach (var row in actions)
        {
            if (IsSong(row.Id))
                songStarts.Add(row.T);
            if (row.T > lastRecordedAt)
                lastRecordedAt = row.T;
        }

        var songs = new List<IEnumerable<bool>>(songStarts.Count);
        grants = 0;
        for (var index = 0; index < songStarts.Count; index++)
        {
            // 最后一首没有"下一首"：用记录里最后一个动作的时刻当边界（再按 45 秒上限截）。
            // 记录提前结束时多给的判定永远不会被世界取用（歌没唱到那么久）。
            var end = index + 1 < songStarts.Count ? songStarts[index + 1] : lastRecordedAt;
            var span = Math.Min(SongDurationMs, end - songStarts[index]);
            var ticks = span <= 1 ? 0 : (int)((span - 1) / DotTickIntervalMs);
            songs.Add(Enumerable.Repeat(true, ticks));
            grants += ticks;
        }

        return songs;
    }

    private static bool IsSong(long actionId) =>
        actionId is WanderersMinuet or MagesBallad or ArmysPaeon;

    /// <summary>
    /// 推导结果与它的诊断。`Script` 是交给 <see cref="FflogsReplay.Run"/> 的那一份；
    /// 其余字段只给报告/测试读，不参与推演。
    /// </summary>
    /// <param name="Script">推出来的运气脚本。</param>
    /// <param name="HawksEyeGrants">鹰眼序号个数（去重后；世界只会在其中能触发 proc 的动作上真的发）。</param>
    /// <param name="RepertoireGrants">诗心 true 的个数（= 各首判定数之和）。</param>
    /// <param name="Songs">记录里唱过几首歌（= 逐首脚本的行数）。</param>
    /// <param name="Refulgents">记录里辉煌箭/影噬箭的发数（推导的证据数）。</param>
    /// <param name="DegenerateRefulgent">是否出现过"第一发 GCD 就是辉煌箭"（没有前驱可挂，已退到序号 1）。</param>
    public sealed record Derivation(
        SimulatedProcScript Script,
        int HawksEyeGrants,
        int RepertoireGrants,
        int Songs,
        int Refulgents,
        bool DegenerateRefulgent)
    {
        /// <summary>诗心那一侧的口径（报告逐字带的一行）。</summary>
        public string Assumption => RepertoireAssumption;

        /// <summary>报告行：`script=derived grants=NN songs=N assumption=repertoire:full`。</summary>
        public string Describe() =>
            $"script=derived grants={Script.ScriptedGrantCount} songs={Songs} assumption={RepertoireAssumption}";
    }
}
