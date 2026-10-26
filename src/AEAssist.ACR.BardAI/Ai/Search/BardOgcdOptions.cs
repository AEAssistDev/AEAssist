using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 一个 GCD 槽的 **oGCD 集合枚举**（从 `BardSequenceSearch` 拆出，T4b，2026-10-25）：
/// 结构动作短名单（歌轴档 / 没歌时的歌 / 到期的爆发开关）+ 按**叶分边际**排的纯伤害短名单，
/// 再拼成 0–2 发的集合（`∅` / 单发 / 双发），按 `BardTuning.OgcdSetBranches` 截断。
/// **全部静态**：rollout / 帧 / 控制 / 参数集按参数传入，叶分口径由 <see cref="LeafContext"/>
/// （DoT 估值终点）显式带上，不再回读搜索实例的字段。
/// `BardSequenceSearch` 保留同名公开成员作一行转发（`CollectOgcdOptions`），测试调用面不变。
/// 选法与分支顺序与拆分前逐位相同（b5 等价门）。
/// </summary>
internal static class BardOgcdOptions
{
    /// <summary>
    /// 叶分口径的显式携带：`BardSequenceSearch.Decide` 开头落地这个值，叶子按自己的 `NowMs` 用它。
    /// `HorizonEndMs = long.MaxValue` = 不截断（公开静态入口的语义）。
    /// </summary>
    internal readonly record struct LeafContext(long HorizonEndMs);

    // 结构动作的三档（数值越小越先取）；与拆分前同值、同序。
    private const byte SongPlanBand = 0;
    private const byte NoSongBand = 1;
    private const byte BurstBand = 2;

    // 放浪神覆盖门的前视容差（毫秒）：规划窗起点比节点时刻早 1 秒以内仍然算"还来得及"。
    private const long SongPlanLeadMs = 1_000;
    internal static int Collect(
        in BardRollout roll,
        in BardState frame,
        BardControl control,
        in BardTuning tuning,
        in LeafContext leaf,
        long windowStartRelativeMs,
        bool songOnBurst,
        long songWindowStartRelativeMs,
        int capacity,
        Span<BardSequenceSearch.OgcdOption> destination)
    {
        if (capacity <= 0 || destination.IsEmpty)
            return 0;
        // 上限是"一个集合最多几发"的缓冲容量（不是收益参数）：训练器可把每槽预算降到 1，
        // 往上则以 `MaxOgcdOptions` 兜住手滑传入的大值。
        if (capacity > BardSequenceSearch.MaxOgcdOptions)
            capacity = BardSequenceSearch.MaxOgcdOptions;

        // ① 结构动作：旧资格 + 旧档位，最多 min(容量, 2) 发。
        Span<BardAction> structural = stackalloc BardAction[BardSequenceSearch.MaxOgcdOptions];
        var structuralCount = CollectStructuralOgcds(
            in roll, in frame, control, in tuning, windowStartRelativeMs, songOnBurst,
            songWindowStartRelativeMs, capacity, structural, out var structuralSongPlan);

        // 结构动作打进一份 rollout：纯伤害的边际就在"结构动作已经打出去"的那份状态上量。
        var baseRoll = roll.Clone();
        Span<BardAction> applied = stackalloc BardAction[BardSequenceSearch.MaxOgcdOptions];
        var appliedStructural = ApplyOgcdPicks(ref baseRoll, in frame, in tuning, structural, structuralCount, applied);
        var songPlanFirst = appliedStructural > 0 && structuralSongPlan;

        // ② 纯伤害短名单：按叶分边际排序，取容量允许的前两发。
        Span<BardAction> damage = stackalloc BardAction[BardSequenceSearch.MaxOgcdOptions];
        var damageCount = capacity > appliedStructural
            ? CollectDamageOgcdShortlist(in baseRoll, in frame, control, in tuning, in leaf, capacity - appliedStructural, damage)
            : 0;

        var written = 0;
        if (appliedStructural > 0)
        {
            WriteOption(destination, ref written, new BardSequenceSearch.OgcdOption(
                applied[0],
                appliedStructural > 1 ? applied[1] : null,
                appliedStructural,
                songPlanFirst));
            if (damageCount > 0)
            {
                WriteOption(destination, ref written, new BardSequenceSearch.OgcdOption(
                    applied[0], damage[0], 2, songPlanFirst));
            }
        }
        else
        {
            WriteOption(destination, ref written, BardSequenceSearch.OgcdOption.Empty);
            if (damageCount > 0)
                WriteOption(destination, ref written, new BardSequenceSearch.OgcdOption(damage[0], null, 1, false));
            if (damageCount > 1)
                WriteOption(destination, ref written, new BardSequenceSearch.OgcdOption(damage[0], damage[1], 2, false));
        }

        // 集合分支上限是收益参数的一维（`BardTuning.OgcdSetBranches`）：截断只在生成之后做，
        // 排序与筛选准则一个字不动。先验 4 ≥ 这里最多写出的 3 个，所以先验路径逐位不变。
        var branchLimit = Math.Clamp(tuning.OgcdSetBranches, 1, BardSequenceSearch.MaxOgcdOptions);
        return written < branchLimit ? written : branchLimit;
    }

