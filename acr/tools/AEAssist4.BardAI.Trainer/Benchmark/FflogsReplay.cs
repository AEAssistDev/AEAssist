using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条 FFLogs parse 的重放：把归一化后的施法序列交给 <see cref="SequenceRotationHost"/>，用生产调度器 +
/// 模拟世界跑满这条 parse 的时长，返回原始威力与提交账。威力是原始口径（不含增伤/暴击/信念），
/// 与现行的 `WeightedPotency` 不可比；`TotalDamageDealt` 只给保真度当旁证。
/// 给了 <see cref="SimulatedProcScript"/> 时先声明进世界（`DeclareProcScript`），两跑因此共享同一套运气。
/// </summary>
public static class FflogsReplay
{

    /// <summary>
    /// derived 路径的对齐：先按未对齐脚本跑一次，取世界接受的 GCD 序列推出接受前缀再派生，最多 3 轮；
    /// 接受数不升就保留前一轮（与 <c>AlignProcScript</c> 同口径）。
    /// </summary>
    public static Result RunAligned(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        Func<IReadOnlyList<int>?, ProcScriptDeriver.Derivation> derive,
        long dotPhaseMs = 0)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(derive);

        var recordedGcdIds = parse.Actions.Where(static row => row.Kind == "gcd").Select(static row => row.Id).ToArray();
        var derivation = derive(null);
        var best = Run(parse, schedule, derivation.Script, dotPhaseMs);
        var bestDerivation = derivation;
        var bestAccepted = AcceptedGcdCount(best);

        for (var round = 0; round < 3; round++)
        {
            var accepted = AcceptedGcdIds(best);
            AcceptedGcdPrefix.Result aligned;
            try
            {
                aligned = AcceptedGcdPrefix.Build(recordedGcdIds, accepted);
            }
            catch (InvalidOperationException)
            {
                // 对位失败（重放没有按记录顺序提交）：这条 parse 保留未对齐结果，不硬凑。
                break;
            }

            var next = derive(aligned.Prefix);
            if (FidelityFightRunner.IsSameProcScript(next.Script, bestDerivation.Script))
                break;

            var rerun = Run(parse, schedule, next.Script, dotPhaseMs);
            if (AcceptedGcdCount(rerun) <= bestAccepted)
                break;

            best = rerun;
            bestDerivation = next;
            bestAccepted = AcceptedGcdCount(rerun);
        }

