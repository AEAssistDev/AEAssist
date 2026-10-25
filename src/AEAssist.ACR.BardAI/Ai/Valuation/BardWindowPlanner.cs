using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **开窗时机规划**（纯函数）：决定这一轮爆发窗**什么时候开**。
/// **为什么需要它**：oGCD 贪心是"到期的爆发开关 ASAP"，"这一窗早开还是晚开"根本不在搜索的自由度里。
/// 实测 lindwurm 上 beam 比学习臂少 1 721，其中 **`partyBuff` 占 −762（44 %）**——团辅只由"开窗时机 +
/// 光明神的 coda 层数"决定，而队伍的爆发是**有相位**的：世界每 120 秒有一个 `[5s, 30s)` 的队伍爆发窗
/// （`SimulatedPartySpec.Default` 的 `BurstStartMs` / `BurstDurationMs` / `BurstFactor`），窗口里队友
/// 伤害翻倍。我们的爆发打在那 25 秒里，队伍吃到的那份增量才是 `partyBuff` 的主要来源。
/// **候选与打分**：候选 = `现在, +2.5 s, …, +30 s`（13 个），
/// <code>
/// score(t_w) = Σ_{t ∈ [t_w, t_w+20s), 每 2.5 s 一格}  M_self × (1 + θ × partyPeak(t))
///              − t_w 的延后代价
/// </code>
/// <list type="bullet">
/// <item>**`partyPeak(t)`**：队伍爆发的相位，包看不到世界，按已知周期重算一份——与支援窗口同一个
/// 120 000 ms 周期（复用 `BardObservation.PartyBuff*` 常量，窗长 25 秒抄 `SimulatedPartySpec`）。
/// **若与世界不符，改这里的三个常量一处**。</item>
/// <item>**`θ`** 直接复用 `BardTuning.PartyBuffWeight`（先验 2.0，与 `BardDamageModel.ObjectiveDamage`
/// 同一个数），**不新造常数**；
/// **`M_self`** = 窗内自己的倍率（猛者 1.15 × 光明神 2 % × 尾声数），对所有候选相同。</item>
/// <item>**不可选中 / 截断**：落在时间轴不可选中窗里那一格记 0；`FightEndMs` 已知且装不下 20 秒时整窗
/// 记 0。**延后代价**：`delayMs / 20_000 × 1.15`，只用来在"两个候选一样好"时偏早，不会压过相位对齐的
/// 收益。</item>
/// </list>
/// **它不做的事**：不排歌轴、不改 GCD 选择、不改任何单格定价。只回答一个数：`t_w`（绝对战斗时刻）；
/// 迟滞（何时锁定、何时重算）在 <see cref="BardDecisionLoop"/> 的跨帧状态里。
/// </summary>
public static class BardWindowPlanner
{
    /// <summary>候选之间的步长（毫秒）：一个 GCD 槽。</summary>
    public const long StepMs = BardWindowSchedule.DefaultGcdMs;

    /// <summary>爆发窗的长度（毫秒）：猛者 / 战斗之声 / 光明神都是 20 秒。</summary>
    public const long WindowMs = BardWindowSchedule.DefaultWindowMs;

    /// <summary>规划地平线（毫秒）：最晚可以把窗推到 30 秒后。</summary>
    public const long HorizonMs = 30_000;

    /// <summary>队伍爆发窗在周期内的起点（毫秒）：`SimulatedPartySpec.Default.BurstStartMs`（与支援窗口同起点）。</summary>
    public const long PartyBurstStartMs = 5_000;

    /// <summary>队伍爆发窗的长度（毫秒）：`SimulatedPartySpec.Default.BurstDurationMs`（5~30 秒）。</summary>
    public const long PartyBurstDurationMs = 25_000;

    // 开窗门的**提前量**（毫秒）不在这里：它是收益参数的一维
    // `BardTuning.WindowGateLeadMs`（先验 250）。`t_w − 250` 起就允许交爆发开关——调度器把提交排在
    // 动画锁之后，留 250 ms 让"到点"与"真的打出去"不错过那一格。

    // 延后代价的系数：猛者 15 % 摊到 20 秒窗（见类注释最后一条）。
    private const float DelayCoefficient = 1.15f;

    // 猛者强击 125 = ×1.15、光明神 2964 = 每层尾声 +2 %（`SimulatedActionSpec.cs` 的
    // `new(125, Player, 1.15f)` 与 `PerStackBonus: 0.02f`）。
    private const float RagingStrikesMultiplier = 1.15f;
    private const float RadiantFinalePerCodaBonus = 0.02f;

    /// <summary>窗内自己的增伤倍率（猛者 × 光明神按尾声数）。所有候选相同，只影响分数的量级。</summary>
    public static float SelfMultiplier(int codaCount)
    {
        var finale = codaCount > 0 ? 1f + (RadiantFinalePerCodaBonus * codaCount) : 1f;
        return RagingStrikesMultiplier * finale;
    }

    /// <summary>
    /// **队伍爆发的相位强度**：`[5s, 30s)` 里是 1（队友 DPS 翻倍），其余是 0；与支援窗口同一条周期式。
    /// </summary>
    public static float PartyPeak(long atElapsedMs)
    {
        var phase = ((atElapsedMs % BardObservation.PartyBuffCycleMs) + BardObservation.PartyBuffCycleMs)
                    % BardObservation.PartyBuffCycleMs;
        return phase >= PartyBurstStartMs && phase < PartyBurstStartMs + PartyBurstDurationMs ? 1f : 0f;
    }

