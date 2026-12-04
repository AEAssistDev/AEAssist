using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze dot-ledger` 的装配：与 `eval` 同一套 <see cref="BardEpisodeRunner"/> / <see cref="BardPolicy"/> /
/// 同一个候选域，只把世界与决策点包成只读采样，然后把两件事摊开——① 整场逐跳账与世界结算的对拍；
/// ② 每个「伶牙俐齿可刷」的决策点上 Δ（逐跳换倍率）与生产 <c>BardExpectedGain.RefreshSlotGain</c>（标量折现）的并排。
/// <para>只读：内层仍是 <see cref="GreedyPolicy"/>，决策、候选域、强制续期一条都不动；账本跑完之后才读
/// <c>StatusTimeline</c> / <c>DamageLog</c>。</para>
/// </summary>
internal sealed class DotLedgerExperiment
{
    private const double MilliScale = BardRewardModel.MilliScale;

    private static readonly string[] Notes =
    [
        "read-only: the inner policy is GreedyPolicy with the same PlanConstraintSet/BardConstraintProfile the production resolver builds.",
        "grid: every tick sits on the world's global 3 s grid (NextDotTickAt), never 'apply + 3 s'; phase comes from EpisodeScenario.DotTickPhaseMs.",
        "one booking per tick: a refresh replaces the projection - the old instance books only ticks strictly before the refresh instant, the new instance only ticks strictly after its land.",
        "a tick that lands exactly on a refresh instant is dropped by the world (the queued DotTick carries the old InstanceId and finds no instance), so neither projection books it.",
        "multipliers: an instance locks its multiplier at land time through BardMechanics.PlanStatusBonus.At - the same yardstick the world's RuntimeFor uses (self buffs x party window phase x potion).",
        "balance: ledger weighted = sum(potency x model multiplier); world weighted = sum(potency x snapshot multiplier sampled from the world); residual = ledger - world, split into multiplier gap / ledger-only / world-only.",
        "residual attribution: ledgerOnly ticks that the timeline makes untargetable/invulnerable/player-dead are summed into skipW - they are projected but never settled, so residualNet = residual - skipW is the part left for the multiplier yardstick (gap) and quantization.",
        "delta: V_refresh vs V_wait over the horizon, each tick priced at its own instance multiplier; delta_rated = delta_raw x the snapshot expectation, the same factor RefreshSlotGain multiplies by.",
        "production: RefreshSlotGain still carries elapsedFraction = (DotFullTicks - remainingTicks) / DotFullTicks on term (1) - that scalar is what the per-tick ledger replaces.",
    ];

    private readonly DotLedgerOptions _options;
    private readonly Action<string> _log;

    /// <summary>用一份已解析的选项跑全部场景。</summary>
    internal DotLedgerExperiment(DotLedgerOptions options, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _log = log;
    }

    /// <summary>跑完所有场景，返回一份完整的只读报告。</summary>
    internal DotLedgerReport Run()
    {
        var scenarios = new DotLedgerScenarioReport[_options.Scenarios.Count];
        for (var index = 0; index < scenarios.Length; index++)
            scenarios[index] = RunScenario(_options.Scenarios[index]);

        return new DotLedgerReport
        {
            Command = "analyze dot-ledger",
            AllowResearch = _options.AllowResearch,
            HorizonMs = _options.HorizonMs,
            Scenarios = scenarios,
            Notes = Notes,
        };
    }

    private DotLedgerScenarioReport RunScenario(string name)
    {
        var episode = new EpisodeOptions(DurationMs: 150_000, CountdownMs: DotRefreshScenarios.CountdownMsFor(name));
        var scenario = DotRefreshScenarios.Resolve(name, episode.BurstStartGcd);
        var partyWindowStartMs = DotRefreshScenarios.PartyWindowStartMsOf(scenario, episode);
        var schedule = scenario.Schedule ?? episode.Schedule ?? FightSchedule.Free;

        // 与 BardResolver 的兜底同一条构造：同一份约束集、同一个约束档。
        var constraints = new PlanConstraintSet();
        BardPolicy? policy = null;
        var recorder = new DotRefreshRecorder(
            new GreedyPolicy(constraints, BardConstraintProfile.Default),
            partyWindowStartMs,
            () => policy?.HasPotionBuff ?? false);

        policy = BardPolicy.Create(episode.ToPolicyOptions() with
        {
            Policy = recorder,
            Constraints = constraints,
            ConstraintProfile = BardConstraintProfile.Default,
            PartyWindowStartMs = partyWindowStartMs,
        });

        // 走工厂构造拿不到 runner 内部的 `_policy`，所以时间轴在这里自己喂（与 Run 里那一行同源）。
        policy.Timeline = BardEpisodeRunner.ToTimeline(schedule);

        var bypassPoints = new List<DotRefreshPoint>();
        var inner = new PolicyRotationHost(
            policy,
            BardAiRotationEntry.CreateOpenerPlans(includePotion: !policy.SuppressPotion),
            episode.OpenerPlanKey);
        using var probe = new DotRefreshProbeHost(inner, policy, recorder, bypassPoints, partyWindowStartMs);

        // 世界在 runner 构造里建好（TrainingWorld.Create → Reset），所以这里拿到的一定是这一场那一份。
        SimulatedCombatWorld? capturedWorld = null;
        var runner = new BardEpisodeRunner(
            world =>
            {
                capturedWorld = world;
                return probe;
            },
            episode.PullReady,
            gcdDurationMs: null,
            control: policy.Control);

        if (capturedWorld is not { } world)
            throw new InvalidOperationException("the runner factory did not hand out the combat world.");

        // 状态时间轴默认关着：开在这里（Reset 之后、Run 之前），整场的挂/刷/掉都记下来。
        world.EnableStatusTimeline();
        var sampler = new DotLedgerSampler(world, BardStatusIds.CausticBite, BardStatusIds.Stormbite);
        runner.BeforeSettlement = atMs => sampler.Sample(atMs);

        runner.Run(episode, scenario);

        var fightEndMs = Math.Min(world.MonotonicTimeMs, scenario.DurationMs ?? episode.DurationMs);
        sampler.Close(fightEndMs);

        var ordered = recorder.Points.Concat(bypassPoints).OrderBy(point => point.NowMs).ToArray();
        var beats = BuildBeats(name, ordered, scenario.DotTickPhaseMs);
        var balance = BuildBalance(
            world, sampler, ordered, schedule, partyWindowStartMs, fightEndMs, scenario.DotTickPhaseMs, episode.StepMs);

        _log(
            $"  {name}: fightEnd={fightEndMs}ms beats={beats.Length} dotTicks={balance.LogDotTicks} "
            + $"ledgerTicks={balance.Lines.Sum(line => line.LedgerTicks)} duplicated={balance.DuplicateTicks} "
            + $"maxBookings={balance.MaxBookings}");

        return new DotLedgerScenarioReport
        {
            Name = name,
            DurationMs = fightEndMs,
            TickMs = BardJobFacts.DotTickMs,
            TickPhaseMs = scenario.DotTickPhaseMs,
            PartyWindowStartMs = partyWindowStartMs,
            HasSchedule = scenario.Schedule is not null,
            SampledSteps = sampler.Steps,
            Balance = balance,
            Beats = beats,
        };
    }

    // ── ② 逐拍对照 ───────────────────────────────────────────────

    private DotLedgerBeat[] BuildBeats(string name, DotRefreshPoint[] points, long phaseMs)
    {
        var beats = new List<DotLedgerBeat>(points.Length);
        foreach (var point in points)
        {
            var row = DotRefreshLedger.Build(name, in point);
            // 「可刷」= 至少一条 DoT 在场；两条都不在的拍 Δ 只是「新铺」的价值，不属于这张账。
            if (!row.Caustic.Present && !row.Storm.Present)
                continue;

            beats.Add(BuildBeat(name, point, row, phaseMs));
        }

        return [.. beats];
    }

    private DotLedgerBeat BuildBeat(string name, in DotRefreshPoint point, DotRefreshRow row, long phaseMs)
    {
        var state = point.State;
        var nowMs = point.NowMs;
        var profile = BardPartyWindow.ProfileFor(point.PartyWindowStartMs);
        var bonusNow = BardMechanics.PlanStatusBonus.At(in state, nowMs, profile, point.HasPotionBuff);
        var multiplierNow = bonusNow.DamageMultiplierMilli / MilliScale;
        var expected = DotLedgerProjection.ExpectedFactorOf(in bonusNow);
        var horizonEndMs = nowMs + _options.HorizonMs;
        // 药水只钉在「落地那一刻」：这一拍刷，落地就是此刻；等到期再刷，落地在 45 秒后（那里药水按不在算）。
        var potionUntilMs = point.HasPotionBuff ? nowMs + 1 : long.MinValue;

        var caustic = BuildDelta(
            in state, nowMs, horizonEndMs, phaseMs, row.Caustic, BardStatusIds.CausticBite,
            BardJobFacts.CausticTickPotency, profile, potionUntilMs, expected, multiplierNow);
        var storm = BuildDelta(
            in state, nowMs, horizonEndMs, phaseMs, row.Storm, BardStatusIds.Stormbite,
            BardJobFacts.StormTickPotency, profile, potionUntilMs, expected, multiplierNow);

        var deltaRaw = caustic.DeltaRaw + storm.DeltaRaw;
        var deltaRated = caustic.DeltaRated + storm.DeltaRated;
        var productionGain = caustic.ProductionGain + storm.ProductionGain;
        var jawsGain = row.JawsCandidateGain;
        var marginal = row.CodeMarginal;
        var ijResidual = double.IsNaN(jawsGain) ? double.NaN : jawsGain - productionGain - row.JawsOwnPotency;
        var marginAfterSwap = double.IsNaN(marginal) || double.IsNaN(productionGain)
            ? double.NaN
            : marginal - productionGain + deltaRated;

        return new DotLedgerBeat
        {
            Scenario = name,
            NowMs = nowMs,
            Gate = point.Gate,
            Pick = PickName(in point),
            JawsInDomain = row.JawsInDomain,
            InPartyWindow = profile.IsInSupportWindow(nowMs),
            InBurst = state.InBurstWindow,
            MultiplierNow = multiplierNow,
            ExpectedFactor = expected,
            Caustic = caustic,
            Storm = storm,
            DeltaRaw = deltaRaw,
            DeltaRated = deltaRated,
            ProductionGain = productionGain,
            JawsCandidateGain = jawsGain,
            FillerGain = row.FillerGain,
            CodeMarginal = marginal,
            IjResidual = ijResidual,
            MarginAfterSwap = marginAfterSwap,
            WouldFlip = !double.IsNaN(marginAfterSwap) && marginal < 0 && marginAfterSwap >= 0,
        };
    }

    private static DotLedgerDotDelta BuildDelta(
        in PlannerState state,
        long nowMs,
        long horizonEndMs,
        long phaseMs,
        in DotRefreshDotLine line,
        uint statusId,
        float tickPotency,
        PlanPartyProfile profile,
        long potionUntilMs,
        float expected,
        double multiplierNow)
    {
        var priced = line.Present && line.Known;
        var multiplierMilli = priced
            ? (int)Math.Round(line.OldMultiplier * MilliScale, MidpointRounding.AwayFromZero)
            : 0;
        var slot = new DotLedgerSlot(statusId, tickPotency, priced, line.ExpiresAtMs, multiplierMilli);

        var instances = new List<DotLedgerInstance>(4);
        var ticks = new List<DotLedgerTick>(BardJobFacts.DotFullTicks * 3);

        DotLedgerProjection.Project(
            in state, nowMs, horizonEndMs, phaseMs, in slot, DotLedgerPolicy.RefreshNowThenAtExpiry,
            profile, potionUntilMs, instances, ticks, out _, out _);
        var refreshTicks = ticks.Count;
        var vRefresh = priced ? DotLedgerProjection.Sum(ticks) : double.NaN;
        var multiplierRefresh = priced ? InstanceMultiplier(instances, nowMs) : double.NaN;

        DotLedgerProjection.Project(
            in state, nowMs, horizonEndMs, phaseMs, in slot, DotLedgerPolicy.WaitForExpiry,
            profile, potionUntilMs, instances, ticks, out _, out _);
        var waitTicks = ticks.Count;
        var vWait = priced ? DotLedgerProjection.Sum(ticks) : double.NaN;
        var multiplierWait = priced && slot.Present ? InstanceMultiplier(instances, line.ExpiresAtMs) : double.NaN;

        var deltaRaw = vRefresh - vWait;
        return new DotLedgerDotDelta
        {
            Status = statusId == BardStatusIds.CausticBite ? "caustic" : "storm",
            StatusId = statusId,
            Present = line.Present,
            RefreshTicks = refreshTicks,
            WaitTicks = waitTicks,
            VRefresh = vRefresh,
            VWait = vWait,
            DeltaRaw = deltaRaw,
            DeltaRated = double.IsNaN(deltaRaw) ? double.NaN : deltaRaw * expected,
            MultiplierRefresh = multiplierRefresh,
            MultiplierWait = multiplierWait,
            MultiplierNow = multiplierNow,
            ProductionGain = line.CodeRefreshGain,
        };
    }

    // ── ① 整场账平 ───────────────────────────────────────────────

    private static DotLedgerBalance BuildBalance(
        SimulatedCombatWorld world,
        DotLedgerSampler sampler,
        DotRefreshPoint[] points,
        FightSchedule schedule,
        long partyWindowStartMs,
        long fightEndMs,
        long phaseMs,
        int stepMs)
    {
        var profile = BardPartyWindow.ProfileFor(partyWindowStartMs);
        var lines = new List<DotLedgerBalanceLine>(2);
        var logWeighted = 0d;
        var logTicks = 0;
        var duplicateTicks = 0;
        var maxBookings = 1;

        uint[] statusIds = [BardStatusIds.CausticBite, BardStatusIds.Stormbite];
        foreach (var statusId in statusIds)
        {
            if (!BardRewardModel.TryGetDotPotency(statusId, out var tickPotency))
                continue;

            var label = statusId == BardStatusIds.CausticBite ? "caustic" : "storm";
            var worldInstances = BuildWorldInstances(
                world.StatusTimeline, sampler, statusId, tickPotency, stepMs, out var sampled, out var unsampled);
            var modelInstances = BuildModelInstances(worldInstances, points, sampler, in profile, out var mismatched);

            var modelTicks = new List<DotLedgerTick>(64);
            DotLedgerProjection.ToTicks(
                modelInstances, 0, fightEndMs, phaseMs, modelTicks, out var overflowTicks, out var beyondFightEndTicks);
            var geometryTicks = new List<DotLedgerTick>(64);
            DotLedgerProjection.ToTicks(worldInstances, 0, fightEndMs, phaseMs, geometryTicks, out _, out _);

            var worldMultiplierByTime = new Dictionary<long, int>(geometryTicks.Count);
            var landAtByTime = new Dictionary<long, long>(geometryTicks.Count);
            foreach (var tick in geometryTicks)
            {
                worldMultiplierByTime[tick.AtMs] = tick.MultiplierMilli;
                landAtByTime[tick.AtMs] = tick.LandedAtMs;
            }

            // 世界的加权总和是拿原始 double 累出来的，这里也用原始 double，残差才只剩「模型把倍率量化到千分比」。
            var exactByLandMs = new Dictionary<long, double>(worldInstances.Count);
            foreach (var instance in worldInstances)
                if (sampler.TryGetSnapshotMultiplier(statusId, instance.LandedAtMs, stepMs, out _, out var exact))
                    exactByLandMs[instance.LandedAtMs] = exact;

            var damageByTime = new Dictionary<long, DiagnosticDamageEvent>(64);
            var worldPotency = 0d;
            var worldWeighted = 0d;
            var worldTicks = 0;
            var unweighted = 0;
            foreach (var damage in world.DamageLog)
            {
                if (!damage.IsDot || damage.SourceId != statusId)
                    continue;
                worldTicks++;
                logTicks++;
                damageByTime[damage.AtMs] = damage;
                worldPotency += damage.Potency;
                if (landAtByTime.TryGetValue(damage.AtMs, out var landAtMs)
                    && exactByLandMs.TryGetValue(landAtMs, out var exact))
                {
                    worldWeighted += damage.Potency * exact;
                }
                else if (worldMultiplierByTime.TryGetValue(damage.AtMs, out var worldMilli))
                {
                    worldWeighted += damage.Potency * (worldMilli / MilliScale);
                }
                else
                {
                    unweighted++;
                }
            }

            logWeighted += worldWeighted;

            var bookings = new Dictionary<long, int>(modelTicks.Count);
            var ledgerWeighted = 0d;
            var ledgerPotency = 0d;
            var matched = 0;
            var ledgerOnly = 0;
            var windowSkipped = 0;
            var windowSkippedWeight = 0d;
            var multiplierGap = 0d;
            for (var index = 0; index < modelTicks.Count; index++)
            {
                var tick = modelTicks[index];
                ledgerWeighted += tick.Weighted;
                ledgerPotency += tick.TickPotency;
                bookings[tick.AtMs] = bookings.TryGetValue(tick.AtMs, out var bookingsAtTick) ? bookingsAtTick + 1 : 1;

                if (!damageByTime.ContainsKey(tick.AtMs))
                {
                    ledgerOnly++;
                    if (schedule.WindowAt(tick.AtMs) != FightWindow.None)
                    {
                        windowSkipped++;
                        windowSkippedWeight += tick.Weighted;
                    }

                    continue;
                }

                matched++;
                if (worldMultiplierByTime.TryGetValue(tick.AtMs, out var worldMilli))
                    multiplierGap += (tick.MultiplierMilli - worldMilli) / MilliScale * tick.TickPotency;
            }

            var worldOnly = 0;
            foreach (var damage in damageByTime.Values)
                if (!bookings.ContainsKey(damage.AtMs))
                    worldOnly++;

            var duplicates = 0;
            var localMax = 1;
            foreach (var count in bookings.Values)
            {
                if (count > 1)
                    duplicates++;
                localMax = Math.Max(localMax, count);
            }

            // 反证：拿掉「刷新接管旧实例」这一条，同一批跳就会被新旧两条实例各记一次。
            // 这道检查若在这里报 0，才说明上面的 maxBookings=1 不是白给的。
            var uncut = new List<DotLedgerInstance>(modelInstances.Count);
            foreach (var instance in modelInstances)
                uncut.Add(instance with { CutMs = long.MaxValue });
            var uncutTicks = new List<DotLedgerTick>(modelTicks.Count * 2);
            DotLedgerProjection.ToTicks(uncut, 0, fightEndMs, phaseMs, uncutTicks, out _, out _);
            var uncutBookings = new Dictionary<long, int>(uncutTicks.Count);
            foreach (var tick in uncutTicks)
                uncutBookings[tick.AtMs] = uncutBookings.TryGetValue(tick.AtMs, out var seen) ? seen + 1 : 1;
            var noCutDuplicates = 0;
            foreach (var count in uncutBookings.Values)
                if (count > 1)
                    noCutDuplicates++;

            duplicateTicks += duplicates;
            maxBookings = Math.Max(maxBookings, localMax);

            lines.Add(new DotLedgerBalanceLine
            {
                Status = label,
                StatusId = statusId,
                Instances = worldInstances.Count,
                LedgerTicks = modelTicks.Count,
                WorldTicks = worldTicks,
                MatchedTicks = matched,
                LedgerOnlyTicks = ledgerOnly,
                WorldOnlyTicks = worldOnly,
                WindowSkippedTicks = windowSkipped,
                WindowSkippedWeight = windowSkippedWeight,
                BeyondFightEndTicks = beyondFightEndTicks,
                OverflowTicks = overflowTicks,
                LedgerWeighted = ledgerWeighted,
                WorldWeighted = worldWeighted,
                Residual = ledgerWeighted - worldWeighted,
                MultiplierGap = multiplierGap,
                DuplicateTicks = duplicates,
                MaxBookings = localMax,
                NoCutDuplicateTicks = noCutDuplicates,
                MultiplierMismatchInstances = mismatched,
                UnsampledInstances = unsampled,
                SampledInstances = sampled,
                WorldPotency = worldPotency,
                LedgerPotency = ledgerPotency,
                UnweightedWorldTicks = unweighted,
            });
        }

        return new DotLedgerBalance
        {
            Lines = lines,
            WorldWeightedDotPotency = world.WeightedDotPotency,
            LogWeightedDotPotency = logWeighted,
            LogDotTicks = logTicks,
            DuplicateTicks = duplicateTicks,
            MaxBookings = maxBookings,
            FightEndMs = fightEndMs,
        };
    }

    // 世界侧的实例几何：挂上/刷新落地一条，移除收一条（自然到期那一拍仍归它，早退的按独占处理）。
    private static List<DotLedgerInstance> BuildWorldInstances(
        IReadOnlyList<DiagnosticStatusEvent> timeline,
        DotLedgerSampler sampler,
        uint statusId,
        float tickPotency,
        int stepMs,
        out int sampled,
        out int unsampled)
    {
        var instances = new List<DotLedgerInstance>(8);
        sampled = 0;
        unsampled = 0;
        var open = false;
        var landAtMs = 0L;
        var expiresAtMs = 0L;

        for (var index = 0; index < timeline.Count; index++)
        {
            var entry = timeline[index];
            if (entry.StatusId != statusId)
                continue;

            switch (entry.Change)
            {
                case DiagnosticStatusChange.Applied:
                case DiagnosticStatusChange.Refreshed:
                    if (open)
                        instances.Add(MakeInstance(
                            statusId, landAtMs, expiresAtMs, entry.AtMs, tickPotency, sampler, stepMs, ref sampled, ref unsampled));
                    open = true;
                    landAtMs = entry.AtMs;
                    expiresAtMs = entry.AtMs + BardJobFacts.DotDurationMs;
                    break;

                case DiagnosticStatusChange.Removed:
                    if (!open)
                        break;
                    // 自然到期（移除时刻 == 自己算出来的到期时刻）时那一拍仍然结算，所以上界保持闭；
                    // 提前移除（目标消失/死亡）时那一拍已经不归它。
                    var natural = entry.AtMs == expiresAtMs;
                    instances.Add(MakeInstance(
                        statusId, landAtMs, expiresAtMs, natural ? long.MaxValue : entry.AtMs,
                        tickPotency, sampler, stepMs, ref sampled, ref unsampled));
                    open = false;
                    break;
            }
        }

        if (open)
            instances.Add(MakeInstance(
                statusId, landAtMs, expiresAtMs, long.MaxValue, tickPotency, sampler, stepMs, ref sampled, ref unsampled));

        return instances;
    }

    private static DotLedgerInstance MakeInstance(
        uint statusId,
        long landAtMs,
        long expiresAtMs,
        long cutMs,
        float tickPotency,
        DotLedgerSampler sampler,
        int stepMs,
        ref int sampled,
        ref int unsampled)
    {
        if (sampler.TryGetSnapshotMultiplier(statusId, landAtMs, stepMs, out var multiplierMilli, out _))
            sampled++;
        else
            unsampled++;

        return new DotLedgerInstance(statusId, landAtMs, expiresAtMs, cutMs, multiplierMilli, tickPotency);
    }

    // 模型侧的同一几何：倍率换成「落地那一刻的状态 × 落地时刻」算出来的值。
    private static List<DotLedgerInstance> BuildModelInstances(
        IReadOnlyList<DotLedgerInstance> worldInstances,
        IReadOnlyList<DotRefreshPoint> points,
        DotLedgerSampler sampler,
        in PlanPartyProfile profile,
        out int mismatched)
    {
        var instances = new List<DotLedgerInstance>(worldInstances.Count);
        mismatched = 0;
        foreach (var instance in worldInstances)
        {
            var multiplierMilli = ModelMultiplierAt(points, sampler, in profile, instance.LandedAtMs, instance.MultiplierMilli);
            if (instance.MultiplierMilli != 0 && multiplierMilli != instance.MultiplierMilli)
                mismatched++;

            instances.Add(instance with { MultiplierMilli = multiplierMilli });
        }

        return instances;
    }

    // 取「最后一个不晚于落地时刻」的决策点状态：`ProductAt` 只看到期时刻、不看施加时刻，
    // 用更晚的状态会把落地之后才挂上的增益也算进来。
    private static int ModelMultiplierAt(
        IReadOnlyList<DotRefreshPoint> points,
        DotLedgerSampler sampler,
        in PlanPartyProfile profile,
        long landAtMs,
        int fallbackMilli)
    {
        if (points.Count == 0)
            return fallbackMilli;

        var index = 0;
        for (var probe = 0; probe < points.Count; probe++)
        {
            if (points[probe].NowMs > landAtMs)
                break;
            index = probe;
        }

        var state = points[index].State;
        var potion = sampler.PotionHeldAt(landAtMs);
        return BardMechanics.PlanStatusBonus.At(in state, landAtMs, profile, potion).DamageMultiplierMilli;
    }

    private static double InstanceMultiplier(IReadOnlyList<DotLedgerInstance> instances, long landAtMs)
    {
        for (var index = 0; index < instances.Count; index++)
        {
            var instance = instances[index];
            if (instance.LandedAtMs == landAtMs)
                return instance.MultiplierMilli / MilliScale;
        }

        return double.NaN;
    }

    private static string PickName(in DotRefreshPoint point)
    {
        if (point.Pick is not { } pick)
            return "none";

        var key = BardActions.Of(pick).Key.Value;
        return key.Length > 0 ? key : pick.ToString();
    }
}
