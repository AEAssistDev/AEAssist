using System.Globalization;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze priority-model` 的实验流程：基线回放 → 模型保真 → beam 求解 → 计划回放 → 判定。
///
/// <para>
/// 四次跑世界之外没有任何副作用：不写配置、不动生产策略、不改世界。保真门那一步喂给模型的是
/// 基线**实际提交**的序列（<see cref="RoutineHost.DecisionLog"/>，带每一步观测到的灵魂之声/诗心），
/// 不是"理论上该打什么"；只有这样才能把模型与世界放在同一条 时间轴 上比。
/// </para>
/// </summary>
internal sealed class PriorityModelExperiment
{
    private readonly PriorityModelOptions _options;
    private readonly Action<string> _log;

    /// <summary>按参数面造一次实验。</summary>
    /// <param name="options">参数。</param>
    /// <param name="log">进度输出（默认丢弃）。</param>
    public PriorityModelExperiment(PriorityModelOptions options, Action<string>? log = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _log = log ?? (_ => { });
    }

    /// <summary>跑完整条流程。</summary>
    public PriorityModelReport Run()
    {
        var parses = ScenarioEvalCommand.LoadParses(ScenarioConstants.DataRoot, _options.Set);
        if (parses.Count == 0)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"set '{_options.Set}' has no reference parses under {ScenarioConstants.DataRoot}."));
        }

        var parse = parses.Find(candidate => candidate.Rank == _options.Rank)
            ?? throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"set '{_options.Set}' has no replica ranked {_options.Rank}."));

        var source = LandscapeSource.Resolve(_options.Set, _options.Landscape);
        var landscape = source.Schedule is null
            ? ScenarioLandscape.Free()
            : ScenarioLandscape.Bind(parse, source.Name, source.Schedule, source.AxisFile, source.Hash, source.ResponsePlan);
        var stepMs = _options.StepMs > 0 ? _options.StepMs : (int?)null;

        // 1. 基线：贪心策略 + 默认排班，这条副本的真实回放。
        _log(string.Create(CultureInfo.InvariantCulture, $"baseline set={_options.Set} rank={parse.Rank} axis={landscape.Name}"));
        var decisions = (IReadOnlyList<(long AtMs, uint GameId, int SoulVoice, int Repertoire)>)Array.Empty<(long, uint, int, int)>();
        var damage = (IReadOnlyList<DiagnosticDamageEvent>)Array.Empty<DiagnosticDamageEvent>();
        var statusTimeline = (IReadOnlyList<DiagnosticStatusEvent>)Array.Empty<DiagnosticStatusEvent>();
        var baseline = ScenarioRunner.Run(
            parse,
            _options.Set,
            landscape: landscape,
            stepMs: stepMs,
            inspect: host =>
            {
                decisions = host.DecisionLog;
                damage = host.World.DamageLog;
                statusTimeline = host.World.StatusTimeline;
            });
        if (!baseline.Completed)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"baseline replay of set '{_options.Set}' rank {parse.Rank} failed: {baseline.Error}"));
        }

        // 2. 保真门：模型吃基线的实际提交序列，对上世界的期望伤害。
        //
        // DoT 宿主数不能整场当常数：世界的状态时间轴记了每次施加减/刷新/移除的宿主与时刻，
        // 逐跳问一次"这一跳除了主目标还有谁挂着"，多目标那份伤害才落在正确的跳上。
        var observed = PriorityObservedTimeline.From(statusTimeline, parse.DurationMs);
        var procScript = ProcScriptDeriver.Derive(parse.Actions);
        var profile = PriorityModelProfile.Default(parse.DurationMs, landscape.DotPhaseMs, 1);
        var observedDamage = new PriorityObservedDamage(observed, profile);
        var steps = new PriorityModelStep[decisions.Count];
        for (var index = 0; index < decisions.Count; index++)
        {
            var decision = decisions[index];
            steps[index] = new PriorityModelStep(decision.AtMs, decision.GameId, decision.SoulVoice, decision.Repertoire);
        }

        var fidelityModel = new PriorityModel(profile)
        {
            // 额外宿主的快照按它自己那段窗口的起点复算：两处 DoT 是两次不同时刻的施加。
            ExtraDotHosts = (statusId, atMs) => Snapshots(observed, observedDamage, statusId, atMs),
            // 鹰眼 proc 与回放侧同一份脚本（`ScenarioRunner` 里也是这么派生给世界的）。
            ProcScript = procScript
        };
        var model = fidelityModel.Run(steps);
        var fidelity = PriorityFidelity.Compare(model, damage, baseline.PolicyWeightedPotency);
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"fidelity weighted model={fidelity.ModelTotal:0.#} world={fidelity.WorldTotal:0.#} "
            + $"relative={fidelity.RelativeError:+0.0000%;-0.0000%;0.0000%} pass={fidelity.Passed}"));

        // 2b. buff 窗口对账：模型自己记的窗口 vs 世界观测到的窗口，差在哪条状态一目了然。
        for (var index = 0; index < PriorityModelExperiment.BuffStatusIds.Length; index++)
        {
            var statusId = PriorityModelExperiment.BuffStatusIds[index];
            _log(DiagnoseWindow(statusId, fidelityModel, observed));
        }

        ReportDotHosts(observed);

        // 3. beam：以 GCD 为 epoch 前推，目标就是"整场期望伤害 + 期末 DoT 存量"。
        //
        // 求解侧没有观测时间轴，多目标 DoT 只能用"轴上有小怪格就按两个宿主"这个常数（偏乐观的一侧）。
        var epochMs = _options.EpochMs > 0 ? _options.EpochMs : ReferenceCadence.MedianGcd(parse.Actions) ?? 2_500;
        var planningProfile = PriorityModelProfile.Default(parse.DurationMs, landscape.DotPhaseMs, landscape.AddTarget ? 2 : 1);

        // epoch 用世界的时钟：基线那次真实提交里每一发 GCD 的时刻。固定网格会让整张计划
        // 与真实 GCD 错半拍，回放时按时间窗取计划就只能取到邻拍的决策。
        var gcdTimes = new List<long>(decisions.Count);
        for (var index = 0; index < decisions.Count; index++)
        {
            if (PriorityModelExperiment.GcdActionIds.Contains(decisions[index].GameId))
                gcdTimes.Add(decisions[index].AtMs);
        }

        var beam = new PriorityBeam(planningProfile, epochMs, _options.Beam, procScript: procScript, epochs: gcdTimes).Solve();
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"beam width={beam.Width} epochs={beam.Epochs} branches={beam.Branches} predicted={beam.PredictedTotal:0.#}"));

        // 4. 回放：求解结果以**状态表**的形态塞回真实世界（诊断口径，保留）。
        //
        // 世界能执行的对象是"看状态选动作"的策略：时刻表在回放里会被动画锁、排队与候选域裁剪往后挪，
        // 挪过一次就整表错位（按时刻回放时接受率只有千分之四）。状态表每个决策点重算桶，容差为零。
        var table = beam.Table;
        var planned = Replay(parse, landscape, stepMs, table);
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"state buckets={table.BucketCount} entries={table.EntryCount} gcd={planned.Outcome.Gcd.Accepted}/{planned.Outcome.Gcd.Waits} ogcd={planned.Outcome.Ogcd.Accepted}/{planned.Outcome.Ogcd.Waits}"));

        // 时刻表那份只当诊断：它量的是"计划本身有多好"，不是"状态表能不能执行"。
        ReplayTimed(parse, landscape, stepMs, beam.Decisions, epochMs);

        // 5. receding horizon：每个 GCD 用当帧真实状态重解，不查任何冻结的表。主判据看这一条。
        var planningTemplate = new PriorityModel(planningProfile) { ProcScript = procScript };
        var rollout = ReplayRollout(
            parse,
            landscape,
            stepMs,
            planningTemplate,
            new PriorityRolloutOptions(_options.Horizon, 1, 3, _options.RolloutLanes),
            epochMs);
        _log(string.Create(
            CultureInfo.InvariantCulture,
            $"rollout horizon={rollout.Horizon} beam={rollout.BeamWidth} decisions={rollout.GcdDecisions} candidates={rollout.CandidatesOffered} changed={rollout.ChangedFromGreedy} ogcdFallback={rollout.OgcdFallbacks} expected={rollout.Reading.ExpectedDamage:0.#}"));
        if (_options.RolloutLanes != PriorityRolloutLanes.Gcd)
        {
            // 车道分计与算力记账只打到控制台（`PriorityModelCommand.PrintRollout` 也打一遍），
            // 不进 md：报告要逐字节可复现，耗时是墙钟读数。
            _log(string.Create(
                CultureInfo.InvariantCulture,
                $"rollout-lanes lanes={rollout.Lanes} ogcdDecisions={rollout.OgcdDecisions} ogcdResolved={rollout.OgcdResolved} "
                + $"ogcdChanged={rollout.OgcdChangedFromGreedy} capacityReject={rollout.OgcdCapacityRejections} "
                + $"resolveMiss={rollout.OgcdResolveMisses} "
                + $"empty={rollout.OgcdEmptyCandidates} greedyDeclined={rollout.OgcdGreedyDeclined} "
                + $"singleSlot={rollout.OgcdSingleSlots} "
                + $"ledger={rollout.Ledger.Count} scored={rollout.Ledger.ScoredCount} "
                + $"unscored={rollout.Ledger.UnscoredCount} negatives={rollout.Ledger.Negatives}"));
        }

        PriorityRolloutOutcome? rolloutBeam = null;
        if (_options.RolloutBeam > 1 && GainPercent(rollout.Reading, baseline) < PriorityVerdict.GainBar)
        {
            rolloutBeam = ReplayRollout(
                parse,
                landscape,
                stepMs,
                planningTemplate,
                new PriorityRolloutOptions(_options.Horizon, _options.RolloutBeam, 3, _options.RolloutLanes),
                epochMs);
            _log(string.Create(
                CultureInfo.InvariantCulture,
                $"rollout-beam horizon={rolloutBeam.Horizon} beam={rolloutBeam.BeamWidth} decisions={rolloutBeam.GcdDecisions} candidates={rolloutBeam.CandidatesOffered} changed={rolloutBeam.ChangedFromGreedy} ogcdFallback={rolloutBeam.OgcdFallbacks} expected={rolloutBeam.Reading.ExpectedDamage:0.#}"));
        }

        var best = rolloutBeam is not null && GainPercent(rolloutBeam.Reading, baseline) > GainPercent(rollout.Reading, baseline)
            ? rolloutBeam
            : rollout;

        var expectedGain = best.Reading.ExpectedDamage - baseline.PolicyExpectedDamage;
        var expectedPercent = baseline.PolicyExpectedDamage > 0
            ? expectedGain / baseline.PolicyExpectedDamage
            : double.NaN;
        var dealtPercent = baseline.PolicyDamageDealt > 0
            ? (best.Reading.DamageDealt - baseline.PolicyDamageDealt) / (double)baseline.PolicyDamageDealt
            : double.NaN;
        var potencyPercent = baseline.PolicyPotency > 0
            ? (best.Reading.Potency - baseline.PolicyPotency) / baseline.PolicyPotency
            : double.NaN;
        var passed = expectedPercent >= PriorityVerdict.GainBar;
        var verdict = new PriorityVerdict(
            passed,
            expectedGain,
            expectedPercent,
            dealtPercent,
            potencyPercent,
            passed
                ? "receding-horizon replay clears the +1% bar"
                : "receding-horizon replay misses the +1% bar");

        return new PriorityModelReport(
            _options.Set,
            parse.Rank,
            parse.DurationMs,
            landscape.DotPhaseMs,
            landscape.Name,
            epochMs,
            _options.Beam,
            PriorityReplayReading.From(baseline),
            fidelity,
            beam,
            best.Reading,
            planned.Outcome,
            SourceDeltas(damage, best.Damage),
            rollout,
            rolloutBeam,
            verdict);
    }

    // 增益百分比：报告与命令行共用同一处算法，避免两边各算一次。
    private static double GainPercent(PriorityReplayReading reading, ScenarioReplicaReading baseline) =>
        baseline.PolicyExpectedDamage > 0
            ? (reading.ExpectedDamage - baseline.PolicyExpectedDamage) / baseline.PolicyExpectedDamage
            : double.NaN;

    // receding horizon 的回放：策略每个决策点用当帧真实状态重解；默认只重解 GCD，
    // `--rollout-lanes=Gcd+Ogcd` 时 oGCD 车道也重解并逐决策点记账。
    private PriorityRolloutOutcome ReplayRollout(
        FflogsReferenceSequence parse,
        ScenarioLandscape landscape,
        int? stepMs,
        PriorityModel template,
        PriorityRolloutOptions options,
        long epochMs)
    {
        PriorityRolloutPolicy? policy = null;
        var rolloutDamage = (IReadOnlyList<DiagnosticDamageEvent>)Array.Empty<DiagnosticDamageEvent>();
        var reading = ScenarioRunner.Run(
            parse,
            _options.Set,
            landscape: landscape,
            stepMs: stepMs,
            policyFactory: host => policy = new PriorityRolloutPolicy(template, options.Normalize(), host.Policy, epochMs),
            inspect: host => rolloutDamage = host.World.DamageLog);
        if (!reading.Completed)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"rollout replay of set '{_options.Set}' rank {parse.Rank} failed: {reading.Error}"));
        }

        var regret = new List<PriorityRegretRow>();
        if (policy is not null)
        {
            foreach (var pair in policy.RegretByAction)
            {
                if (pair.Value.Count == 0)
                    continue;
                var key = BardActionTable.TryGetBardActionKey(pair.Key, out var name)
                    ? name
                    : string.Create(CultureInfo.InvariantCulture, $"action:{pair.Key}");
                regret.Add(new PriorityRegretRow(pair.Key, key, pair.Value.Count, pair.Value.Regret / pair.Value.Count));
            }
        }

        regret.Sort(static (left, right) =>
        {
            var byRegret = right.MeanRegret.CompareTo(left.MeanRegret);
            return byRegret != 0 ? byRegret : left.ActionId.CompareTo(right.ActionId);
        });
        if (regret.Count > 5)
            regret.RemoveRange(5, regret.Count - 5);

        return new PriorityRolloutOutcome(
            options.Horizon,
            options.BeamWidth,
            PriorityReplayReading.From(reading),
            policy?.GcdDecisions ?? 0,
            policy?.CandidatesOffered ?? 0,
            policy?.ChangedFromGreedy ?? 0,
            policy?.OgcdFallbacks ?? 0,
            regret,
            rolloutDamage,
            policy?.OgcdDecisions ?? 0,
            policy?.OgcdResolved ?? 0,
            policy?.OgcdChangedFromGreedy ?? 0,
            policy?.OgcdCapacityRejections ?? 0,
            policy?.OgcdResolveMisses ?? 0,
            policy?.OgcdEmptyCandidates ?? 0,
            policy?.OgcdGreedyDeclined ?? 0,
            policy?.OgcdSingleSlotDecisions ?? 0,
            policy?.Ledger ?? new PriorityRegretLedger(),
            policy?.Cost ?? default,
            PriorityRolloutLanesText.Of(options.Lanes));
    }

    // 基线与计划逐来源的条数对比：按条数差绝对值降序，只留前 8 条（报告里够读，也不至于把版面撑爆）。
    private static IReadOnlyList<PrioritySourceDelta> SourceDeltas(
        IReadOnlyList<DiagnosticDamageEvent> baseline,
        IReadOnlyList<DiagnosticDamageEvent> planned)
    {
        var before = CountBySource(baseline);
        var after = CountBySource(planned);
        var sources = new SortedSet<string>(StringComparer.Ordinal);
        sources.UnionWith(before.Keys);
        sources.UnionWith(after.Keys);

        var deltas = new List<PrioritySourceDelta>(sources.Count);
        foreach (var source in sources)
            deltas.Add(new PrioritySourceDelta(source, before.GetValueOrDefault(source), after.GetValueOrDefault(source)));

        deltas.Sort(static (left, right) =>
        {
            var byDelta = Math.Abs(right.Delta).CompareTo(Math.Abs(left.Delta));
            return byDelta != 0 ? byDelta : string.CompareOrdinal(left.Source, right.Source);
        });
        return deltas.Count <= 8 ? deltas : deltas.GetRange(0, 8);
    }

    private static Dictionary<string, int> CountBySource(IReadOnlyList<DiagnosticDamageEvent> log)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < log.Count; index++)
        {
            var key = BardActionTable.TryGetBardActionKey(log[index].SourceId, out var name)
                ? name
                : string.Create(CultureInfo.InvariantCulture, $"status:{log[index].SourceId}");
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        return counts;
    }

    // 把状态表塞回真实世界跑一遍；策略只在本命令里构造，生产那条路不受影响。
    private ReplayResult Replay(
        FflogsReferenceSequence parse,
        ScenarioLandscape landscape,
        int? stepMs,
        PriorityStateTable table)
    {
        PriorityStatePolicy? policy = null;
        var planDamage = (IReadOnlyList<DiagnosticDamageEvent>)Array.Empty<DiagnosticDamageEvent>();
        var reading = ScenarioRunner.Run(
            parse,
            _options.Set,
            landscape: landscape,
            stepMs: stepMs,
            policyFactory: host => policy = new PriorityStatePolicy(table, host.Policy),
            inspect: host => planDamage = host.World.DamageLog);
        if (!reading.Completed)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"state-table replay of set '{_options.Set}' rank {parse.Rank} failed: {reading.Error}"));
        }

        var outcome = policy is null
            ? new PriorityStateOutcome(0, table.BucketCount, table.EntryCount, new PriorityStateLaneStats(), new PriorityStateLaneStats())
            : new PriorityStateOutcome(0, table.BucketCount, table.EntryCount, policy.Gcd, policy.Ogcd);
        return new ReplayResult(reading, outcome, planDamage);
    }

    // 时刻表那份回放（诊断用）：按时刻配对，看时刻错位本身吃掉多少。
    private void ReplayTimed(
        FflogsReferenceSequence parse,
        ScenarioLandscape landscape,
        int? stepMs,
        IReadOnlyList<PriorityBeamDecision> plan,
        long epochMs)
    {
        PriorityPlanPolicy? policy = null;
        var reading = ScenarioRunner.Run(
            parse,
            _options.Set,
            landscape: landscape,
            stepMs: stepMs,
            policyFactory: host => policy = new PriorityPlanPolicy(plan, epochMs, host.Policy));
        if (!reading.Completed)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"plan replay of set '{_options.Set}' rank {parse.Rank} failed: {reading.Error}"));
        }

        _log(policy is null
            ? $"timed-plan expected={reading.PolicyExpectedDamage:0.#}"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"timed-plan gcd={policy.Gcd.Accepted}/{policy.Gcd.Waits} ogcd={policy.Ogcd.Accepted}/{policy.Ogcd.Waits} expected={reading.PolicyExpectedDamage:0.#}"));
    }

    // DoT 宿主明细：每个宿主上挂了几段、覆盖多少毫秒，用来看第二份伤害到底从哪来。
    private void ReportDotHosts(PriorityObservedTimeline observed)
    {
        foreach (var statusId in (uint[])[1200, 1201])
        {
            var windows = observed.Windows(statusId);
            for (var index = 0; index < windows.Count; index++)
            {
                _log(string.Create(
                    CultureInfo.InvariantCulture,
                    $"dot {statusId}: {windows[index].StartMs}-{windows[index].EndMs} ({windows[index].CoveredMs}ms)"));
            }
        }
    }

    // 额外宿主在这一跳上的快照：按各段窗口的**起点**复算乘区（世界在施加那一刻锁快照）。
    private static IReadOnlyList<PriorityDamageSnapshot> Snapshots(
        PriorityObservedTimeline observed,
        PriorityObservedDamage damage,
        uint statusId,
        long atMs)
    {
        var windows = observed.ExtraWindows(statusId, atMs, TrainingWorld.MainTargetObjectId);
        if (windows.Count == 0)
            return [];

        var snapshots = new PriorityDamageSnapshot[windows.Count];
        for (var index = 0; index < windows.Count; index++)
            snapshots[index] = damage.At(windows[index].StartMs);
        return snapshots;
    }

    // 一次状态表回放的两个结果：世界读数 + 状态表接受度（外加那一把的伤害日志，用来做逐来源对比）。
    private sealed record ReplayResult(
        ScenarioReplicaReading Reading,
        PriorityStateOutcome Outcome,
        IReadOnlyList<DiagnosticDamageEvent> Damage);

    // 对账用的 buff 状态：增伤与发动率会改变每一发的期望，窗口差一点就会在保真门上显出系统偏差。
    private static readonly uint[] BuffStatusIds = [125, 128, 141, 2216, 2217, 2218, 2964, 3862, 3863, 2692, 49];

    // GCD 动作 id：基线的提交序列里按它挑出"世界时钟的 epoch"。
    private static readonly HashSet<uint> GcdActionIds = BuildGcdActionIds();

    private static HashSet<uint> BuildGcdActionIds()
    {
        var ids = new HashSet<uint>();
        foreach (var spec in BardActionTable.Actions)
        {
            if (spec.Kind == SimulatedActionKind.Gcd)
                ids.Add(spec.ActionId);
        }

        return ids;
    }

    // 模型窗口 vs 世界窗口：条数与覆盖毫秒都列出来，差在哪条状态不用猜。
    private static string DiagnoseWindow(uint statusId, PriorityModel model, PriorityObservedTimeline observed)
    {
        var windows = model.StatusWindows;
        var modelCount = 0;
        var modelCovered = 0L;
        for (var index = 0; index < windows.Count; index++)
        {
            if (windows[index].StatusId != statusId)
                continue;
            modelCount++;
            modelCovered += windows[index].CoveredMs;
        }

        var world = observed.Windows(statusId, TrainingWorld.PartyMemberObjectId);
        var worldCovered = 0L;
        for (var index = 0; index < world.Count; index++)
            worldCovered += world[index].CoveredMs;

        var detail = string.Empty;
        if (modelCovered != worldCovered)
        {
            var modelWindows = string.Join(
                ",",
                windows.Where(window => window.StatusId == statusId).Select(window => string.Create(CultureInfo.InvariantCulture, $"{window.StartMs}-{window.EndMs}")));
            var observedWindows = string.Join(
                ",",
                world.Select(window => string.Create(CultureInfo.InvariantCulture, $"{window.StartMs}-{window.EndMs}")));
            detail = string.Create(CultureInfo.InvariantCulture, $" modelWin=[{modelWindows}] worldWin=[{observedWindows}]");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"buff {statusId}: model={modelCount}/{modelCovered}ms world={world.Count}/{worldCovered}ms delta={modelCovered - worldCovered:+0;-0;0}ms{detail}");
    }
}