    // 结构动作的短名单：资格与排序与改造前的分档贪心**逐位相同**（歌的三档 + 到期的爆发开关）。
    // `songPlanFirst` 回答第一发是不是 `SongPlanBand`（放浪神重唱，或 P6 的提前切歌）。
    private static int CollectStructuralOgcds(
        in BardRollout roll,
        in BardState frame,
        BardControl control,
        in BardTuning tuning,
        long windowStartRelativeMs,
        bool songOnBurst,
        long songWindowStartRelativeMs,
        int capacity,
        Span<BardAction> destination,
        out bool songPlanFirst)
    {
        Span<BardAction> pool = stackalloc BardAction[BardActions.Count];
        Span<byte> bands = stackalloc byte[BardActions.Count];
        Span<float> values = stackalloc float[BardActions.Count];
        var state = roll.ToState(in frame);
        var noSong = roll.Song == BardSong.None || roll.SongRemainingMs <= 0;
        var count = 0;

        for (var index = 0; index < BardActions.Count; index++)
        {
            var action = (BardAction)index;
            ref readonly var def = ref BardActions.Of(action);
            if ((def.Tags & BardActionTag.Ogcd) == 0)
                continue;
            if (control.IsBlocked(action) || !roll.CanUse(action))
                continue;

            byte band;
            if ((def.Tags & BardActionTag.Song) != 0)
            {
                if (songOnBurst
                    && !control.BurstBlocked
                    && action == BardAction.WanderersMinuet
                    && roll.Song != BardSong.WanderersMinuet
                    && PlannedWindowInsideSongRange(roll.NowMs, songWindowStartRelativeMs))
                {
                    // B 的歌轴（歌的第一子档）：放浪神就绪 + 规划窗还在它的覆盖范围里 ⇒ 现在就唱，
                    // 顶掉当前歌。没歌时也走这一档（这样整套歌轴从放浪神开始）。
                    band = SongPlanBand;
                }
                else if (noSong)
                {
                    // 没歌时换歌是**结构动作**，排最高档。其余歌的取值与排序与改造前一致。
                    band = NoSongBand;
                }
                else if (BardSequenceValuation.IsSongCutDue(roll, action))
                {
                    // P6：当前歌只剩 1~2 秒时允许提前切下一首（43/43/34，保证 120 秒周期无空档）。
                    band = SongPlanBand;
                }
                else
                {
                    // 有歌在唱时不换：换歌清诗心，而"提前换"的收益搜索看不见。
                    continue;
                }
            }
            else if ((def.Tags & BardActionTag.BurstCooldown) != 0)
            {
                if (!BardSequenceValuation.IsDue(roll, action))
                    continue;
                // P2b 的开窗门：窗口没到就不许交。门关时这一档整档跳过，于是这一槽退到纯伤害 oGCD。
                if (windowStartRelativeMs != BardSequenceSearch.NoWindowGate
                    && !BardWindowPlanner.Allows(roll.NowMs, windowStartRelativeMs, in tuning))
                    continue;
                band = BurstBand;
            }
            else
            {
                // 纯伤害在 `CollectDamageOgcdShortlist` 里单独排。
                continue;
            }

            pool[count] = action;
            bands[count] = band;
            values[count] = BardDamageModel.ObjectiveDamage(in state, action, in tuning);
            count++;
        }

        var written = 0;
        songPlanFirst = false;
        for (var pick = 0; pick < capacity && pick < count; pick++)
        {
            var bestIndex = -1;
            var bestBand = byte.MaxValue;
            var bestValue = float.NegativeInfinity;
            for (var candidate = 0; candidate < count; candidate++)
            {
                if (bands[candidate] == byte.MaxValue)
                    continue;
                if (bands[candidate] > bestBand)
                    continue;
                if (bands[candidate] == bestBand && values[candidate] <= bestValue)
                    continue;
                bestBand = bands[candidate];
                bestValue = values[candidate];
                bestIndex = candidate;
            }

            if (bestIndex < 0)
                break;
            if (pick == 0 && bestBand == SongPlanBand)
                songPlanFirst = true;
            destination[written++] = pool[bestIndex];
            bands[bestIndex] = byte.MaxValue;
        }

        return written;
    }