        return best;
    }

    private static int AcceptedGcdCount(Result result) => result.Trace.Count(static entry => entry.IsGcd);

    private static IReadOnlyList<uint> AcceptedGcdIds(Result result) =>
        result.Trace.Where(static entry => entry.IsGcd).Select(static entry => entry.ActionId).ToArray();

    /// <summary>跑一条 parse 并返回读数。<paramref name="procScript"/> 为 null = 用世界的内置 proc 节拍。</summary>
    public static Result Run(
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        SimulatedProcScript? procScript = null,
        long dotPhaseMs = 0)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(schedule);

        var durationMs = checked((int)Math.Min(int.MaxValue, Math.Max(1L, parse.DurationMs)));
        // `EpisodeScenario.Free` 钉死 150 秒；重放必须用 parse 自己的时长（`with` 覆盖）。
        var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
        var options = new EpisodeOptions(DurationMs: durationMs, Schedule: schedule);

        // host 的就绪读数必须来自本场那个世界，所以由跑步器把世界交给工厂再构造；脚本也在 setup 阶段落地。
        SequenceRotationHost? sequence = null;
        SimulatedCombatWorld? capturedWorld = null;
        var runner = new BardEpisodeRunner(world =>
        {
            capturedWorld = world;
            world.SetDotTickPhase(dotPhaseMs);
            world.DeclareProcScript(procScript);
            // 两个以上时间轴目标（m2s）：日志里的 boss / boss2 按声明顺序落回第一/第二个目标；单目标轴不传解析器。
            Func<string, ulong?>? resolveTarget = schedule.Timeline.Targets.Count >= 2
                ? label =>
                {
                    var targets = world.TimelineTargets;
                    var slot = label == "boss" ? 0 : 1;
                    return slot < targets.Length && targets[slot].IsPresent && targets[slot].IsTargetable
                        ? targets[slot].ObjectId
                        : null;
                }
                : null;
            sequence = new SequenceRotationHost(parse.Actions, world.IsReady, resolveTarget);
            return sequence;
        });
        var episode = runner.Run(options, scenario);
        if (sequence is null)
            throw new InvalidOperationException("The replay runner did not build its sequence host.");

        var submittedIds = new uint[episode.Trace.Count];
        for (var index = 0; index < submittedIds.Length; index++)
            submittedIds[index] = episode.Trace[index].ActionId;

        // 诊断用的运行边界：trace 的 `[drop]` 行在本次 Run 内先输出，这一行紧随其后收口。
        if (Environment.GetEnvironmentVariable("BARD_TRAINER_TRACE_REPLAY") is not null)
            Console.Error.WriteLine($"[run] rank={parse.Rank} submitted={sequence.Submitted} dropped={sequence.Dropped} delayed={sequence.Delayed}");

        return new Result(
            Rank: parse.Rank,
            Player: parse.Player,
            Server: parse.Server,
            DurationMs: parse.DurationMs,
            TotalPotency: episode.TotalPotency,
            TotalDamageDealt: episode.DamageDealt,
            GcdCount: episode.GcdSubmissions,
            OgcdCount: episode.OgcdSubmissions,
            GcdSubmitted: sequence.GcdSubmitted,
            GcdTotal: sequence.GcdTotal,
            OgcdSubmitted: sequence.OgcdSubmitted,
            OgcdTotal: sequence.OgcdTotal,
            DotUptime: episode.DotUptime,
            Submitted: sequence.Submitted,
            Delayed: sequence.Delayed,
            Dropped: sequence.Dropped,
            Skipped: sequence.Skipped,
            Pending: sequence.Pending,
            TotalActions: sequence.TotalActions,
            ADps: parse.ADps,
            RDps: parse.RDps,
            SubmittedActionIds: submittedIds,
            Trace: episode.Trace,
            DamageLog: capturedWorld?.DamageLog ?? []);
    }

    /// <summary>一组 parse 时长的中位数（AI 臂就在这个时长上跑；偶数取中间两个的平均）。</summary>
    public static long MedianDurationMs(IReadOnlyList<FflogsReferenceSequence> parses)
    {
        ArgumentNullException.ThrowIfNull(parses);
        if (parses.Count == 0)
            return 0;
        var durations = new long[parses.Count];
        for (var index = 0; index < durations.Length; index++)
            durations[index] = parses[index].DurationMs;
        Array.Sort(durations);
        var middle = durations.Length / 2;
        return durations.Length % 2 == 1
            ? durations[middle]
            : (durations[middle - 1] + durations[middle]) / 2;
    }

    /// <summary>一条 parse 的重放读数：提交账与威力分开读，两者对不上时能看出"交了但被宿主拒了"。</summary>
    /// <param name="TotalDamageDealt">重放得到的总伤害（只作保真度旁证）。</param>
    /// <param name="Pending">战斗结束时还排在队里、一次都没轮到的动作数；与 `Dropped`（落后太多被放弃）不是一回事。</param>
    /// <param name="Trace">世界里实际结算的逐发轨迹（时刻 / 动作 id / 是否 GCD），诊断用，不是记录侧时刻。</param>
    public sealed record Result(
        int Rank,
        string Player,
        string Server,
        long DurationMs,
        double TotalPotency,
        double TotalDamageDealt,
        int GcdCount,
        int OgcdCount,
        int GcdSubmitted,
        int GcdTotal,
        int OgcdSubmitted,
        int OgcdTotal,
        float DotUptime,
        int Submitted,
        int Delayed,
        int Dropped,
        int Skipped,
        int Pending,
        int TotalActions,
        double ADps,
        double RDps,
        IReadOnlyList<uint> SubmittedActionIds,
        IReadOnlyList<EpisodeTrace> Trace,
        IReadOnlyList<DiagnosticDamageEvent> DamageLog)
    {
        /// <summary>提交率（分母含不可重放的 item/unknown）。</summary>
        public double SubmissionRate => TotalActions == 0 ? 0d : (double)Submitted / TotalActions;

        /// <summary>GCD 通道提交率。门只看这一条：oGCD 的队头阻塞是另一个问题。</summary>
        public double GcdSubmissionRate => GcdTotal == 0 ? 0d : (double)GcdSubmitted / GcdTotal;

        /// <summary>oGCD 通道提交率（诊断用；不设门）。</summary>
        public double OgcdSubmissionRate => OgcdTotal == 0 ? 0d : (double)OgcdSubmitted / OgcdTotal;

        /// <summary>`aDPS × 时长`：重放伤害的对照量（含外部团辅与普攻，重放这两个都没有）。</summary>
        public double ADpsDamage => ADps * DurationMs / 1000d;

        /// <summary>重放伤害 / `aDPS × 时长`；分母为 0 时返回 0。</summary>
        public double FidelityRatio => ADpsDamage <= 0 ? 0d : TotalDamageDealt / ADpsDamage;

        /// <summary>账目是否闭合：<c>total = submitted + dropped + skipped + pending</c>。</summary>
        public bool Reconciles => Submitted + Dropped + Skipped + Pending == TotalActions;

        /// <summary>
        /// 按丢弃补偿后的参考威力：把被丢掉与被卡住的动作按"本场平均每发提交威力"补回。
        /// `TotalPotency` 是下界，本字段是中性的估计；真按原时刻重打会改窗口与 DoT 相位，所以是一阶补偿。
        /// </summary>
        public double CompensatedPotency
        {
            get
            {
                if (Submitted <= 0)
                    return TotalPotency;
                var perSubmitted = TotalPotency / Submitted;
                return TotalPotency + (Dropped + Pending) * perSubmitted;
            }
        }
    }
}
