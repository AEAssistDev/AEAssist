using System.Collections.Frozen;
using System.Collections.ObjectModel;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 从一条记录下来的施法序列推导出那份运气脚本（<see cref="SimulatedProcScript"/>），让重放里的 proc 门按记录判，
/// 而不是按模拟世界的内置节拍判（内置节拍是"每第 3 次武器技能给鹰眼"、"每 5 跳给 4 跳诗心"，相位与记录对不上）。
/// 两处运气、两种证据强度：鹰眼能推——记录里打出了 <see cref="RefulgentArrow"/> / <see cref="Shadowbite"/> 就说明
/// 那一刻鹰眼可用，脚本记成"第 k 次武器技能之后给一次"；诗心只能声明上界——参考序列是 cast-only 行，
/// 没有 `applybuff` / `damage` 事件，逐跳判定不可知，于是取最大值 `repertoire:full`，报告必须逐字带上这一行。
/// 不抛：数据退化（第一发就是辉煌箭、没有歌、时长读不出来）时给一份能跑的脚本并记进诊断，推导器不是数据校验器。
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

    /// <summary>诗心那一侧的口径，报告里逐字带这一行：不是"读出每跳结果"，而是"按最大值假设"。</summary>
    public const string RepertoireAssumption = "repertoire:full";

    // 哪些动作在世界里可能触发鹰眼：直接读技能表的 `Proc: HawksEye` 声明，不再抄一份 id 表
    //（抄件与技能表脱钩时症状是"推导器给了序号、世界却无处可挂"，没有任何东西会红）。`CanonicalId` 一并收。
    private static readonly FrozenSet<long> HawksEyeProcActions = BardActionTable.BardDefaults
        .Where(static spec => spec.AppliedStatuses is { } statuses
            && statuses.Any(static status => status.Proc == SimulatedProcKind.HawksEye))
        .SelectMany(static spec => spec.CanonicalId == 0
            ? new[] { (long)spec.ActionId }
            : new[] { (long)spec.ActionId, (long)spec.CanonicalId })
        .ToFrozenSet();

    /// <summary>
    /// 推一份脚本。有辉煌箭/影噬箭时鹰眼接缝非空、有歌时诗心接缝非空；两个都推不出来时脚本退化成
    /// <see cref="SimulatedProcScript.Empty"/>，世界继续用内置节拍。
    /// </summary>
    public static SimulatedProcScript Derive(IReadOnlyList<FflogsReferenceSequence.ActionRow> actions) =>
        DeriveWithDiagnostics(actions).Script;

    /// <summary>
    /// 与世界实际接受的武器技能序号对齐后的推导。脚本记的序号是"记录里第几次 GCD"，而世界只给成功提交的 GCD
    /// 推进 `_weaponUseCount`，重放每漏一发 GCD，此后每个序号就整体前移一位。
    /// <paramref name="acceptedPrefix"/> 的第 k 项 = 前 k 条记录里的 GCD 中有几发被世界接受（长度 = 记录 GCD 数 + 1），
    /// `null` 等价于恒等映射。
    /// </summary>
    public static SimulatedProcScript Derive(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        IReadOnlyList<int>? acceptedPrefix,
        IReadOnlyDictionary<uint, IReadOnlySet<int>>? hawksEyePerAction = null,
        SimulatedProcEvidence hawksEyeEvidence = SimulatedProcEvidence.Unscripted) =>
        DeriveWithDiagnostics(actions, acceptedPrefix, hawksEyePerAction, hawksEyeEvidence).Script;

    /// <summary>
    /// 与 <see cref="Derive"/> 同一份推导，另外把诊断带出来（报告用）：发放数、歌数、记录里有没有退化情形。
    /// </summary>
    public static Derivation DeriveWithDiagnostics(IReadOnlyList<FflogsReferenceSequence.ActionRow> actions) =>
        DeriveWithDiagnostics(actions, acceptedPrefix: null);

    /// <summary>
    /// 带诊断的推导；<paramref name="acceptedPrefix"/> 把序号从"记录里第几发"换成"世界第几次接受"。
    /// </summary>
    public static Derivation DeriveWithDiagnostics(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        IReadOnlyList<int>? acceptedPrefix,
        IReadOnlyDictionary<uint, IReadOnlySet<int>>? hawksEyePerAction = null,
        SimulatedProcEvidence hawksEyeEvidence = SimulatedProcEvidence.Unscripted)
    {
        ArgumentNullException.ThrowIfNull(actions);
        if (acceptedPrefix is not null && acceptedPrefix.Count != actions.Count(row => row.Kind == "gcd") + 1)
            throw new ArgumentException("the accepted prefix must have one entry per recorded GCD, plus one", nameof(acceptedPrefix));

        // 武器技能序号的定义与世界一致：只数记录里 `kind=gcd` 的条目，oGCD/道具/unknown 不推进
        //（世界的 `_weaponUseCount` 只在成功的 GCD 提交上 +1；记录侧没有"成功"这个概念）。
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
            // 1-based：这一发是第 index+1 次武器技能，"在这一发之前"的序号是 index。
            // 有 `acceptedPrefix` 时换成"世界在这一发之前接受了几次"，重放漏掉的 GCD 不再让后续序号前移。
            var ordinalBefore = acceptedPrefix is null ? index : acceptedPrefix[index];
            if (ordinalBefore < 1)
            {
                // 退化：这一发之前世界一发都没接受（记录第一发就是辉煌箭/影噬箭，或前驱全被拒）。
                // 不抛——1-based 契约的下限是 1，给一份能跑的脚本，让报告把这条 parse 标成退化。
                degenerate = true;
                hawksEye.Add(1);
                continue;
            }

            hawksEye.Add(ordinalBefore);

            // 直接前驱若不是 proc 源，序号 ordinalBefore 落在一条没有 `Proc: HawksEye` 声明的动作上，世界不会发。
            // 鹰眼持续 30 秒，所以回看窗口里任何一个 proc 源上发都等效；窗口外的更早 proc 源不补（那时鹰眼已过期）。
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
        var script = new SimulatedProcScript(hawksEye, repertoire, hawksEyePerAction, hawksEyeEvidence);
        return new Derivation(script, hawksEye.Count, repertoireGrants, repertoire.Count, refulgents, degenerate);
    }

    /// <summary>
    /// 推导"鹰眼逐发"通道：把日志里的每个发放锚点换成 `(动作 id, 这个动作自己的第几次提交)`。
    /// 键不能是全局武器技能序号——那个键天生被重放漏发带偏；`useOrdinal` 数的只是"这个动作自己成功提交了几次"。
    /// 只收声明了 `Proc: HawksEye` 的动作（别的动作在世界里没有发放通道），同一动作同一序号按集合去重。
    /// </summary>
    public static IReadOnlyDictionary<uint, IReadOnlySet<int>> DeriveHawksEyePerAction(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        IReadOnlyList<FidelityProcGrant> grants,
        IReadOnlySet<int>? acceptedGcdIndices = null,
        uint statusId = 3_861u)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(grants);

        // 每个 GCD 的 (时刻, 动作 id)，按时刻升序；`RecordedIndex` 是时间序里的 1-based 位置，
        // 与 `AlignProcScript` 的 `gcdSeen` 同口径。
        var gcds = new List<(long AtMs, long Id, int RecordedIndex)>(actions.Count);
        foreach (var row in actions)
        {
            if (row.Kind == "gcd")
                gcds.Add((row.T, row.Id, 0));
        }

        gcds.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));
        for (var index = 0; index < gcds.Count; index++)
            gcds[index] = (gcds[index].AtMs, gcds[index].Id, index + 1);

        // `CastAtMs` → 那一发的 GCD 下标。包级归因已经给出"哪个动作、在哪个时刻"，这里只把时刻对到记录里的那一行。
        var gcdIndexByTime = new Dictionary<long, int>(gcds.Count);
        for (var index = 0; index < gcds.Count; index++)
            gcdIndexByTime.TryAdd(gcds[index].AtMs, index);

        // 逐动作计数（必须按动作分开数）：数全局第几发 GCD 会退回旧序号的老毛病——重放漏掉一发别的动作，
        // 此后每个数都前移一位。世界的 `useOrdinal` 是 `_usedActionCounts[slot] + 1`，键必须与它同源。
        // 给了 `acceptedGcdIndices` 时只数世界真的接受了的：世界的 `useOrdinal` 只在成功提交上推进。
        var ordinalByAction = new Dictionary<uint, int>();
        var ordinalOfGcd = new int[gcds.Count];
        for (var index = 0; index < gcds.Count; index++)
        {
            var current = gcds[index];
            if (current.Id is not (> 0 and <= uint.MaxValue))
                continue;
            if (acceptedGcdIndices is not null && !acceptedGcdIndices.Contains(current.RecordedIndex))
                continue;
            var id = (uint)current.Id;
            var ordinal = ordinalByAction.GetValueOrDefault(id) + 1;
            ordinalByAction[id] = ordinal;
            ordinalOfGcd[index] = ordinal;
        }

        var result = new Dictionary<uint, SortedSet<int>>();
        for (var index = 0; index < grants.Count; index++)
        {
            var grant = grants[index];
            if (grant.StatusId != statusId || !grant.IsCausal)
                continue;
            if (grant.CauseActionId == 0 || !HawksEyeProcActions.Contains(grant.CauseActionId))
                continue;
            if (!gcdIndexByTime.TryGetValue(grant.CastAtMs, out var gcdIndex))
                continue;

            // 序号必须是这一发自己的第几次提交；0 说明这一发之前同动作一发都没被接受（世界的序号从 1 起）。
            var ordinal = ordinalOfGcd[gcdIndex];
            if (ordinal < 1)
                continue;

            if (!result.TryGetValue(grant.CauseActionId, out var set))
            {
                set = [];
                result[grant.CauseActionId] = set;
            }

            set.Add(ordinal);
        }

        var script = new Dictionary<uint, IReadOnlySet<int>>(result.Count);
        foreach (var (actionId, set) in result)
            script[actionId] = set.ToFrozenSet();
        return script;
    }

    /// <summary>
    /// 从观测到的 grant 流推一份脚本，与 <see cref="Derive"/> 的 cast-only 推断互斥。
    /// 两者不是精度高低而是证据等级：本方法看到的是日志写下的"这一发产生了这次 grant"（packet 与
    /// extraAbility 双路 join），因此不需要回看窗口，也不允许回落到概率采样。
    /// 即使一个 grant 都没有，返回的脚本也带 <see cref="SimulatedProcEvidence.GrantObserved"/>：
    /// 世界读成"日志证明零次发放"，而不是"没有脚本，请随机"——显式空脚本 ≠ 无脚本。
    /// </summary>
    public static Derivation DeriveFromGrants(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        IReadOnlyList<FidelityProcGrant> grants,
        IReadOnlySet<int>? acceptedGcdIndices = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(grants);

        var perAction = DeriveHawksEyePerAction(actions, grants, acceptedGcdIndices);
        var repertoire = DeriveRepertoire(actions, out var repertoireGrants);
        // 序号通道留空：这一档只发有因果证据的那几发，OR 上回看窗口就退化成推断。
        var script = new SimulatedProcScript(
            hawksEyeAfterWeaponUse: null,
            repertoire,
            perAction,
            SimulatedProcEvidence.GrantObserved);
        var granted = 0;
        foreach (var (_, ordinals) in perAction)
            granted += ordinals.Count;
        return new Derivation(script, granted, repertoireGrants, repertoire.Count, grants.Count, DegenerateRefulgent: false);
    }

    /// <summary>
    /// 诗心逐首脚本：最大值假设。每首歌从起唱到下一首（或记录末尾）的跨度取 `min(45s, 间隔)`，
    /// 判定数 = `floor((跨度 − 1) / 3000)`（第 0 项 = 起唱后 3 s 那次判定），每一项都给 true。
    /// 参考序列读不出逐次判定的真实结果，所以这份脚本说的是"如果每次判定都命中"。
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
            // 最后一首没有"下一首"：用记录里最后一个动作的时刻当边界（已按 45 秒上限截）。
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
    /// 推导结果与它的诊断。<see cref="Script"/> 交给 <see cref="FflogsReplay.Run"/>，其余字段只给报告/测试读。
    /// </summary>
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

        /// <summary>
        /// 鹰眼那一侧的证据等级，报告逐字带：`grant-observed` = 只发日志证明发放过的，`cast-inference` = 由
        /// "打过辉煌箭 ⇒ 之前必有鹰眼"倒推的假设。两者不能互相冒充。
        /// </summary>
        public string HawksEyeEvidenceName => Script.HawksEyeEvidence switch
        {
            SimulatedProcEvidence.GrantObserved => "grant-observed",
            SimulatedProcEvidence.CastOnlyInference => "cast-inference",
            _ => "unscripted",
        };

        /// <summary>报告行：`script=derived grants=NN songs=N assumption=repertoire:full`。</summary>
        public string Describe() =>
            $"script=derived grants={Script.ScriptedGrantCount} songs={Songs} assumption={RepertoireAssumption}"
            + $" hawks={HawksEyeEvidenceName}";
    }
}