    /// <summary>
    /// 一个候选窗口的分数：20 秒里每一格 `M_self × (1 + θ × partyPeak)` 之和；不可选中格记 0，
    /// `FightEndMs` 已知且装不下整个窗时整窗记 0。
    /// </summary>
    /// <param name="windowStartMs">窗口起点（绝对战斗时刻）。</param>
    /// <param name="timeline">时间轴（空表 = 全程可选中、不知道结束时刻）。</param>
    /// <param name="selfMultiplier">窗内自己的增伤倍率。</param>
    /// <param name="tuning">当次参数集（θ 读 <see cref="BardTuning.PartyBuffWeight"/>，与 `ObjectiveDamage` 同一份）。</param>
    public static float WindowScore(
        long windowStartMs, BardTimeline timeline, float selfMultiplier, in BardTuning tuning)
    {
        // 这一窗会被截断（剩余战斗时间 < 20 秒）：整窗记 0，别把爆发打在半截里。
        if (timeline.FightEndMs is { } fightEnd && windowStartMs + WindowMs > fightEnd)
            return 0f;

        var weight = tuning.PartyBuffWeight;
        var sum = 0f;
        for (var slot = 0; slot < (int)(WindowMs / StepMs); slot++)
        {
            var at = windowStartMs + (slot * StepMs);
            // 不可选中：那一格打不出任何东西。
            if (timeline.IsInside(at, BardTimelineFlags.Untargetable))
                continue;
            sum += selfMultiplier * (1f + (weight * PartyPeak(at)));
        }

        return sum;
    }

    /// <summary>
    /// 选窗口起点：在 `现在 … 现在+30s`（每 2.5 秒一个候选）里取分数最高的，同分取**更早**的。
    /// **最优候选没比"现在就开"高出 <see cref="BardTuning.WindowDeadZone"/> 时直接返回现在**。
    /// </summary>
    /// <remarks>
    /// **死区是收益参数的一维**（<see cref="BardTuning.WindowDeadZone"/>，先验 0.04，范围 0..0.15），
    /// 不在这里另写常量：生产读 `BardPolicy.Tuning`，训练器搜的就是同一个数。
    /// **为什么需要死区（`free` 实测）**：`auto` 与 `off` 的**动作计数与 potency 逐项相同**，差别只是
    /// 整条序列后移了约 2 秒——`partyBuff` −213、`expected` −109，而对齐收益是 0（队伍窗只出现两次，
    /// 第二次贴着战斗结束）。那 2 秒相位偏移是**纯代价**，所以"收益不够大就别动"：挪窗必须换来
    /// ≥ 4 % 的窗口价值。取值按预注册规则在 `{0.01, 0.02, 0.04}` 里扫过、取 aggregate 最大者。
    /// </remarks>
    /// <param name="state">本帧事实（只读 `CodaCount` 与时间轴时基 `TimelineElapsedMs`/`ElapsedMs`）。</param>
    /// <param name="timeline">时间轴（不可选中窗与结束时刻）。</param>
    /// <param name="tuning">当次参数集（θ / 死区）。</param>
    public static long ChooseWindowStart(in BardState state, BardTimeline timeline, in BardTuning tuning)
    {
        var now = timeline.NowMs(in state);
        var selfMultiplier = SelfMultiplier(state.CodaCount);
        var nowScore = WindowScore(now, timeline, selfMultiplier, in tuning);
        var best = now;
        var bestScore = float.NegativeInfinity;
        for (var step = 0; step * StepMs <= HorizonMs; step++)
        {
            var delayMs = step * StepMs;
            var candidate = now + delayMs;
            var score = WindowScore(candidate, timeline, selfMultiplier, in tuning) - DelayCost(delayMs);
            if (score <= bestScore)
                continue;
            bestScore = score;
            best = candidate;
        }

        // 死区：不挪（`now` 自己的分数就是**没有延后代价**的基准，所以这里与它比）。
        return bestScore > nowScore * (1f + tuning.WindowDeadZone) ? best : now;
    }

    /// <summary>延后的机会成本（与窗口分数同一量纲）：`delay / 20 000 × 1.15`。</summary>
    /// <param name="delayMs">把窗推迟了多少毫秒。</param>
    public static float DelayCost(long delayMs) =>
        delayMs <= 0 ? 0f : (delayMs / (float)WindowMs) * DelayCoefficient;

    /// <summary>
    /// 开窗门：**只判下界**——`now ≥ t_w − WindowGateLeadMs` 才允许交爆发开关。提前量是收益参数的一维
    /// （<see cref="BardTuning.WindowGateLeadMs"/>，先验 250）。**上界不判**：门开过之后一直开着，
    /// 因为迟滞已在 `BardDecisionLoop.EnsureWindowStart`，再加一条上界会把"窗内第二件开关"挡掉。
    /// </summary>
    /// <param name="nowRelativeMs">搜索节点相对决策帧的时刻。</param>
    /// <param name="windowStartRelativeMs">窗口起点相对决策帧的时刻。</param>
    /// <param name="tuning">当次参数集（提前量）。</param>
    public static bool Allows(long nowRelativeMs, long windowStartRelativeMs, in BardTuning tuning) =>
        nowRelativeMs >= windowStartRelativeMs - tuning.WindowGateLeadMs;
}