    // 纯伤害的短名单：**按"打进 rollout 之后的 `LeafScore` 边际"降序**，平手按动作序号升序
    // （扫描顺序保留先到的那个，确定性）。资格沿用 `DamageOgcdDue`（完美音调"攒满再打"的门）。
    private static int CollectDamageOgcdShortlist(
        in BardRollout baseRoll,
        in BardState frame,
        BardControl control,
        in BardTuning tuning,
        in LeafContext leaf,
        int max,
        Span<BardAction> destination)
    {
        if (max <= 0 || destination.IsEmpty)
            return 0;
        Span<BardAction> pool = stackalloc BardAction[BardActions.Count];
        Span<double> margins = stackalloc double[BardActions.Count];
        Span<bool> taken = stackalloc bool[BardActions.Count];
        var baseScore = BardSequenceValuation.LeafScore(in baseRoll, leaf.HorizonEndMs);
        var count = 0;

        for (var index = 0; index < BardActions.Count; index++)
        {
            var action = (BardAction)index;
            ref readonly var def = ref BardActions.Of(action);
            if ((def.Tags & BardActionTag.Ogcd) == 0)
                continue;
            // 结构动作已经在上面取过，这里只排剩下的（歌 / 到期的爆发开关不重复估值）。
            if ((def.Tags & (BardActionTag.Song | BardActionTag.BurstCooldown)) != 0)
                continue;
            if (control.IsBlocked(action) || !baseRoll.CanUse(action))
                continue;
            if (!BardSequenceValuation.DamageOgcdDue(in baseRoll, action, in tuning))
                continue;

            pool[count] = action;
            margins[count] = OgcdLeafScoreDelta(in baseRoll, in frame, in tuning, in leaf, baseScore, action);
            count++;
        }

        var written = 0;
        for (var rank = 0; rank < max && rank < count; rank++)
        {
            var bestIndex = -1;
            var bestMargin = double.NegativeInfinity;
            for (var candidate = 0; candidate < count; candidate++)
            {
                if (taken[candidate] || margins[candidate] <= bestMargin)
                    continue;
                bestMargin = margins[candidate];
                bestIndex = candidate;
            }

            if (bestIndex < 0)
                break;
            taken[bestIndex] = true;
            destination[written++] = pool[bestIndex];
        }

        return written;
    }

    // 把一发 oGCD 打进 rollout 之后的**叶分边际**。等价于"clone 当前 roll → apply 这一发 → LeafScore"
    // 减去基准分，但**不克隆三张逐动作表**：`SubmitOgcd` 只改这个动作自己的充能与复唱两个数组条目
    // （其余全是结构体标量），探针用完把这两个条目还原，结果与真克隆逐位相同。
    private static double OgcdLeafScoreDelta(
        in BardRollout baseRoll,
        in BardState frame,
        in BardTuning tuning,
        in LeafContext leaf,
        double baseScore,
        BardAction action)
    {
        if (baseRoll.Charges is null || baseRoll.RecastRemainingMs is null)
            return double.NegativeInfinity;
        var probe = baseRoll;
        var index = (int)action;
        var savedCharge = probe.Charges[index];
        var savedRecast = probe.RecastRemainingMs[index];
        var before = probe.ToState(in frame);
        probe.Damage += BardSequenceValuation.ImmediateDamage(in before, action) + BardSequenceValuation.PartyCredit(in before, action, in tuning);
        probe.SubmitOgcd(action, BardDamageModel.CurrentMultiplier(in before));
        var score = BardSequenceValuation.LeafScore(in probe, leaf.HorizonEndMs);
        probe.Charges[index] = savedCharge;
        probe.RecastRemainingMs[index] = savedRecast;
        return score - baseScore;
    }

