using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>一条 Monte-Carlo 回报：`(scenario, t, action, Q)`，`Q` = 强制这一发之后按生产策略续跑的收场目标。</summary>
internal sealed record UtilityMonteCarloRow(string Scenario, long AtMs, string Action, double Q);

/// <summary>探索数据集的读数（证据；不参与哈希）。</summary>
internal sealed record UtilityExploration(
    IReadOnlyList<UtilityStateSample> States,
    IReadOnlyList<UtilityMonteCarloRow> MonteCarlo,
    IReadOnlyList<string> Scenarios,
    int Episodes,
    long TotalSimulatedMs,
    int DecisionPoints,
    long WallClockMs,
    long MonteCarloWallClockMs);

/// <summary>
/// D4 的**探索数据集**：沿生产轨迹的决策点采样状态，记录
/// `(features(s), a, r, features(s'), done)` 转移与一小撮 Monte-Carlo 回报。
///
/// **三道候选资格门是关掉的**：采样面用 `BardPolicy.CopyGcdCandidates`（诊断面，只含
/// `view.Ready` + 玩家控制 + DoT 黑名单），它**不**经过 `CollectGcdCandidates` 里的三道门
/// （伶牙俐齿到期/快照、绝峰箭 80 点与压窗、完美音调的切歌相位）。所以数据里会出现生产搜索
/// 永远不会考虑的动作——这正是计划要的"不是当前策略的轨迹"（避免自证循环）。
///
/// **两处口径写死**：
/// <list type="number">
/// <item>动作集 = **GCD lane**（与 D0 的候选面同一条）。oGCD 仍由生产策略决定——包不暴露逐帧
///       oGCD 选项表，硬造一份会让"探索"与线上决策分叉。转移的 `r` 只含这一发 GCD 的直伤/团辅
///       与这一格的 DoT 跳伤，不含 oGCD 伤害；`V(s')` 靠特征（buff/proc/DoT 剩余）吃进 oGCD 的后果。</item>
/// <item>`V_0` 优先取采样状态上的 `max_a Q^π(s,a)`（D0 式 ceiling 续跑），没被 MC 抽到的状态退回
///       现行搜索的 8 槽最优序列分；与计划 §D4「初始化」的「一步替代」逐字对应。Monte-Carlo 回报
///       同时是 V_0 的来源与外部校验，不进 FVI 的拟合目标。</item>
/// </list>
/// </summary>
internal static class UtilitySampler
{
    // 转移的"一格"与搜索的决策单元一致：一个 GCD 槽（2 500 ms）。
    private static readonly long SlotMs = BardRollout.GcdSlotMs;

