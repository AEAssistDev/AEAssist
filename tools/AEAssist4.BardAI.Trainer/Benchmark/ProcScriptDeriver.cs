using System.Collections.Frozen;
using System.Collections.ObjectModel;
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
    /// 与世界**实际接受**的武器技能序号对齐后的推导。
    ///
    /// 为什么需要：脚本记的序号是"记录里第几次 GCD"，而世界只给**成功提交**的 GCD 推进
    /// `_weaponUseCount`。重放每漏一发 GCD（前提不满足、被动画锁挡掉、目标不可选中），此后每个
    /// 序号就整体前移一位，辉煌箭就再也对不上——实测 m1s 因此丢掉 276 发 `7409`。
    ///
    /// <paramref name="acceptedPrefix"/> 的第 k 项 = 前 k 条**记录里**的 GCD 中有几发被世界接受，
    /// 长度是 `记录 GCD 数 + 1`。给 `null` 时等价于恒等映射（记录与世界的序号一致），
    /// 也就是不知道世界接受了什么时的旧行为。
    /// </summary>
    public static SimulatedProcScript Derive(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        IReadOnlyList<int>? acceptedPrefix,
        IReadOnlyDictionary<uint, IReadOnlySet<int>>? hawksEyePerAction = null,
        SimulatedProcEvidence hawksEyeEvidence = SimulatedProcEvidence.Unscripted) =>
        DeriveWithDiagnostics(actions, acceptedPrefix, hawksEyePerAction, hawksEyeEvidence).Script;

    /// <summary>
    /// 与 <see cref="Derive"/> 同一份推导，另外把诊断带出来（报告用）：发放数、歌数、
    /// 记录里有没有"第一发就是辉煌箭"这种退化情形。
    /// </summary>
    public static Derivation DeriveWithDiagnostics(IReadOnlyList<FflogsReferenceSequence.ActionRow> actions) =>
        DeriveWithDiagnostics(actions, acceptedPrefix: null);

    /// <summary>
    /// 与 <see cref="Derive(IReadOnlyList{FflogsReferenceSequence.ActionRow}, IReadOnlyList{int}?)"/>
    /// 同一份推导，带诊断。<paramref name="acceptedPrefix"/> 把序号从"记录里第几发"换成"世界第几次接受"。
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
            // 有 `acceptedPrefix` 时把它换成"世界在这一发之前接受了几次"——重放漏掉的 GCD 不再让
            // 后续每个序号整体前移，这是 recall 缺口的正解（回看窗口只能吸收有限的错位）。
            var ordinalBefore = acceptedPrefix is null ? index : acceptedPrefix[index];
            if (ordinalBefore < 1)
            {
                // 退化：这一发之前世界一发武器技能都没接受（要么整条记录的第一发就是辉煌箭/影噬箭，
                // 要么前驱全被拒）。不抛——1-based 契约的下限是 1，给一份能跑的脚本，
                // 让报告把这条 parse 标成退化。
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
        var script = new SimulatedProcScript(hawksEye, repertoire, hawksEyePerAction, hawksEyeEvidence);
        return new Derivation(script, hawksEye.Count, repertoireGrants, repertoire.Count, refulgents, degenerate);
    }

    /// <summary>
    /// 推导"鹰眼逐发"通道：把日志里的每个发放锚点换成 `(动作 id, 这个动作自己的第几次提交)`。
    ///
    /// **这是 §19 家族七次尝试之后换的那条路**。前七次都在调"全局武器技能序号怎么推"，而那个键
    /// 天生会被重放漏发带偏（世界只给**成功提交**推进 `_weaponUseCount`）。逐发通道换成一个不受漏发
    /// 影响的键：`useOrdinal` 数的是"这个动作自己成功提交了几次"。
    ///
    /// 事实基础（实测 `reference-101` 的 20 份 parse、963 个 `1003861` 事件）：
    ///   * 946 段新开区间**全部**归因到紧跟其前的那一发 GCD（gap p50 = 0 ms、p99 = 1 ms、max = 2 ms）；
    ///   * 那句"日志时刻换算出的序号常落在没有 proc 声明的动作上"是**错的**——归因分布恰好
    ///     `{16495×784, 3560×81, 7406×32, 25783×28, 7407×21}`，正是满级全部五个
    ///     `Proc: HawksEye` 声明源，一个都不在外面；
    ///   * 1041 发辉煌箭/影噬箭 **100 %** 落在日志里 3861 或 128 的激活区间内。
    ///
    /// 只收**声明了 `Proc: HawksEye` 的动作**：别的动作在世界里根本没有发放通道，收了也挂不上
    /// （与 `Derive` 的回看窗口同一条理由）。同一动作、同一序号的多次锚点去重——集合语义。
    /// </summary>
    public static IReadOnlyDictionary<uint, IReadOnlySet<int>> DeriveHawksEyePerAction(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        IReadOnlyList<FidelityProcGrant> grants,
        IReadOnlySet<int>? acceptedGcdIndices = null,
        uint statusId = 3_861u)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(grants);

        // 每个 GCD 的 (时刻, 动作 id)，按时刻升序；`RecordedIndex` 是**时间序**里的 1-based 位置，
        // 与 `AlignProcScript` 的 `gcdSeen` 同口径（那里的 `acceptedPrefix` 与 `acceptedGcdIndices`
        // 都在 `OrderBy(t)` 的序列上数）。
        var gcds = new List<(long AtMs, long Id, int RecordedIndex)>(actions.Count);
        foreach (var row in actions)
        {
            if (row.Kind == "gcd")
                gcds.Add((row.T, row.Id, 0));
        }

        gcds.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));
        for (var index = 0; index < gcds.Count; index++)
            gcds[index] = (gcds[index].AtMs, gcds[index].Id, index + 1);

        // `CastAtMs` → 那一发的 GCD 下标。**包级归因给出的是"哪个动作、在哪个时刻"**，
        // 所以这里只需要把时刻对到记录里的那一行；不再"向前回看最近一发 cast"——
        // 那个近似会为找不到原因的事件也凑一个原因出来（`FidelityProcAnchor` 时代的做法）。
        var gcdIndexByTime = new Dictionary<long, int>(gcds.Count);
        for (var index = 0; index < gcds.Count; index++)
            gcdIndexByTime.TryAdd(gcds[index].AtMs, index);

        // 逐动作计数（**必须按动作分开数**）：数全局第几发 GCD 会退回旧序号的老毛病——
        // 重放漏掉一发**别的**动作，此后每个数都前移一位。世界的 `useOrdinal` 是
        // `_usedActionCounts[slot] + 1`（这个动作自己的成功提交次数），键必须与它同源。
        //
        // 只数世界真的接受了的那些（给了 `acceptedGcdIndices` 时）：世界的 `useOrdinal` 只在
        // **成功提交**上推进，按记录数会把被拒的那几发也算进去——症状正是"位置对得上的那些
        // delta 全是 0，其余整段错开"（实测 m1s 的 `3861` startDelta p50 = 0 而 p90 = 4 903 ms）。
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

            // 序号必须是**这一发自己的**第几次提交；0 说明这一发之前同动作一发都没被接受，
            // 无法表达（世界的序号从 1 起）。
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
    /// 从**观测到的 grant 流**推一份脚本，与 <see cref="Derive"/> 的 cast-only 推断**互斥**。
    ///
    /// 两条路的区别不是精度高低，而是**证据等级**：
    ///   * <see cref="Derive"/> 看到的是"打过辉煌箭"，于是假设"那么之前必有鹰眼"，再按回看窗口
    ///     补齐所有可挂点——实测这样能白送 650 次假 grant，同时漏掉 50 次真的；
    ///   * 本方法看到的是日志自己写下的"这一发产生了这次 grant"（packet 与 extraAbility 双路 join，
    ///     `FidelityProcAttribution` 四档）。它因此**不需要**回看窗口，也**不允许**回落到概率采样。
    ///
    /// 关键性质：即使一个 grant 都没有，返回的脚本也带 <see cref="SimulatedProcEvidence.GrantObserved"/>，
    /// 世界会把它读成"日志证明零次发放"而不是"没有脚本，请随机"。这正是 §5.2 第 3 条要求的语义：
    /// 显式空脚本 ≠ 无脚本。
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
        // 序号通道**留空**：这一档只发有因果证据的那几发，OR 上回看窗口就退化成推断。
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

        /// <summary>
        /// 鹰眼那一侧的**证据等级**，报告逐字带。`grant-observed` 表示脚本只发日志证明发放过的那几发；
        /// `cast-inference` 表示按"打过辉煌箭 ⇒ 之前必有鹰眼"倒推的假设。两者不能互相冒充。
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