    // 把一个集合的候选收成 1 个：按同一把尺子（`LeafScore`）取最优，只写回 `options[0]` 并返回 1。
    internal static int KeepBest(
        in BardRollout baseRoll,
        in BardState frame,
        in BardTuning tuning,
        in LeafContext leaf,
        Span<BardSequenceSearch.OgcdOption> options,
        int count)
    {
        Span<BardAction> applied = stackalloc BardAction[BardSequenceSearch.MaxOgcdOptions];
        var bestIndex = 0;
        var bestScore = double.NegativeInfinity;
        for (var index = 0; index < count; index++)
        {
            var probe = baseRoll.Clone();
            ApplyOption(ref probe, in frame, in tuning, in options[index], applied);
            var score = BardSequenceValuation.LeafScore(in probe, leaf.HorizonEndMs);
            if (score <= bestScore)
                continue;
            bestScore = score;
            bestIndex = index;
        }

        if (bestIndex > 0)
            options[0] = options[bestIndex];
        return 1;
    }

    // 写一个集合（去重 + 上限）。去重键是"几发 + 两发分别是谁"，与顺序有关（顺序决定执行顺序）。
    private static void WriteOption(Span<BardSequenceSearch.OgcdOption> destination, ref int written, in BardSequenceSearch.OgcdOption option)
    {
        if (written >= destination.Length || written >= BardSequenceSearch.MaxOgcdOptions)
            return;
        for (var index = 0; index < written; index++)
        {
            if (destination[index].Count == option.Count
                && destination[index].First == option.First
                && destination[index].Second == option.Second)
                return;
        }

        destination[written++] = option;
    }

    // 把一个集合打进 rollout（**不推进时间**）。每一发在 apply 前重新问一次 `CanUse`：前一发可能改了
    // 倍率 / proc / 诗心；不可用就跳过那一发，**不回退成贪心**。
    internal static int ApplyOption(
        ref BardRollout roll,
        in BardState frame,
        in BardTuning tuning,
        in BardSequenceSearch.OgcdOption option,
        Span<BardAction> applied)
    {
        Span<BardAction> picks = stackalloc BardAction[BardSequenceSearch.MaxOgcdOptions];
        var count = 0;
        if (option.First is { } first)
            picks[count++] = first;
        if (option.Second is { } second && count < picks.Length)
            picks[count++] = second;
        return ApplyOgcdPicks(ref roll, in frame, in tuning, picks, count, applied);
    }

    // 把 `picks[0..count)` 打进这份 rollout（**不推进时间**）。每一发都重新投影一次状态：前一发可能
    // 改了倍率 / proc / 诗心。实际打进去的那些写回 `applied`（前一手可能让后一发不再可用，例如同一帧
    // 两发都要尾声），返回个数。
    private static int ApplyOgcdPicks(
        ref BardRollout roll,
        in BardState frame,
        in BardTuning tuning,
        ReadOnlySpan<BardAction> picks,
        int count,
        Span<BardAction> applied)
    {
        var written = 0;
        for (var index = 0; index < count; index++)
        {
            var action = picks[index];
            if (!roll.CanUse(action))
                continue;
            var before = roll.ToState(in frame);
            roll.Damage += BardSequenceValuation.ImmediateDamage(in before, action) + BardSequenceValuation.PartyCredit(in before, action, in tuning);
            roll.SubmitOgcd(action, BardDamageModel.CurrentMultiplier(in before));
            applied[written++] = action;
        }

        return written;
    }

    // 放浪神覆盖门：规划窗起点 `t_w`（相对决策帧）落在
    // `[now − 1 000, now + 45 000 − 2 500]` 时，现在唱放浪神还罩得住这一窗（上界留一格 GCD）。
    // 不开开窗规划（`BardSequenceSearch.NoWindowGate`）时这一档不开——没有 `t_w` 就没有"覆盖范围"可判。
    private static bool PlannedWindowInsideSongRange(long nowRelativeMs, long windowStartRelativeMs) =>
        windowStartRelativeMs != BardSequenceSearch.NoWindowGate
        && windowStartRelativeMs >= nowRelativeMs - SongPlanLeadMs
        && windowStartRelativeMs
           <= nowRelativeMs + BardSongCoverage.SongDurationMs - BardWindowSchedule.DefaultGcdMs;
}