    /// <summary>
    /// 抽样并生成数据集。<paramref name="fightLimit"/> 是全局状态上限（0 = 不设上限），
    /// <paramref name="stride"/> 是每多少决策点取一个，<paramref name="mcLimit"/> 是 Monte-Carlo
    /// 状态上限（0 = 不算 MC）。
    /// </summary>
    internal static UtilityExploration Explore(
        IReadOnlyList<CeilingFight> fights,
        EpisodeOptions episode,
        float[] weights,
        int stride,
        int fightLimit,
        int mcLimit,
        int workers)
    {
        ArgumentNullException.ThrowIfNull(fights);
        if (stride < 1)
            throw new ArgumentOutOfRangeException(nameof(stride), stride, "stride must be at least 1.");
        if (fightLimit < 0)
            throw new ArgumentOutOfRangeException(nameof(fightLimit), fightLimit, "max states must be >= 0.");
        if (mcLimit < 0)
            throw new ArgumentOutOfRangeException(nameof(mcLimit), mcLimit, "max MC states must be >= 0.");
        if (workers < 1)
            throw new ArgumentOutOfRangeException(nameof(workers), workers, "--workers must be at least 1.");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var points = new List<SamplePoint>(512);
        var scenarios = new List<string>(fights.Count);
        var totalSimulatedMs = 0L;
        var decisionPoints = 0;
        // 每场配额：全局上限按场数均分，保证 `mix*` / `lindwurm` 这些长场次也有状态（否则短场先占满
        // 全局上限，V 只在 0–20 秒的区间里有样本）。除不尽时最后一场吃掉余数。
        var perFightCap = fightLimit > 0 ? Math.Max(1, fightLimit / fights.Count) : 0;
        for (var fightIndex = 0; fightIndex < fights.Count; fightIndex++)
        {
            var fight = fights[fightIndex];
            scenarios.Add(fight.Name);
            var snapshots = new List<GcdCandidateSnapshot>(512);
            var plain = CeilingHarness.RunBaseline(fight, episode, weights, snapshots.Add);
            totalSimulatedMs += fight.DurationMs;
            var (decisions, _) = CeilingHarness.CollectDecisions(plain, snapshots, limit: null);
            decisionPoints += decisions.Count;
            if (decisions.Count == 0)
                continue;

            var byFrame = new Dictionary<long, GcdCandidateSnapshot>(snapshots.Count);
            foreach (var snapshot in snapshots)
                byFrame.TryAdd(snapshot.AtMs, snapshot);
            var timeline = BardEpisodeRunner.ToTimeline(
                fight.Scenario.Schedule ?? episode.Schedule ?? FightSchedule.Free);
            var fightEndElapsedMs = timeline.FightEndMs ?? 0L;

            var taken = 0;
            var cap = perFightCap;
            if (cap > 0 && fightIndex == fights.Count - 1)
                cap = Math.Max(cap, fightLimit - points.Count);
            for (var index = 0; index < decisions.Count; index += stride)
            {
                if (cap > 0 && taken >= cap)
                    break;
                if (fightLimit > 0 && points.Count >= fightLimit)
                    break;
                if (!byFrame.TryGetValue(decisions[index].AtMs, out var snapshot))
                    continue;
                points.Add(new SamplePoint(fight, episode, decisions, index, snapshot, fightEndElapsedMs));
                taken++;
            }

            Console.WriteLine(
                $"  {fight.Name}: decisions={decisions.Count} sampled={taken} "
                + $"fightEnd={(fightEndElapsedMs > 0 ? $"{fightEndElapsedMs}ms" : "unknown")}");
        }

        // 状态 + 转移：纯算术（不建世界）。特征/动作集用包里的同一份定义与同一套 `CanUse`。
        // **顺序**：先跑 Monte-Carlo 子样（它决定 V_0 的目标），再建状态——V_0 优先用
        // `max_a Q^π(s,a)`（D0 式续跑）；没被 MC 抽到的状态退回现行搜索的 8 槽分（"一步替代"）。
        var monteCarlo = new List<UtilityMonteCarloRow>(mcLimit * 8);
        var mcClock = System.Diagnostics.Stopwatch.StartNew();
        var mcBest = new Dictionary<(string Scenario, long AtMs), double>();
        if (mcLimit > 0 && points.Count > 0)
        {
            // 全部状态都 MC 时不再抽样；否则等距取 `mcLimit` 个。
            var selected = new List<SamplePoint>(Math.Min(mcLimit, points.Count));
            if (mcLimit >= points.Count)
            {
                selected.AddRange(points);
            }
            else
            {
                var step = Math.Max(1, points.Count / mcLimit);
                for (var index = 0; index < points.Count && selected.Count < mcLimit; index += step)
                    selected.Add(points[index]);
            }

            var work = new List<(int Point, int Candidate)>(selected.Count * 8);
            for (var pointIndex = 0; pointIndex < selected.Count; pointIndex++)
                for (var candidateIndex = 0; candidateIndex < selected[pointIndex].Snapshot.Candidates.Count; candidateIndex++)
                    work.Add((pointIndex, candidateIndex));
            var rows = new UtilityMonteCarloRow[work.Count];
            Parallel.For(
                0,
                work.Count,
                new ParallelOptions { MaxDegreeOfParallelism = workers },
                workIndex =>
                {
                    var (pointIndex, candidateIndex) = work[workIndex];
                    var point = selected[pointIndex];
                    var candidate = point.Snapshot.Candidates[candidateIndex].Action;
                    var plan = CeilingHarness.BuildPlan(
                        point.Decisions, point.DecisionIndex, candidate, continuationBeamWidth: null);
                    var result = CeilingHarness.RunForced(point.Fight, point.Episode, weights, plan);
                    rows[workIndex] = new UtilityMonteCarloRow(
                        point.Fight.Name,
                        point.Snapshot.AtMs,
                        CeilingSequentialRunner.ActionName(candidate),
                        result.ObjectiveValue);
                });
            monteCarlo.AddRange(rows);
            foreach (var row in monteCarlo)
            {
                var key = (row.Scenario, row.AtMs);
                if (!mcBest.TryGetValue(key, out var best) || row.Q > best)
                    mcBest[key] = row.Q;
            }
        }

        mcClock.Stop();
        var states = new List<UtilityStateSample>(points.Count);
        foreach (var point in points)
            states.Add(BuildState(point, mcBest));
        clock.Stop();
        return new UtilityExploration(
            states, monteCarlo, scenarios, fights.Count, totalSimulatedMs, decisionPoints,
            clock.ElapsedMilliseconds, mcClock.ElapsedMilliseconds);
    }

