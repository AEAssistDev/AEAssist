using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.Simulation;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 场景闭环单副本：口径与贪心基线逐项一致（同 median GCD、同 ProcScript/Seed、同步长与同帧两次求值、
/// 参考侧同参数重放），只把策略侧宿主换成 <see cref="RoutineHost"/>。
///
/// <para>
/// 世界铺法由 <see cref="ScenarioLandscape"/> 决定：不传 = `FightSchedule.Free` 的单目标木桩（旧口径，
/// 行为不变）；传了 = 同一份轴、同一份多目标落点、同一份 DoT 相位同时给两侧。R 的差分因此只来自
/// "决策怎么来"，不来自世界或口径。
/// </para>
/// </summary>
public static class ScenarioRunner
{
    /// <summary>对一条 parse 跑场景闭环并与参考重放对比；异常转为 Error，不抛出。</summary>
    /// <param name="landscape">
    /// 重放用的尺子（轴 + 多目标落点 + DoT 全局相位）；null = 旧口径
    /// （<see cref="ScenarioLandscape.Free"/>：全程可打、单目标、相位 0），行为与引入这一层之前逐位相同。
    /// 学生侧与参考侧共用同一份——两侧若各用一份，R 的分子与分母就不是同一个世界。
    /// </param>
    /// <param name="windowMs">
    /// 前缀口径的窗口（毫秒）：两侧都只累计 <c>[0, windowMs)</c> 的伤害，
    /// <c>R_window = 策略前缀威力 / 参考前缀威力</c>；null = 整场口径（行为与引入前缀之前相同）。
    ///
    /// <para>
    /// 它**只作用于统计侧**：重放仍然按副本原长跑完。截断重放会让「战斗快结束」的判据提前成立
    /// （收尾窗的豁免、`Completed` 的判据都挂在推进长度上），量到的差值就成了截断的产物。
    /// 窗口 ≥ 副本时长时退化成整场，且与整场走同一条求和路径——`WindowRatio` 与 `Ratio` 逐位相等。
    /// </para>
    /// </param>
    /// <param name="advanceLimitMs">
    /// **搜索专用**：世界只推进到这一刻就停（null = 跑完整场）。它不改变 <c>duration</c>，
    /// 所以所有「距结束还有多久」的判据仍按副本原长算——这是它能与整场重放逐位对齐的前提，
    /// 调用方必须自己证明前缀读数一致（<see cref="ApexSpikeExperiment"/> 每次都先做这条对照）。
    /// 除 <see cref="ScenarioReplicaReading.PolicyPotency"/> 与前缀威力之外的读数
    /// （DoT 覆盖率、窗内计数、`Completed`）只描述被推进的那一段，不能与整场读数混用。
    /// </param>
    /// <param name="includeReference">
    /// false = 不跑参考侧重放。只给「同一条 parse 上已经量过参考侧、现在只关心策略侧前缀」的
    /// 搜索重放用：省掉一半时间，代价是 <c>ReferencePotency = 0</c>、`Ratio`/`WindowRatio` 为 NaN。
    /// </param>
    /// <param name="plan">
    /// 本场排班表；null = 生产默认。配对评估靠它在同一进程里跑两套排班而不改静态属性
    /// （静态属性一改，同一进程里的另一侧也跟着变，Δ 里就会混进"两边都换了"）。
    /// </param>
    /// <param name="parameters">本场两个排班容差；null = 生产默认。</param>
    /// <param name="policyFactory">
    /// 用宿主自己的策略构造一个装饰器（拿到 <see cref="RoutineHost.Policy"/> 与排班器）。
    /// 非 null 时优先于 <paramref name="policy"/>：装饰器要包住宿主那份贪心才能保住它的约束集，
    /// 在宿主之外 new 一个 <c>GreedyPolicy</c> 会丢掉 `PlanConstraintSet`。
    /// </param>
    /// <param name="stepMs">
    /// 世界推进步长（毫秒）；null = <see cref="ScenarioConstants.StepMs"/>（生产口径，逐位不变）。
    ///
    /// <para>
    /// 它存在是为了**量离散化误差**：同一条 parse、同一装配、只改步长，ΔR 就是"时间量化"这一项
    /// 的贡献。世界内部的 DoT 跳伤与状态到期都按精确时刻结算（<c>SimulatedCombatWorld.Time.cs</c>），
    /// 所以步长只影响"决策能多晚看到一件事"——即提交时刻的粒度。
    /// </para>
    /// <para>
    /// **不是**"调快用的开关"：默认值就是生产口径，任何读数都必须报出用了哪个步长。
    /// </para>
    /// </param>
    public static ScenarioReplicaReading Run(
        FflogsReferenceSequence parse,
        string set,
        IPolicyProvider? policy = null,
        Action<RoutineHost>? inspect = null,
        ScenarioLandscape? landscape = null,
        BardConstraintProfile? constraintProfile = null,
        BardDecisionAudit? audit = null,
        long? windowMs = null,
        long? advanceLimitMs = null,
        bool includeReference = true,
        SchedulePlan? plan = null,
        BardPolicyParameters? parameters = null,
        Func<RoutineHost, IPolicyProvider>? policyFactory = null,
        int? stepMs = null,
        SimulatedPartySpec? party = null)
    {
        ArgumentNullException.ThrowIfNull(parse);
        // 0 与负数不是"关掉前缀"，是写错了参数：静默退化成整场会让读数看着完全正常。
        if (windowMs is <= 0)
            throw new ArgumentOutOfRangeException(nameof(windowMs), windowMs, "window must be a positive number of milliseconds.");
        if (advanceLimitMs is <= 0)
            throw new ArgumentOutOfRangeException(nameof(advanceLimitMs), advanceLimitMs, "advance limit must be a positive number of milliseconds.");
        if (stepMs is <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepMs), stepMs, "step must be a positive number of milliseconds.");
        var step = stepMs ?? ScenarioConstants.StepMs;
        var scale = landscape ?? ScenarioLandscape.Free();
        // 参考侧与学生侧共用一个步长：两侧步长不同的话 R 的分子与分母就不是同一把尺子。
        var referenceStamp = ScenarioTiming.Stamp();
        var reference = includeReference
            ? ReferenceReading(parse, scale, windowMs, step)
            : EmptyReference;
        ScenarioTiming.Since("1.reference-replay", referenceStamp);
        try
        {
            var setupStamp = ScenarioTiming.Stamp();
            var gcd = ReferenceCadence.MedianGcd(parse.Actions);
            var duration = parse.DurationMs;
            var world = TrainingWorld.Create(
                pullReady: true,
                gcdDurationMs: gcd,
                secondTarget: scale.SecondTarget,
                addTarget: scale.AddTarget,
                addSlots: scale.AddActors.Count,
                party: party);
            world.SetSchedule(scale.Schedule);
            world.EnableStatusTimeline();
            world.SetDotTickPhase(scale.DotPhaseMs);
            world.DeclareProcScript(ProcScriptDeriver.Derive(parse.Actions));
            world.DeclareProcSeed(ScenarioConstants.ProcSeed);
            // 排班来源与生产同一条 store 判据：应对轴命中用翻出来的那一份，否则出厂默认。
            // 显式传入的 `plan` 优先（求解器逐候选换排班时走这条），不受轴旁的应对轴影响。
            var configured = scale.ResponsePlan;
            var host = new RoutineHost(
                world, constraintProfile, audit,
                plan ?? (configured.Applied ? configured.Plan : null),
                parameters ?? (configured.Applied ? configured.Parameters : null));
            if (policy is not null)
                host.Policy = policy;
            // 装饰器在宿主就位之后才构造（它要包住宿主自己那份策略），且优先于直接注入的策略：
            // 两者都给时装饰器赢，因为它表达的是"在策略外面加一层"，不是"换一个策略"。
            if (policyFactory is not null)
                host.Policy = policyFactory(host);
            // **策略侧的轴**：世界拿到的是同一份轴（`world.SetSchedule`），但它只用来拦动作；
            // 策略那一侧的「接下来会发生什么」必须走这里，否则 `BardTimelineProjection` 在
            // `!HasFacts` 处早退、事件表恒空、爆发窗退回周期退化路径。
            //
            // 转换走 `BardEpisodeRunner.ToTimeline`——`eval kpi` 那条已接轴跑道的同一条路径，
            // 不在这里另写一份：两份转换迟早会在「空轴怎么读」「fightEnd 取哪个」上分叉，
            // 而分叉的两侧各自都有合理读数。free 尺子（`FightSchedule.Free`：无窗口、无总长）
            // 落到它的 Empty 分支，行为与没接线时逐位相同。
            host.Timeline = BardEpisodeRunner.ToTimeline(scale.Schedule);
            var monitor = new SubmissionViolationMonitor(world);
            var idle = new CdIdleFrameCounter(world);
            var pump = new WorldFramePump(world, host);
            ScenarioTiming.Since("2.world-setup", setupStamp);
            // 搜索重放只推进到 advanceLimitMs；duration 仍是副本原长，所以「距结束」类判据不受影响。
            var advance = advanceLimitMs is { } limit ? Math.Min((int)duration, (int)limit) : (int)duration;
            var pumpStamp = ScenarioTiming.Stamp();
            if (ScenarioTiming.Enabled)
                PumpTiming.Reset();
            var finished = pump.RunEventDriven(advance,
                step,
                onFrame: _ => monitor.Observe(),
                onStep: delta => idle.Observe(delta));
            ScenarioTiming.Since("3.student-pump", pumpStamp);
            if (ScenarioTiming.Enabled)
            {
                // 三段的分界线只有 `WorldFramePump` 划得准：世界推进 / 帧采样装状态 / 调度器执行 / 逐帧回调。
                ScenarioTiming.Add("3a.world-advance", PumpTiming.AdvanceTicks);
                ScenarioTiming.Add("3b.frame-sample", PumpTiming.SampleTicks);
                ScenarioTiming.Add("3c.scheduler-exec", PumpTiming.SchedulerTicks);
                ScenarioTiming.Add("3d.frame-callback", PumpTiming.FrameTicks);
                ScenarioTiming.Add(
                    "3e.publisher-assembly",
                    PumpTiming.PublishTicks - PumpTiming.SampleTicks - PumpTiming.SchedulerTicks - PumpTiming.FrameTicks);
                // 事件驱动下"步数"不再是求值次数：世界停在事件上也会求值，所以两者分开记。
                ScenarioTiming.Count("evaluations", PumpTiming.Evaluations);
                ScenarioTiming.Count("grid-steps", (long)advance / step);
            }

            var aggregateStamp = ScenarioTiming.Stamp();
            monitor.Observe();
            inspect?.Invoke(host);
            var potency = SumPotency(world.DamageLog);
            // 同一份伤害账上的前缀和：重放已经跑完，这里只按事件时刻过滤，不回头改推进长度。
            var windowPotency = PrefixPotency(world.DamageLog, potency, windowMs, duration);
            var policyActions = Tally(world.DamageLog, host.CastsByGameId);
            // C（尺子归因）：同一份 DamageLog 按动作与客观时间片各切一刀，只读、不进任何判据。
            var attribution = PolicyAttribution.From(world.DamageLog, ActionName);
            var policyAddDotActions = AddDotActions(host);
            var policyAddDotDamage = AddDotDamage(world.DamageLog);
            var windowGcds = BurstWindowGcds(world.DamageLog, world.StatusTimeline);
            var windowOgcds = BurstWindowOgcds(world.DamageLog, world.StatusTimeline);
            var dotUptime = DotUptime(world.DamageLog, duration, world.InvulnerableMs);
            var cdIdle = idle.TotalIdleMs / 1_000d;
            var alignShare = OwnBuffAlignShare(world.DamageLog, world.StatusTimeline);
            var windowShortfall = BurstWindowShortfall(world.DamageLog, world.StatusTimeline, duration);
            var windowCount = BurstWindows(world.StatusTimeline).Count;
            // 归一威力的分母：扣掉轴里被迫空转（不可选中 / 锁行动 / 死亡）的那几段；免疫段不扣
            // （手是自由的、GCD 也在转，只是白打——与 `FightSchedule.ForcedIdleMs` 的口径一致）。
            var activeMs = Math.Max(1, duration - scale.Schedule.ForcedIdleMs(0, duration));
            var principle = ScenarioPrinciples.Measure(
                host.DecisionLog,
                world.StatusTimeline,
                scale.Schedule,
                activeMs,
                world.InvulnerableMs,
                monitor.Violations,
                windowGcds,
                windowShortfall);
            ScenarioTiming.Since("4.readings", aggregateStamp);
            return new ScenarioReplicaReading(
                set,
                parse.Rank,
                duration,
                reference.Potency,
                potency,
                reference.Potency > 0 ? potency / reference.Potency : double.NaN,
                monitor.Gcd,
                monitor.Ogcd,
                monitor.Violations,
                host.NoneChoices,
                host.TargetFallbacks,
                finished && !world.IsPlayerDead,
                null,
                policyActions,
                reference.Actions,
                windowGcds,
                windowOgcds,
                dotUptime,
                cdIdle,
                idle.FreeIdleCasts,
                idle.AlignedIdleCasts,
                alignShare,
                windowShortfall,
                windowCount,
                scale.DotPhaseMs,
                reference.Boss2Actions,
                reference.Boss2Potency,
                reference.AddDotActions,
                reference.AddDotDamageEvents,
                reference.SuppressedUntargetable,
                reference.SuppressedInvulnerable,
                reference.SuppressedActionLocked,
                activeMs,
                scale.Schedule.Timeline.Targets.Count == 0 ? null : scale.TimelineTargetsBound,
                policyAddDotActions,
                policyAddDotDamage,
                host.SelfShapedHostileCasts,
                DecisionHash(host),
                windowMs,
                reference.WindowPotency,
                windowPotency,
                WindowRatio(windowPotency, reference.WindowPotency),
                host.TimelineEventPeak,
                host.TimelineEventsAtEnd,
                host.CombatEndEventMs,
                host.CombatEndMs,
                host.BurstEdges.Count == 0 ? null : [.. host.BurstEdges],
                reference.ReplaySubmitted,
                reference.ReplayDropped,
                reference.ReplaySkipped,
                reference.ReplayTotal)
            {
                // 世界真正扣出去的伤害：G2「吃爆发」唯一的观测面（威力账看不见队伍窗乘区）。
                PolicyDamageDealt = world.TotalDamageDealt,
                // 期望伤害：相位不敏感的评分口径（见 `ScenarioReplicaReading.PolicyExpectedDamage`）。
                // 与实际伤害并列报；两者都不是生产判据，只作诊断。
                PolicyExpectedDamage = world.TotalExpectedDamage,
                // 加权威力：与生产 `ObjectiveValue` 同货币，研究侧判据只读这一项。
                PolicyWeightedPotency = world.TotalWeightedPotency,
                // G3 的原则账：同一次重放，不额外采样、不额外跑世界。
                Principle = principle,
                // C（尺子归因）：与上面同一份 DamageLog 的只读拆账，judge=none。
                Attribution = attribution,
            };
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return new ScenarioReplicaReading(set, parse.Rank, parse.DurationMs, reference.Potency, 0, double.NaN,
                0, 0, 0, 0, 0, false, exception.Message, [], reference.Actions,
                DotPhaseMs: scale.DotPhaseMs,
                WindowMs: windowMs,
                ReferenceWindowPotency: reference.WindowPotency,
                PolicyWindowPotency: windowMs is null ? null : 0d,
                WindowRatio: windowMs is null ? null : double.NaN);
        }
    }

    // 前缀威力：windowMs 为 null 或 ≥ 整场时长时直接返回整场威力（**同一条求和路径**），
    // 所以「窗口 ≥ 时长」时 WindowRatio 与 Ratio 逐位相等，而不是"几乎相等"。
    // 其余情况按每条伤害事件的 AtMs 过滤：0 ≤ AtMs < windowMs。
    private static double? PrefixPotency(
        IReadOnlyList<DiagnosticDamageEvent> log,
        double wholePotency,
        long? windowMs,
        long durationMs)
    {
        if (windowMs is not { } window)
            return null;
        if (window >= durationMs)
            return wholePotency;

        var sum = 0d;
        foreach (var damage in log)
        {
            if (damage.AtMs < window)
                sum += damage.Potency;
        }

        return sum;
    }

    // 前缀比值：两侧都没有前缀口径时是 null（"没请求"），否则按与整场完全相同的表达式求值
    // （参考侧非正时 NaN），这样窗口 ≥ 时长时的结果与 Ratio 逐位相同。
    private static double? WindowRatio(double? policyWindowPotency, double? referenceWindowPotency) =>
        policyWindowPotency is { } policy && referenceWindowPotency is { } reference
            ? reference > 0d ? policy / reference : double.NaN
            : null;

    // 参考重放：与学生侧共用同一份尺子，同时产出按动作的拆分与多目标/窗口证据（参考侧提交次数取 parse 行数）。
    private static ReferenceResult ReferenceReading(FflogsReferenceSequence parse, ScenarioLandscape scale, long? windowMs, int stepMs)
    {
        var result = DirectWorldReplay.Run(
            parse,
            scale.Schedule,
            gcdDurationMs: ReferenceCadence.MedianGcd(parse.Actions),
            dotPhaseMs: scale.DotPhaseMs,
            stepMs: stepMs,
            procScript: ProcScriptDeriver.Derive(parse.Actions),
            secondTarget: scale.SecondTarget,
            addTarget: scale.AddTarget,
            addActors: scale.AddActors,
            secondBossActorId: scale.SecondBossActorId,
            actorGameIds: scale.ActorGameIds,
            procSeed: ScenarioConstants.ProcSeed);
        var casts = new Dictionary<uint, int>();
        foreach (var row in parse.Actions)
        {
            if (row.Kind is not ("gcd" or "ogcd") || row.Id is < 0 or > uint.MaxValue)
                continue;
            var id = (uint)row.Id;
            casts[id] = casts.GetValueOrDefault(id) + 1;
        }

        var boss2Actions = 0;
        var addDotActions = 0;
        var suppressedUntargetable = 0;
        var suppressedInvulnerable = 0;
        var suppressedActionLocked = 0;
        // 参考侧提交账：重放把序列里每一行都变成一个 attempt，
        // `Accepted` = 世界收下并结算，`Reason == "skipped"` = 这行根本没进世界（未映射动作、
        // 冲刺/道具这类不进模拟的条目），其余 = 到点了但被世界拒掉（动画锁 / 复唱 / 不可选中）。
        // 三档相加恒等于 `parse.Actions.Count`，所以账目闭合是可断言的，不是估计。
        var replaySubmitted = 0;
        var replayDropped = 0;
        var replaySkipped = 0;
        for (var index = 0; index < result.Attempts.Count; index++)
        {
            var attempt = result.Attempts[index];
            if (attempt.Accepted)
                replaySubmitted++;
            else if (string.Equals(attempt.Reason, "skipped", StringComparison.Ordinal))
                replaySkipped++;
            else
                replayDropped++;

            // 多目标是否真的接上：参考侧落在第二 boss 格上的动作就是"按日志分派"的直接证据
            // （单目标世界里它们全部会被算到主目标头上）。
            if (attempt.Accepted && attempt.TargetObjectId == TrainingWorld.SecondaryTargetObjectId)
                boss2Actions++;
            // 小怪格上的单目标 DoT：路由到 add 槽这个动作本身能不能发生。
            if (attempt.Accepted && DirectWorldReplay.AppliesDot(attempt.ActionId) && IsAddSlot(attempt.TargetObjectId))
                addDotActions++;

            var window = scale.Schedule.WindowAt(attempt.RecordedAtMs);
            if (window == FightWindow.None)
                continue;
            // 不可选中 / 锁行动：世界在提交处就拒了，只看"被拒的那几发"。
            if ((window & FightWindow.Untargetable) != 0 && !attempt.Accepted)
                suppressedUntargetable++;
            if ((window & FightWindow.ActionLocked) != 0 && !attempt.Accepted)
                suppressedActionLocked++;
            // 免疫：提交照收、伤害为零——被压制的是账，不是提交。
            if ((window & FightWindow.Invulnerable) != 0 && attempt.Accepted)
                suppressedInvulnerable++;
        }

        var boss2Potency = 0d;
        var addDotDamage = 0;
        for (var index = 0; index < result.DamageLog.Count; index++)
        {
            var damage = result.DamageLog[index];
            if (damage.TargetObjectId == TrainingWorld.SecondaryTargetObjectId)
                boss2Potency += damage.Potency;
            if (damage.IsDot && IsAddSlot(damage.TargetObjectId))
                addDotDamage++;
        }

        var referencePotency = SumPotency(result.DamageLog);
        return new ReferenceResult(
            referencePotency,
            // 参考侧前缀：同一份伤害账按事件时刻过滤；窗口 ≥ 时长时就是上面那条整场求和的结果。
            PrefixPotency(result.DamageLog, referencePotency, windowMs, parse.DurationMs),
            Tally(result.DamageLog, casts),
            boss2Actions,
            boss2Potency,
            addDotActions,
            addDotDamage,
            suppressedUntargetable,
            suppressedInvulnerable,
            suppressedActionLocked,
            replaySubmitted,
            replayDropped,
            replaySkipped,
            result.Attempts.Count);
    }

    // 世界的小怪格（9/10/11）判定：DoT 落在这一族格子上才叫"add 上的 DoT 被复现了"。
    private static bool IsAddSlot(ulong objectId) =>
        Array.IndexOf(TrainingWorld.AddTargetObjectIds, objectId) >= 0;

    // 策略侧真的落在小怪格上的单目标 DoT 提交数：路由修好之前这里恒为 0，
    // 所有 DoT 都写死在主 boss 的 ObjectId 上。
    private static int AddDotActions(RoutineHost host)
    {
        var count = 0;
        foreach (var entry in host.HostileCastsByTarget)
        {
            if (DirectWorldReplay.AppliesDot(entry.Key.GameId) && IsAddSlot(entry.Key.ObjectId))
                count += entry.Value;
        }

        return count;
    }

    // 策略侧落在小怪格上的 DoT 跳伤事件数（与参考侧同口径）：发数对上了但跳伤仍然是 0，
    // 说明 DoT 只是"发出去"而没有真的挂在小怪身上。
    private static int AddDotDamage(IReadOnlyList<DiagnosticDamageEvent> damage)
    {
        var count = 0;
        foreach (var hit in damage)
        {
            if (hit.IsDot && IsAddSlot(hit.TargetObjectId))
                count++;
        }

        return count;
    }

    // 参考侧重放的读数与证据；学生侧只记自己的读数，但两侧的尺子同源。
    // `WindowPotency` 是参考侧在 [0, windowMs) 上的威力（null = 没请求前缀口径）。
    // `Replay*` 是参考序列的提交账：`submitted + dropped + skipped == total`，不闭合就不能读 aiRatio。
    private readonly record struct ReferenceResult(
        double Potency,
        double? WindowPotency,
        IReadOnlyList<ActionTally> Actions,
        int Boss2Actions,
        double Boss2Potency,
        int AddDotActions,
        int AddDotDamageEvents,
        int SuppressedUntargetable,
        int SuppressedInvulnerable,
        int SuppressedActionLocked,
        int ReplaySubmitted,
        int ReplayDropped,
        int ReplaySkipped,
        int ReplayTotal);

    // 不跑参考侧时用的空读数：只保证字段非 null；Ratio/WindowRatio 因为分母为 0 变成 NaN。
    // 提交账四项全 0：没有重放就没有账，`Replayed == false` 才是它的语义，不给 0/0 编一个 100%。
    private static readonly ReferenceResult EmptyReference =
        new(0d, null, Array.Empty<ActionTally>(), 0, 0d, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    // DoT 覆盖率：两条 DoT 的威力合计 / (15 威力每秒 × 可计时长)；可计时长扣掉免疫段（与 BardEpisodeRunner 同口径）。
    private static double DotUptime(IReadOnlyList<DiagnosticDamageEvent> damage, long durationMs, long invulnerableMs)
    {
        var capacityMs = Math.Max(0L, durationMs - invulnerableMs);
        if (capacityMs <= 0)
            return 0d;

        var dotPotency = 0d;
        foreach (var hit in damage)
            if (hit.IsDot)
                dotPotency += hit.Potency;

        return Math.Min(1d, dotPotency / (15d * (capacityMs / 1_000d)));
    }

    // 自身爆发三件（猛者 125 / 战斗之声 141 / 光明神 2964）同时在身的窗内，基础威力 ≥ 600 的 GCD 直伤次数。
    // 窗口由 `StatusTimeline`（施加/刷新/移除）回放得出；与 KPI 的 own-buff-align-share 同一判据（三件同时在身）。
    private const uint RagingStatusId = 125;
    private const uint BattleVoiceStatusId = 141;
    private const uint RadiantFinaleStatusId = 2964;
    private const float WindowHighPotency = 600f;

    // 与 KPI 的 PowerfulPotencyThreshold 一致：低于 200 的 oGCD（如碎心 180、九天 130）不计入覆盖。
    private const float WindowOgcdPotency = 200f;

    // 与 KPI burst-window-actions 同口径：开场窗（起点 ≤ 60 秒）不下绝峰箭 / 爆破箭，收尾窗（距结束 ≤ 20 秒）不下这五件。
    private const long WindowOpeningLimitMs = 60_000;
    private const long WindowRushedTailMs = 20_000;

    // 收尾窗里期望各减 1 的 oGCD，顺序与 BardKpiBurstCalculator.RushedReducedKeys 一致。
    private static readonly string[] WindowRushedKeys =
    [
        "barrage",
        "iron-jaws",
        "empyreal-arrow",
        "sidewinder",
        "resonant-arrow",
        "radiant-encore",
    ];

    // 窗内被跟踪的 9 项动作名，顺序固定，便于诊断输出逐位复现。
    private static readonly string[] WindowTrackedKeys =
    [
        "blast-arrow",
        "iron-jaws",
        "apex-arrow",
        "resonant-arrow",
        "radiant-encore",
        "empyreal-arrow",
        "sidewinder",
        "barrage",
        "heartbreak-shot+rain-of-death",
    ];

    private static int BurstWindowGcds(IReadOnlyList<DiagnosticDamageEvent> damage, IReadOnlyList<DiagnosticStatusEvent> timeline)
    {
        var windows = BurstWindows(timeline);
        if (windows.Count == 0)
            return 0;

        var count = 0;
        foreach (var hit in damage)
        {
            if (hit.IsDot || hit.Potency < WindowHighPotency)
                continue;
            if (!BardActions.TryFindByCanonicalId(hit.SourceId, out var action) || !BardActions.Of(action).Tags.HasFlag(BardActionTag.Gcd))
                continue;
            if (BardActions.Of(action).BasePotency < WindowHighPotency)
                continue;
            foreach (var (start, end) in windows)
            {
                if (hit.AtMs >= start && hit.AtMs < end)
                {
                    count++;
                    break;
                }
            }
        }

        return count;
    }

    // 同窗内基础威力 ≥ 200 的 oGCD 次数（与 KPI 的 buff-covered-ogcds 同阈值）。
    private static int BurstWindowOgcds(IReadOnlyList<DiagnosticDamageEvent> damage, IReadOnlyList<DiagnosticStatusEvent> timeline)
    {
        var windows = BurstWindows(timeline);
        if (windows.Count == 0)
            return 0;

        var count = 0;
        foreach (var hit in damage)
        {
            if (hit.IsDot || hit.Potency < WindowOgcdPotency)
                continue;
            if (!BardActions.TryFindByCanonicalId(hit.SourceId, out var action)
                || !BardActions.Of(action).Tags.HasFlag(BardActionTag.Ogcd)
                || BardActions.Of(action).BasePotency < WindowOgcdPotency)
                continue;
            foreach (var (start, end) in windows)
            {
                if (hit.AtMs >= start && hit.AtMs < end)
                {
                    count++;
                    break;
                }
            }
        }

        return count;
    }

    // 与 KPI burst-window-actions 同口径的短缺总数：每个窗按时段给一份 9 项期望，动作没打够的部分累加；超出的不算。
    private static int BurstWindowShortfall(
        IReadOnlyList<DiagnosticDamageEvent> damage,
        IReadOnlyList<DiagnosticStatusEvent> timeline,
        long durationMs)
    {
        var windows = BurstWindows(timeline);
        if (windows.Count == 0)
            return 0;

        var shortfall = 0;
        foreach (var (start, end) in windows)
        {
            var counts = EmptyWindowCounts();
            foreach (var hit in damage)
            {
                if (hit.IsDot || hit.AtMs < start || hit.AtMs >= end)
                    continue;
                if (!BardActions.TryFindByCanonicalId(hit.SourceId, out var action))
                    continue;
                if (TryWindowKey(action, out var key))
                    counts[key]++;
            }

            var expected = ExpectedWindowActions(start <= WindowOpeningLimitMs, durationMs - start <= WindowRushedTailMs);
            foreach (var pair in expected)
                shortfall += Math.Max(0, pair.Value - counts[pair.Key]);
        }

        return shortfall;
    }

    // 9 项动作的窗内计数，先全部铺 0："没打"与"没有这一行"必须是两件事。
    private static Dictionary<string, int> EmptyWindowCounts()
    {
        var counts = new Dictionary<string, int>(WindowTrackedKeys.Length, StringComparer.Ordinal);
        for (var index = 0; index < WindowTrackedKeys.Length; index++)
            counts[WindowTrackedKeys[index]] = 0;
        return counts;
    }

    // 契约的窗内期望 + 两条豁免（开场 / 收尾），逐项下限 0。
    private static Dictionary<string, int> ExpectedWindowActions(bool opening, bool rushed)
    {
        var expected = EmptyWindowCounts();
        expected["blast-arrow"] = 1;
        expected["iron-jaws"] = 1;
        expected["apex-arrow"] = 1;
        expected["resonant-arrow"] = 1;
        expected["radiant-encore"] = 1;
        expected["empyreal-arrow"] = 1;
        expected["sidewinder"] = 1;
        expected["barrage"] = 1;
        expected["heartbreak-shot+rain-of-death"] = 3;

        if (opening)
        {
            expected["apex-arrow"] = 0;
            expected["blast-arrow"] = 0;
        }

        if (rushed)
        {
            for (var index = 0; index < WindowRushedKeys.Length; index++)
                expected[WindowRushedKeys[index]] = Math.Max(0, expected[WindowRushedKeys[index]] - 1);
        }

        return expected;
    }

    // 动作 → 窗内跟踪名；不在表里的动作（歌 / DoT GCD / 填充）一律 false。
    private static bool TryWindowKey(BardAction action, out string key)
    {
        switch (action)
        {
            case BardAction.BlastArrow: key = "blast-arrow"; return true;
            case BardAction.IronJaws: key = "iron-jaws"; return true;
            case BardAction.ApexArrow: key = "apex-arrow"; return true;
            case BardAction.ResonantArrow: key = "resonant-arrow"; return true;
            case BardAction.RadiantEncore: key = "radiant-encore"; return true;
            case BardAction.EmpyrealArrow: key = "empyreal-arrow"; return true;
            case BardAction.Sidewinder: key = "sidewinder"; return true;
            case BardAction.Barrage: key = "barrage"; return true;
            case BardAction.HeartbreakShot:
            case BardAction.RainOfDeath:
                key = "heartbreak-shot+rain-of-death";
                return true;
            default:
                key = string.Empty;
                return false;
        }
    }

    // 回放时间轴：三件都在身的时段 [起, 止)。任何一件移除即关窗，三件都挂上即开窗。
    private static List<(long Start, long End)> BurstWindows(IReadOnlyList<DiagnosticStatusEvent> timeline)
    {
        var windows = new List<(long Start, long End)>();
        var present = new HashSet<uint>();
        long? openedAt = null;
        foreach (var change in timeline)
        {
            if (change.StatusId is not (RagingStatusId or BattleVoiceStatusId or RadiantFinaleStatusId))
                continue;

            if (change.Change == DiagnosticStatusChange.Removed)
                present.Remove(change.StatusId);
            else
                present.Add(change.StatusId);

            var all = present.Count == 3;
            if (all && openedAt is null)
                openedAt = change.AtMs;
            else if (!all && openedAt is { } start)
            {
                windows.Add((start, change.AtMs));
                openedAt = null;
            }
        }

        return windows;
    }

    // own-buff-align-share：基础威力 ≥ 600 的 GCD 直伤里，落在猛者（125）窗内的威力占比（与 KPI 同口径，按伤害威力加权）。
    private static double OwnBuffAlignShare(IReadOnlyList<DiagnosticDamageEvent> damage, IReadOnlyList<DiagnosticStatusEvent> timeline)
    {
        var windows = StatusWindows(timeline, RagingStatusId);
        var total = 0d;
        var covered = 0d;
        foreach (var hit in damage)
        {
            if (hit.IsDot || hit.Potency < WindowHighPotency)
                continue;
            if (!BardActions.TryFindByCanonicalId(hit.SourceId, out var action)
                || !BardActions.Of(action).Tags.HasFlag(BardActionTag.Gcd)
                || BardActions.Of(action).BasePotency < WindowHighPotency)
                continue;

            total += hit.Potency;
            foreach (var (start, end) in windows)
            {
                if (hit.AtMs >= start && hit.AtMs < end)
                {
                    covered += hit.Potency;
                    break;
                }
            }
        }

        return total > 0d ? covered / total : 0d;
    }

    // 单个状态在身的时段 [起, 止)。
    private static List<(long Start, long End)> StatusWindows(IReadOnlyList<DiagnosticStatusEvent> timeline, uint statusId)
    {
        var windows = new List<(long Start, long End)>();
        long? openedAt = null;
        foreach (var change in timeline)
        {
            if (change.StatusId != statusId)
                continue;

            if (change.Change == DiagnosticStatusChange.Removed)
            {
                if (openedAt is { } start)
                {
                    windows.Add((start, change.AtMs));
                    openedAt = null;
                }
            }
            else
            {
                openedAt ??= change.AtMs;
            }
        }

        return windows;
    }

    // 威力合计（DamageLog 的 Potency 之和，与场景评估同一口径）。
    private static double SumPotency(IReadOnlyList<DiagnosticDamageEvent> log)
    {
        var sum = 0d;
        foreach (var damage in log)
            sum += damage.Potency;
        return sum;
    }

    // 按动作（直伤）或 DoT 状态（DoT）汇总事件数与威力，并并入提交次数；输出按名排序以保证报告确定性。
    private static List<ActionTally> Tally(IReadOnlyList<DiagnosticDamageEvent> log, IReadOnlyDictionary<uint, int> casts)
    {
        var accumulator = new Dictionary<(string Name, bool IsDot), (int Casts, int Events, double Potency)>();
        foreach (var damage in log)
        {
            var id = Convert.ToInt64(damage.SourceId);
            var key = (ActionName(id, damage.IsDot), damage.IsDot);
            var current = accumulator.GetValueOrDefault(key);
            accumulator[key] = (current.Casts, current.Events + 1, current.Potency + damage.Potency);
        }

        foreach (var (id, count) in casts)
        {
            var key = (ActionName(id, isDot: false), false);
            var current = accumulator.GetValueOrDefault(key);
            accumulator[key] = (current.Casts + count, current.Events, current.Potency);
        }

        return accumulator
            .OrderBy(entry => entry.Key.Name, StringComparer.Ordinal)
            .Select(entry => new ActionTally(entry.Key.Name, entry.Key.IsDot, entry.Value.Casts, entry.Value.Events, entry.Value.Potency))
            .ToList();
    }

    // 决策序列指纹：FNV-1a over 逐发的（时刻, 游戏动作 id），按提交顺序。
    // 这是"逐位相同"唯一不含糊的判据——威力与 R 相同可以由不同序列凑出来，序列哈希不会。
    private static ulong DecisionHash(RoutineHost host)
    {
        var hash = 14695981039346656037UL;
        foreach (var (atMs, gameId, _, _) in host.DecisionLog)
        {
            hash = (hash ^ (ulong)atMs) * 1099511628211UL;
            hash = (hash ^ gameId) * 1099511628211UL;
        }

        return hash;
    }

    // DoT 用状态 id 命名；直伤用技能表里的动作 key，表外回退为 id:编号。
    private static string ActionName(long id, bool isDot)
    {
        if (isDot)
            return id switch
            {
                1200 => "dot:caustic-bite",
                1201 => "dot:stormbite",
                _ => $"dot:{id}",
            };
        if (id >= 0 && id <= uint.MaxValue && BardActionTable.TryGetBardActionKey((uint)id, out var key))
            return key;
        return $"id:{id}";
    }
}