    // 一个采样点 → 特征 + 这一格**全部合法 GCD** 的转移。动作集与 D0 的候选面同宽：
    // `CopyGcdCandidates` 已经关掉了三道资格门（只留 Ready / 控制 / DoT 黑名单）。
    private static UtilityStateSample BuildState(
        SamplePoint point, IReadOnlyDictionary<(string Scenario, long AtMs), double> mcBest)
    {
        var state = point.Snapshot.State;
        var root = point.Snapshot.Root.Clone();
        Span<float> buffer = stackalloc float[BardUtilityFeatures.Count];
        BardUtilityFeatures.Fill(in root, in state, point.FightEndElapsedMs, buffer);
        var features = new double[BardUtilityFeatures.Count];
        for (var index = 0; index < features.Length; index++)
            features[index] = buffer[index];

        var transitions = new List<UtilityTransitionSample>(16);
        // 决策帧上 GCD 应该就绪；不 ready 的帧没有"这一格"可言，直接跳过动作枚举（状态仍然保留：
        // 它仍然是 V 的一个样本点）。
        var gcdReady = root.GcdRemainingMs() <= 0;
        if (gcdReady)
        {
            var blacklisted = state.CurrentTarget.IsDotBlacklisted;
            var tuning = BardTuning.Prior;
            var nextBuffer = new float[BardUtilityFeatures.Count];
            for (var index = 0; index < BardActions.Count; index++)
            {
                var action = (BardAction)index;
                ref readonly var def = ref BardActions.Of(action);
                if ((def.Tags & BardActionTag.Gcd) == 0)
                    continue;
                // DoT 黑名单是环境硬约束（与搜索同一条），不是资格门：它不进训练空间。
                if (blacklisted && (def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
                    continue;
                if (!root.CanUse(action))
                    continue;
                // 伶牙俐齿是 `RefreshOnly`：两条 DoT 都不在场时世界会拒掉这一发。这不是资格门，
                // 是"能不能放"的硬前提；不跳过会让探索数据里出现一笔现实中不会发生的直伤。
                if (action == BardAction.IronJaws
                    && root.CausticRemainingMs <= 0 && root.StormRemainingMs <= 0)
                {
                    continue;
                }

                var child = root.Clone();
                var before = child.Damage;
                var projected = child.ToState(in state);
                child.Damage += BardSequenceSearch.ImmediateDamage(in projected, action)
                                + BardSequenceSearch.PartyCredit(in projected, action, in tuning);
                child.SubmitGcd(action, BardDamageModel.CurrentMultiplier(in projected));
                var nowElapsed = state.ElapsedMs;
                var remaining = point.FightEndElapsedMs > 0
                    ? Math.Max(0L, point.FightEndElapsedMs - (nowElapsed + child.NowMs))
                    : Math.Max(0L, BardUtility.NominalHorizonMs - child.NowMs);
                var step = Math.Min(SlotMs, remaining);
                child.Advance(step);
                var done = step < SlotMs || remaining <= SlotMs;

                BardUtilityFeatures.Fill(in child, in state, point.FightEndElapsedMs, nextBuffer);
                var next = new double[BardUtilityFeatures.Count];
                for (var feature = 0; feature < next.Length; feature++)
                    next[feature] = nextBuffer[feature];
                transitions.Add(new UtilityTransitionSample(
                    next, child.Damage - before, done, CeilingSequentialRunner.ActionName(action)));
            }
        }

        // V_0：采样状态上的 D0 式续跑（max_a Q^π）优先；没被 MC 抽到的状态退回现行搜索价值。
        var hasMonteCarlo = mcBest.TryGetValue((point.Fight.Name, point.Snapshot.AtMs), out var monteCarloBest);
        return new UtilityStateSample
        {
            Features = features,
            Actions = transitions,
            V0Target = hasMonteCarlo ? monteCarloBest : point.Snapshot.SearchScore,
            V0Source = hasMonteCarlo ? "mc" : "search",
            Scenario = point.Fight.Name,
            AtMs = point.Snapshot.AtMs,
        };
    }

    private sealed record SamplePoint(
        CeilingFight Fight,
        EpisodeOptions Episode,
        IReadOnlyList<CeilingDecision> Decisions,
        int DecisionIndex,
        GcdCandidateSnapshot Snapshot,
        long FightEndElapsedMs);
}
