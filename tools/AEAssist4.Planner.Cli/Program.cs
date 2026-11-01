using System.Diagnostics;
using System.Globalization;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.Planner.Cli;

/// <summary>
/// 规划器离线 CLI 的入口。P0 只提供两件事：`--help` 与 `oracle-selftest`。
///
/// <para>
/// **退出码三分**（与 `BardAI.Trainer` / `Benchmarks` 同口径）：0 过、1 门失败、2 用法或数据文件错。
/// 不用未捕获异常表达失败——CLR 的 HRESULT 脚本读不懂。
/// </para>
/// <para>
/// `oracle-selftest` 在 P0 不是"演示"，是**链接验证**：它证明共享内核在
/// ACR 包 / 测试工程 / 本 CLI 三处编的是同一份源码，且 oracle 在这里也能跑出数。
/// 真正的教师搜索与标签生成是 P1 的工作。
/// </para>
/// <para>
/// 本入口**不读墙钟**：唯一的时间读数是 `--generated-on`，而 P0 还没有产物要写。
/// </para>
/// </summary>
internal static class Program
{
    private const int ExitOk = 0;
    private const int ExitGateFailed = 1;
    private const int ExitUsage = 2;

    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
            return RunHelp();

        return args[0] switch
        {
            "--version" => RunVersion(),
            "oracle-selftest" => RunOracleSelfTest(args),
            "teacher-labels" => RunTeacherLabels(args),
            "explore" => RunExplore(args),
            "sealed" => RunSealed(args),
            "replan" => RunReplan(args),
            "bench" => RunBench(args),
            "drills" => RunDrills(args),
            "train-model" => RunTrainModel(args),
            _ => Fail($"unknown command: {args[0]}")
        };
    }

    private static int RunHelp()
    {
        Console.WriteLine("AEAssist4 planner CLI");
        Console.WriteLine();
        Console.WriteLine("usage: AEAssist4.Planner.Cli <command> [options]");
        Console.WriteLine();
        Console.WriteLine("commands:");
        Console.WriteLine("  --help                    show this text");
        Console.WriteLine("  --version                 print the kernel artifact schema");
        Console.WriteLine("  oracle-selftest           run the minimal exact oracle on a built-in toy problem");
        Console.WriteLine("  teacher-labels [--budget N] [--require-target]  label sampled states with the teacher pipeline");
        Console.WriteLine("  sealed                    one-shot frozen evaluation; refuses a second run");
        Console.WriteLine("  replan [--frames N]        replan trigger and cache readout (section 9.1)");
        Console.WriteLine("  bench [--rounds N]        per-frame latency and allocation percentiles");
        Console.WriteLine("  drills                    five failure-drill classifications (P5 item 4)");
        Console.WriteLine("  explore [--budget N]             state exploration, trajectory improvement, budget sweep, rolling labels");
        Console.WriteLine("  train-model [--starts N] [--budget N] [--scenarios N] [--out PATH]  collect rollout labels and fit the development model bundle");
        Console.WriteLine();
        Console.WriteLine("exit codes: 0 pass, 1 gate failed, 2 usage error");
        return ExitOk;
    }

    private static int RunVersion()
    {
        Console.WriteLine($"kernel-schema: {PlannerArtifactHeader.CurrentSchema}");
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"kernel-schema-version: {PlannerArtifactHeader.CurrentVersion}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"event-kinds: {PlanEventOrder.KindCount}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"state-bytes-budget: {PlanCapacity.StateByteBudget}"));
        return ExitOk;
    }

    /// <summary>
    /// **教师管线**：在真实诗人内核上按课程分级采样状态、打标签、做 null-test、对账。
    ///
    /// <para>
    /// 这条命令存在的理由是 P3 的一个反复缺陷：<c>PlanTeacher</c> / <c>PlanCurriculum</c> /
    /// <c>PlanStateSampler</c> / <c>PlanReconciler</c> 这些类型**只在测试里被调用**。
    /// P3 终评的原话是"六个类型在 <c>src/</c>+<c>tools/</c> 的外部调用点都是 0"，
    /// 而这不止是"没接线"——它意味着"教师质量随预算可测"这句话没有任何可执行载体。
    /// </para>
    /// <para>
    /// 输出是**读数**，不是"通过"：每一格课程打印标签可用率、可信度分布、
    /// null-test 残差、以及该格是否可自证。门禁只在两件事上失败：
    /// ① 标成可验证的格子却证明不了；② 参照解超过了自证最优（那意味着两侧口径不同）。
    /// </para>
    /// </summary>
    private static int RunTeacherLabels(string[] args)
    {
        var budget = PlanOracleLimits.Small.NodeBudget;
        var requireTarget = false;
        for (var index = 1; index < args.Length; index++)
        {
            if (args[index] is "--budget" && index + 1 < args.Length)
            {
                if (!int.TryParse(args[++index], NumberStyles.Integer, CultureInfo.InvariantCulture, out budget) || budget <= 0)
                    return Fail($"--budget needs a positive integer, got '{args[index]}'");

                continue;
            }

            if (args[index] is "--require-target")
            {
                requireTarget = true;
                continue;
            }

            return Fail($"teacher-labels: unknown option '{args[index]}'");
        }

        var kernel = new BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref seed, PlanTargetId.For(7UL, 1));

        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
        var samples = new PlannerState[8];
        var limits = PlanOracleLimits.Small with { NodeBudget = budget };
        var verifiedStages = 0;
        var unverifiedClaims = 0;

        foreach (var step in PlanCurriculum.Steps)
        {
            var stageLimits = PlanCurriculum.LimitsFor(step, limits);

            // **按课程分级注入机制面。**
            //
            // 不调用它的话，六格只有"视界 + 动作上限"不同，后三格声称的
            // 义务/proc/禁用一个都不在起点里——那正是 P3 第三次评审指出的实质缺口。
            // 这里让它真的进到采样起点上。
            var stagedSeed = seed;
            var injected = PlanCurriculum.ApplyMechanicSurface(step.Stage, ref stagedSeed);

            // **"含目标"是调用方的场景配置，不是课程难度。**
            //
            // P3 第五次评审驳回了"课程表里点名具体动作 id"的做法（违反 §10.2）。
            // 所以这条要求由 CLI 的 `--require-target` 表达：它是一条场景约束，
            // 而场景配置属于调用方。
            //
            // **它用 `TryAddTargetObligation`，不点名任何动作 id。**
            // 原来是 `ActionObligation(subject: 7406)`——那既点名了具体技能，
            // 又让"含目标"的证据变成"被点名逼出来的"。目标面义务只要求
            // "窗口内落地 N 次效果到敌对目标"，打哪一发由收益模型决定。
            if (requireTarget)
            {
                stagedSeed.TryAddTargetObligation(
                    requiredCount: 1,
                    startMs: stagedSeed.NowMs + 2_000,
                    endMs: stagedSeed.NowMs + 8_000,
                    PlanFactStamp.Observed);
            }

            // **把"这一格的起点里欠着几条义务"打出来。**
            //
            // B2（第七次评审）：`targeted=` 这一列现在是真的量出来的，但"没有注入任何义务时
            // 也能得到带目标动作"这句话**是错的**——`ApplyMechanicSurface` 就在上面被硬编码调用，
            // 后三格的起点本来就有义务。不把这件事打在读数旁边，`targeted=7` 会被读成
            // "自然覆盖"，而它其实是"课程注入的义务逼出来的"。
            //
            // 于是这里显式报三条来源：课程注入 / 命令行开关 / 起点本来就有（应当恒 0）。
            var seedObligations = stagedSeed.ObligationCount;
            var injectedByFlag = requireTarget ? 1 : 0;
            var injectedByCurriculum = seedObligations - injectedByFlag - seed.ObligationCount;
            var targetedSource = seedObligations <= seed.ObligationCount
                ? "none"
                : injectedByFlag > 0 && injectedByCurriculum > 0
                    ? "curriculum+flag"
                    : injectedByFlag > 0 ? "flag" : "curriculum";

            var sampleCount = new PlanStateSampler(kernel, seed: 7).Sample(stagedSeed, 60_000, 8, 6, samples);
            if (sampleCount <= 0)
                return FailGate($"stage {step.Stage}: the sampler produced no states");

            var labels = new PlanTeacherLabel[sampleCount];
            var produced = PlanTeacher.LabelAll(
                kernel, samples.AsSpan(0, sampleCount), step.HorizonMs, stageLimits, candidateBuffer, labels);

            var usable = 0;
            var proven = 0;
            var replayable = 0;
            var residualSum = 0f;
            var residualCount = 0;

            // **终止档逐格计数**（R4.1）。
            //
            // 计划 §7.1 第 3 条要求"真实战斗结束为 terminal；预算截止是 truncated"。
            // 只印一行 `usable=8` 的话，这两种情形在读数上完全同形——
            // 而它们的处置相反（前者可以直接训练，后者必须换视界或加预算）。
            //
            // `terminalLabels` 是**可当终局样本**的条数，也就是 `usable` 里
            // 终止档真的落在 `CombatEnded`/`Died` 的那些；其余 `usable` 都是截断。
            var terminalLabels = 0;
            var truncatedLabels = 0;
            var terminationKinds = string.Empty;
            for (var index = 0; index < produced; index++)
            {
                // 只数终止档；`usable`/`proven` 由下面那个循环数（**只数一处**）。
                var termination = labels[index].Termination;
                if (!termination.IsKnown())
                    continue;
                if (termination.IsTerminal())
                    terminalLabels++;
                else
                    truncatedLabels++;
            }

            // 把出现过的档位按"名字=条数"拼出来（只报非零的，读数短且不撒谎）。
            {
                var buckets = new List<string>(capacity: 4);
                ReadOnlySpan<PlanEpisodeTermination> all =
                [
                    PlanEpisodeTermination.CombatEnded,
                    PlanEpisodeTermination.Died,
                    PlanEpisodeTermination.HorizonReached,
                    PlanEpisodeTermination.CapReached,
                    PlanEpisodeTermination.BudgetReached,
                    PlanEpisodeTermination.InformationGap,
                    PlanEpisodeTermination.Unknown
                ];
                foreach (var kind in all)
                {
                    var count = 0;
                    for (var index = 0; index < produced; index++)
                    {
                        if (labels[index].Termination == kind)
                            count++;
                    }

                    if (count > 0)
                        buckets.Add($"{kind.Describe()}={count}");
                }

                terminationKinds = buckets.Count == 0 ? "none" : string.Join('+', buckets);
            }

            for (var index = 0; index < produced; index++)
            {
                var label = labels[index];
                // `usable`/`proven` 在这里数，终止档在下面那个循环里数——
                // **不要两处都数**：上一版我把它们各写了一遍，读数直接变成 `labels=8 usable=16`。
                if (label.IsUsable)
                    usable++;
                if (label.Confidence == PlanTeacherConfidence.Proven)
                    proven++;
                if (!label.CanBeReplayed)
                    continue;

                // **`ReplayResidual` 要的是绝对视界**（与 `Label`→`Solve` 同一条口径）。
                //
                // 上一版传了 `step.HorizonMs`（相对时长），于是 `CombatEndMs` 被对齐到
                // 一个**早于末端**的时刻 ⇒ 重放结束时 `TerminalValue` 仍是 `NaN`
                // ⇒ 每格 `replayable=0`。而标签本身是好的（`usable=8`、rtt 1240~1466）。
                //
                // "相对/绝对"混用已经出现四次（`Solve`、`Reconciler`、`LabelAll`、这里）。
                // 规则：**进入内核的视界一律是绝对时刻**；只有 `Run`/`LabelAll` 这种
                // "批量"入口才把入参解释成相对时长，并在内部加上各状态自己的 `NowMs`。
                var residual = PlanTeacher.ReplayResidual(
                    kernel, samples[index], label.Trajectory, label, samples[index].NowMs + step.HorizonMs);
                if (float.IsNaN(residual))
                    continue;

                replayable++;
                residualSum += Math.Abs(residual);
                residualCount++;
            }


            // **把这次标注变成契约要求的样本**（`PlanSample` 在此之前零生产者）。
            // 只统计能产出样本的条数——它是"完整教师元数据"是否真的落地的证据。
            var samplesProduced = 0;
            for (var index = 0; index < produced; index++)
            {
                if (!labels[index].IsUsable)
                    continue;

                var sample = PlanTeacher.ToSample(
                    kernel, samples[index], labels[index],
                    samples[index].NowMs + step.HorizonMs, stageLimits.NodeBudget);
                if (sample.IsFeasible)
                    samplesProduced++;
            }

            // **"含目标"必须是量出来的，不能回显我自己传进去的开关。**
            //
            // 上一版这里印 `targeted={(requireTarget ? "required" : "free")}`——
            // 那是把入参原样打回，与"方案里到底有没有带目标动作"毫无关系。
            // 一个恒真的读数会让这条退出条件永远看起来是达成的，而它什么都没测。
            //
            // 现在数**教师产出的轨迹里**带目标动作的条数：`targeted` 是"有几条轨迹
            // 至少打了一发带目标动作"，`targetedSteps` 是这些轨迹里带目标动作的总步数。
            var targeted = 0;
            var targetedSteps = 0;
            for (var index = 0; index < produced; index++)
            {
                var label = labels[index];
                if (!label.CanBeReplayed)
                    continue;

                var steps = 0;
                foreach (var planned in label.Trajectory)
                {
                    if (planned.IsAdvance || planned.Action.IsWait)
                        continue;
                    // **`IsEnemy` 而不是"有目标"**：每个技能都有目标，自我 buff 的目标是自己。
                    // 判"有目标"会把这半条退出条件变成恒真。
                    if (planned.Action.Target.IsEnemy)
                        steps++;
                }

                if (steps == 0)
                    continue;
                targeted++;
                targetedSteps += steps;
            }

            var meanResidual = residualCount > 0 ? residualSum / residualCount : float.NaN;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"stage {step.Stage,-22} horizon={step.HorizonMs,6} maxActions={step.MaxActions,3} " +
                $"labels={produced} usable={usable} proven={proven} replayable={replayable} terminal={terminalLabels} truncated={truncatedLabels} term={terminationKinds} injected={injected} samples={samplesProduced} targeted={targeted} targetedSteps={targetedSteps} targetedSource={targetedSource} seedObligations={seedObligations} " +
                $"meanResidual={(float.IsNaN(meanResidual) ? "n/a" : meanResidual.ToString("0.###", CultureInfo.InvariantCulture))}"));

            if (!step.RequiresProvenOptimum)
                continue;

            // 课程说"这一格可验证"就必须**真的**可验证。
            // 只打印不判定会让这句话退化成注释。
            var directlyProven = PlanOracle.Solve(
                kernel, seed, seed.NowMs + step.HorizonMs, stageLimits, candidateBuffer).OptimalityProven;
            if (directlyProven)
            {
                verifiedStages++;
                continue;
            }

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  GATE: stage {step.Stage} claims verifiability but the oracle could not prove it"));
            unverifiedClaims++;
        }

        // 对账：短视界下参照解与 oracle 的差距。
        var reconcileHorizon = PlanCurriculum.Step(PlanCurriculumStage.MinimalVerifiable).HorizonMs;
        var sampled = new PlannerState[4];
        var sampledCount = new PlanStateSampler(kernel, seed: 11).Sample(seed, 60_000, 4, 6, sampled);
        var report = PlanReconciler.Run(
            kernel, sampled.AsSpan(0, sampledCount), reconcileHorizon, limits,
            candidateBuffer, PlanGreedyReferenceSolver.Instance);

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"reconcile starts={report.StartCount} comparable={report.ComparableCount} " +
            $"meanGap={(float.IsNaN(report.MeanGap) ? "n/a" : report.MeanGap.ToString("0.###", CultureInfo.InvariantCulture))} " +
            $"referenceBeatsOracle={report.ReferenceBeatsOracle}"));

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"verified-stages={verifiedStages} unverified-claims={unverifiedClaims}"));

        if (unverifiedClaims > 0)
            return FailGate("a curriculum stage claims verifiability that the oracle could not deliver");

        if (report.ReferenceBeatsOracle > 0)
            return FailGate("the reference solver beat a proven optimum, which means the two sides disagree on reward");

        Console.WriteLine("teacher-labels: pass");
        return ExitOk;
    }

    /// <summary>
    /// 在一个内置小问题上跑 oracle，并复核**手算的最优值**。
    ///
    /// <para>
    /// 手算：GCD 2500 ms、视界 5000 ms、potency 100、窗口 <c>[2500, 5000)</c> 内 ×2。
    /// t=0 打一发得 100，t=2500 打一发得 200，t=5000 到视界 → 合计 <b>300</b>。
    /// 与测试工程里的 `OracleFindsWindowedOptimum` 是同一个手算值：两处一致才说明内核没有分叉。
    /// </para>
    /// </summary>
    private static int RunOracleSelfTest(string[] args)
    {
        if (args.Length > 1)
            return Fail($"oracle-selftest takes no arguments (got '{args[1]}')");

        const float expectedOptimum = 300f;
        var kernel = new SelfTestKernel();
        var start = kernel.CreateStart();
        Span<PlanAction> buffer = stackalloc PlanAction[16];

        var result = PlanOracle.Solve(kernel, start, 5_000, PlanOracleLimits.Small, buffer);

        Console.WriteLine($"status: {result.Status}");
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"cumulative-reward: {result.Reward.CumulativeReward:F4}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"expanded-nodes: {result.Statistics.ExpandedNodes}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"budget-reached: {result.Statistics.BudgetReached}"));
        // oracle 的"最优性已证"必须显式印出来：自检的价值就在于它是一次**可证**最优的复核，
        // 而不是"搜出个数看着对"。这两个字段任一为假，下面的 delta 比较就只是在比两个数。
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"cap-reached: {result.OracleStatistics.CapReached}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"optimality-proven: {result.OptimalityProven}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"hand-computed-optimum: {expectedOptimum:F4}"));

        var validation = result.Validate();
        if (validation is not null)
        {
            Console.Error.WriteLine($"result self-check failed: {validation}");
            return ExitGateFailed;
        }

        if (result.Status != PlanResultStatus.Feasible)
        {
            Console.Error.WriteLine("expected a feasible result");
            return ExitGateFailed;
        }

        // 没有最优性证明的自检没有意义：那个数可能只是"目前最好"，与手算值相等也可能是巧合。
        if (!result.OptimalityProven)
        {
            Console.Error.WriteLine("oracle did not prove optimality on the self-test problem");
            return ExitGateFailed;
        }

        var delta = Math.Abs(result.Reward.CumulativeReward - expectedOptimum);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"delta: {delta:F6}"));
        if (delta > 1e-3f)
        {
            Console.Error.WriteLine("oracle disagrees with the hand-computed optimum");
            return ExitGateFailed;
        }

        Console.WriteLine("oracle-selftest: pass");
        return ExitOk;
    }

    // ── 产物头的四个哈希 ────────────────────────────────────────────────
    //
    // **它们是"这次跑用的到底是什么"的凭据，不是装饰。** 每个都由对应的**真实事实**拼成：
    // 事实表的内容、模型相关的读数、策略的名字。凭空写一个常量会让版本门变成仪式——
    // 永远相同，永远通过，永远什么也拦不住。

    // 事实表哈希：动作条数与全部动作 id 的规范串。
    private static string FactsHashOf()
    {
        var builder = new System.Text.StringBuilder();
        foreach (var spec in BardActionTable.Actions)
            builder.Append(spec.ActionId).Append(':').Append(spec.Key).Append(';');
        return Sha256(builder.ToString());
    }

    // 机制哈希：定视界下起手状态的量谱与资源读数（机制变了它就会变）。
    private static string MechanicsHashOf(IPlanningKernel kernel)
    {
        var probe = ((BardPlanningKernel)kernel).CreateStart();
        var builder = new System.Text.StringBuilder();
        builder.Append("gcd=").Append(probe.GcdDurationMs)
            .Append(";hp=").Append(probe.Hp)
            .Append(";mp=").Append(probe.Mp)
            .Append(";gauges=").Append(probe.GaugeSlotCount);
        return Sha256(builder.ToString());
    }

    // 模型哈希：这次产出的标签规模与 V 的量级（标签口径变了它就会变）。
    private static string ModelHashOf(int labelCount, float value) =>
        Sha256(string.Create(CultureInfo.InvariantCulture, $"labels={labelCount};v={value:F4}"));

    // 策略哈希：策略名 + schema（换策略必须换哈希）。
    private static string PolicyHashOf(string policyName) =>
        Sha256($"{policyName};{PlannerArtifactHeader.CurrentSchema};{PlannerArtifactHeader.CurrentVersion}");

    private static string Sha256(string value) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(value)));

    /// <summary>
    /// **sealed test**：一次性、冻结后的评估。
    ///
    /// <para>
    /// 契约要求 sealed "冻结，只在门槛冻结后跑；不得参与任何候选接受与重复调参"。
    /// 这条规则的**机制**是"只跑一次"，所以本命令第一件事不是评估，而是
    /// 问 <see cref="PlanSealedGate"/>：这次还能不能跑。凭据落在
    /// `artifacts/planner/sealed-run.json`，写前拒载、写后不可静默覆盖。
    /// </para>
    /// <para>
    /// 案例集与 `explore` 的课程评测**同一套**（只跑 oracle 能自证最优的格），
    /// 因为那正是契约 §3.3 冻结的适用域。其余格记为 `Untested`，不进分子也不进分母。
    /// </para>
    /// </summary>
    /// <summary>
    /// **重规划缓存与触发**的可复现读数（计划 §9.1）。
    ///
    /// <para>
    /// 它回答的是"不每帧重算"到底省了多少：跑 <paramref name="frames"/> 帧，
    /// 其中版本一直不变，统计真正重算了几次。一个"每帧都算"的实现会是
    /// `replans=frames keeps=0`，而正确实现应当只有冷启动那一次。
    /// </para>
    /// <para>
    /// 同时报告**陈旧方案**那一档是否生效：把中间一帧的方案人为改成非法首个动作，
    /// 观察它是否被 `StalePlan` 而不是"版本没变"所拦下。
    /// </para>
    /// </summary>
    /// <summary>
    /// **重规划触发的可复现读数**（计划 §9.1）。
    ///
    /// <para>
    /// <b>它测的是触发判定，不是执行回路。</b> 这一点必须写在最前面，因为第一版
    /// 把它当成了"200 帧执行"的证明：那一版既不推进时钟也不执行任何步，
    /// 于是 `IsUsableAt` 恒真、`replans=1 keeps=199` 是**按构造保证的**——
    /// 评审实测：把方案换成恒空，读数一字不变且照样通过。
    /// </para>
    /// <para>
    /// 我试过把它改成真实执行回路（推进时间 → 执行游标处的步 → 推进游标），
    /// 但没有成功：缓存里的方案是**以 `now=0` 为锚的扁平步数组**，而重规划会产出
    /// 一条**重新从第 0 步开始**的新方案，两者在时间上不可组合。
    /// 每次补丁（加游标、加 `AlignTo`、把"推进到过去"当已完成）都只是把失败
    /// 往后挪一步，没有消除它。那说明需要一次设计决策，而不是一次修补：
    /// 方案要么**按绝对时刻锚定**，要么**只在安全边界换方案**。
    /// </para>
    /// <para>
    /// 所以本命令现在只声称它真的能证明的事：**版本四元组不变时，触发器不会每帧要求重算**。
    /// 执行回路与"缓存交出的方案能否被执行"仍未验证，属 P5 第 1 项未完成的部分。
    /// </para>
    /// </summary>
    /// <summary>
    /// **真实单帧性能基准**（P5 第 3 项）：p50/p95/p99/最大值 + 每决策分配。
    ///
    /// <para>
    /// 报**分位数而不是平均**：实时性的问题是尾部。一次决策平均 3ms、
    /// 但每 100 帧有一次 30ms，那一帧就会漏窗口，而平均值完全看不出来。
    /// </para>
    /// <para>
    /// **场景**按该项要求覆盖"多目标"与"机制密集"：单目标基线、双目标、
    /// 以及带时间轴事件的机制密集起点。每个场景各跑固定轮数并给分布。
    /// 起点来自 `PlanEnvironmentStarts`，与课程评测共用同一批环境定义，
    /// 避免"基准测的环境与实际规划的环境不是一回事"。
    /// </para>
    /// <para>
    /// **它不声称达标**：计划 §12.3 说在线预算与超预算容忍率要**在发布验收前冻结**，
    /// 而那些值至今未冻结。所以本命令只报读数，不判 pass/fail——
    /// 用一个还没冻结的门槛去判"通过"，正是本仓反复禁止的形状。
    /// </para>
    /// </summary>
    /// <summary>在可达状态上拟合一个线性 V（一次性训练成本，bench 不把它计入每帧读数）。</summary>
    private static PlanLinearValue FitLinearValue(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        Span<PlanAction> candidateBuffer)
    {
        var reachable = new PlannerState[512];
        var reachCount = PlanCoverage.EnumerateReachable(
            kernel, [state], depth: 3, reachable, default, candidateBuffer, out _);

        var window = horizonMs - state.NowMs;
        var features = new List<float[]>();
        var targets = new List<float>();
        for (var index = 0; index < reachCount; index++)
        {
            var sample = reachable[index];
            var sampleHorizon = sample.NowMs + window;
            var target = BardExactValue.ReturnToGo(
                kernel, sample, sampleHorizon, PlanOracleLimits.Small, candidateBuffer);
            if (float.IsNaN(target))
                continue;
            features.Add(PlanLinearValue.FeaturesOf(sample, sampleHorizon));
            targets.Add(target);
        }

        return PlanLinearValue.Fit(features.ToArray(), targets.ToArray());
    }

    /// <summary>
    /// **异常演练读数**（P5 第 4 项）：晚到、提交失败、状态滞后、控制变化、模型拒载。
    ///
    /// <para>
    /// 它跑五种场景，各自断言**被识别为哪一种**、**该采取哪个处置**，
    /// 以及"五种同时出现时只报最靠前的那个"。
    /// </para>
    /// <para>
    /// **它不假装模拟了世界。** 这些是判定层的演练：输入是"世界现在什么样"的如实上报，
    /// 输出是"因此该做什么"。真正的实机演练（`OnlinePlanner`/`ExecutionBridge`）还不存在，
    /// 所以本命令只覆盖**判定**这一层，命令会如实印出这一点。
    /// </para>
    /// </summary>
    private static int RunDrills(string[] args)
    {
        if (args.Length > 1)
            return Fail($"drills takes no arguments (got '{args[1]}')");

        var normal = new PlanDrillObservation(
            ObservedAtMs: 1_000, NowMs: 1_000, AllowedLagMs: 100,
            ActionArrivedLate: false, SubmissionRejected: false,
            ControlChangedSincePlan: false, ModelLoadRefused: false);

        (PlanDrillKind Expected, PlanDrillObservation Observation)[] scenarios =
        [
            (PlanDrillKind.None, normal),
            (PlanDrillKind.LateArrival, normal with { ActionArrivedLate = true }),
            (PlanDrillKind.SubmissionFailed, normal with { SubmissionRejected = true }),
            (PlanDrillKind.StateLag, normal with { NowMs = 1_500 }),
            (PlanDrillKind.ControlChanged, normal with { ControlChangedSincePlan = true }),
            (PlanDrillKind.ModelRefused, normal with { ModelLoadRefused = true })
        ];

        var failures = 0;
        foreach (var (expected, observation) in scenarios)
        {
            var actual = PlanDrill.Classify(observation);
            var response = PlanDrill.ResponseOf(actual);
            var ok = actual == expected;
            if (!ok)
                failures++;

            Console.WriteLine(
                $"  drill: {PlanDrill.Describe(expected),-20} classified={PlanDrill.Describe(actual),-20} "
                + $"response={response} ok={ok}");
        }

        // 五种同时出现：只报最靠前的那一个（模型拒载）。
        var allAtOnce = normal with
        {
            ActionArrivedLate = true, SubmissionRejected = true,
            ControlChangedSincePlan = true, ModelLoadRefused = true, NowMs = 5_000
        };
        var worst = PlanDrill.Classify(allAtOnce);
        var worstOk = worst == PlanDrillKind.ModelRefused;
        if (!worstOk)
            failures++;

        Console.WriteLine(
            $"drills: scenarios={scenarios.Length} allAtOnce={PlanDrill.Describe(worst)} "
            + $"failures={failures.ToString(CultureInfo.InvariantCulture)} "
            + "scope=classification-only liveDrills=absent");

        // **误判条数是测量结果，不是用法错。** 与 `sealed` 的 verdict 同一类：
        // 它描述的是被测对象不合格，而 `Fail`（退出码 2）在工具 AGENTS.md 里专指
        // "用法或数据文件错"。原先走 `Fail` 会让"演练分类错了"与"命令行打错了"
        // 在退出码上不可分，脚本无法只重跑前者。
        return failures == 0 ? ExitOk : FailGate($"drills: {failures} scenario(s) misclassified");
    }

    /// <summary>
    /// **开发训练冒烟**（计划 §4.2 第 5–6 条 / 验收 7）：采样状态 → 用完整回报标签 → 拟合 → 落盘 bundle。
    ///
    /// <para>
    /// 它落在 <c>WP-Teacher-dev</c> 这一层：产物<b>未认证</b>，<c>source=dev-uncertified</c>、
    /// <c>dirtySnapshot=true</c>，报告行里也写着 <c>uncertified</c>。不得用它替代外部保真认证，
    /// 也不得据此声称 Top20 收益。
    /// </para>
    /// <para>
    /// <b>两个装置上的要求，写在这里因为它们是这条命令能不能产出任何样本的前提：</b>
    /// </para>
    /// <list type="number">
    /// <item><description>
    /// <b>真实战斗终点必须落在采样起点之后一个视界以内。</b> 完整回报标签的定义是
    /// "从被标注状态走到真实终局"，而 <c>PlanCurriculum</c> 的视界是 600–20 000。
    /// 若把 <c>BardPlanningKernel(60_000)</c> 当固定终点、又不改采样起点，那么
    /// <c>Termination</c> 恒为 <c>HorizonReached</c> ⇒ <b>一条完整回报都产不出来</b>。
    /// 这里按阶段把每个起点的 <c>CombatEndMs</c> 钉在"起点 + 本阶段视界"，
    /// 让这一段窗口真的覆盖战斗终点。这不是把搜索视界冒充终点：终点是**给定并标注到**的，
    /// 换视界会同时换终点，而"换终点算不算同一个问题"由标签自己的 `Termination` 回答。
    /// </description></item>
    /// <item><description>
    /// <b>节点预算要显式给小。</b> <c>Small</c> 的 500 000 节点在真实诗人域上单次标注就要
    /// 数十秒（六阶段 × N 起点会跑成小时级）。开发冒烟要的是"整条链路跑通且标签是完整回报"，
    /// 不是"标签最优"；预算小只会让 <c>Confidence</c> 停在 <c>BudgetLimited</c>，
    /// <b>不影响</b> <c>Termination</c> 与 <c>ReturnToGo</c> 的可读性。
    /// </description></item>
    /// </list>
    /// <para>
    /// <b>训练样本只收完整回报标签。</b> 截断标签（预算/上限/视界截止）首版不进训练
    /// ——计划 §4.2 第 3 条——但条数与原因要报出来，否则"用了多少数据"无法复核。
    /// 这条规则的唯一实现是 <c>label.IsValueEstimate</c>，而它现在判的是
    /// <b>终止档</b>而不是"尾项非零"（验收 5 改的就是这件事）。
    /// </para>
    /// <para>
    /// **落盘前必须过装载器**：拿 <c>Inspect</c> 的判据把刚导出的 bundle 自己验一遍。
    /// 不验的话"导出的东西装不回去"要等到有人真去装载时才发现，而那时它已经在磁盘上了。
    /// </para>
    /// </summary>
    private static int RunTrainModel(string[] args)
    {
        var starts = 4;
        var budget = 20_000;
        var scenarios = 0;
        string? outPath = null;
        for (var index = 1; index < args.Length; index++)
        {
            if (args[index] is "--scenarios" && index + 1 < args.Length)
            {
                if (!int.TryParse(args[++index], NumberStyles.Integer, CultureInfo.InvariantCulture, out scenarios) || scenarios < 0)
                    return Fail($"--scenarios needs a non-negative integer, got '{args[index]}'");

                continue;
            }

            if (args[index] is "--starts" && index + 1 < args.Length)
            {
                if (!int.TryParse(args[++index], NumberStyles.Integer, CultureInfo.InvariantCulture, out starts) || starts <= 0)
                    return Fail($"--starts needs a positive integer, got '{args[index]}'");

                continue;
            }

            if (args[index] is "--budget" && index + 1 < args.Length)
            {
                if (!int.TryParse(args[++index], NumberStyles.Integer, CultureInfo.InvariantCulture, out budget) || budget <= 0)
                    return Fail($"--budget needs a positive integer, got '{args[index]}'");

                continue;
            }

            if (args[index] is "--out" && index + 1 < args.Length)
            {
                outPath = args[++index];
                continue;
            }

            return Fail($"train-model: unknown option '{args[index]}'");
        }

        var output = outPath ?? Path.Combine("artifacts", "planner", "plan-model.dev.bundle.json");

        // 终点定在 60 000，但**每段窗口的终点跟着起点走**（见方法注释第 1 条）。
        var kernel = new BardPlanningKernel(60_000);
        var root = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref root, PlanTargetId.For(7UL, 1));

        var features = new float[PlanFeatures.Count];
        var mask = new byte[PlanFeatures.MaskBytes];
        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
        var samples = new PlannerState[8];
        var labels = new PlanTeacherLabel[8];
        var examples = new List<PlanTrainingExample>(capacity: 256);
        var truncated = 0;
        var unreadable = 0;
        var perStage = new List<string>(capacity: 64);

        // **场景种子是"世界线编号"，不是随机数。** 这一批状态共用同一组种子，
        // 于是"换一个起点"与"换一批运气"是两件事（配对比较）。
        // `--scenarios 0` 表示不枚举，退回 `floor(n·p)` 求积。
        var seeds = new ulong[scenarios];
        for (var index = 0; index < scenarios; index++)
            seeds[index] = (ulong)(index + 1);
        var rolloutTotal = 0L;
        var varianceSamples = 0;
        var varianceSum = 0d;

        foreach (var step in PlanCurriculum.Steps)
        {
            // `Small` 的 500 000 节点是"自证最优"档的预算；开发冒烟不需要自证，
            // 按 `--budget` 给。预算小只会让 `Confidence` 停在 `BudgetLimited`，
            // 不影响 `Termination` 与 `ReturnToGo` 的可读性。
            var stageLimits = PlanCurriculum.LimitsFor(step, PlanOracleLimits.Small with { NodeBudget = budget });
            for (var start = 0; start < starts; start++)
            {
                // 每个起点注入对应的机制面，并让采样器走一段——起点不同，标签才覆盖不同局面。
                var staged = root;
                PlanCurriculum.ApplyMechanicSurface(step.Stage, ref staged);
                var sampler = new PlanStateSampler(kernel, seed: 7UL);
                var walked = sampler.Walk(staged, step.HorizonMs, 1 + start);
                var count = sampler.Sample(walked, step.HorizonMs, 8, 4, samples);
                if (count <= 0)
                    continue;

                // **把战斗终点钉在本段窗口的末端**：`LabelAll` 收的是相对视界，
                // 于是每个起点的终点 = `states[i].NowMs + step.HorizonMs`。
                // 只有让终点落进窗口，`Termination` 才可能是 `CombatEnded`；
                // 否则每一条都会被判 `HorizonReached`，一条完整回报都产不出来。
                for (var index = 0; index < count; index++)
                    samples[index].CombatEndMs = samples[index].NowMs + step.HorizonMs;

                var produced = PlanTeacher.LabelAllScenarios(
                    kernel, samples.AsSpan(0, count), step.HorizonMs, stageLimits, candidateBuffer, labels, seeds);

                var stageTerminal = 0;
                for (var index = 0; index < produced; index++)
                {
                    var label = labels[index];
                    if (!label.IsUsable)
                    {
                        unreadable++;
                        continue;
                    }

                    // **方差要报出来，不能被均值静默掉。** 场景枚举的全部价值就在这里：
                    // 同一道题在不同世界线下给出 0 与 100 的差别，是"这个局面有多看运气"，
                    // 而不是噪声。`RolloutCount > 1` 时它必然可读（单条按定义是 NaN）。
                    if (label.RolloutCount > 0)
                        rolloutTotal += label.RolloutCount;
                    if (!float.IsNaN(label.ReturnToGoVariance))
                    {
                        varianceSamples++;
                        varianceSum += label.ReturnToGoVariance;
                    }

                    if (!label.IsValueEstimate)
                    {
                        truncated++;
                        continue;
                    }

                    stageTerminal++;

                    // 视界用**标签自己的**那个：`LabelAll` 收的是相对量，这里要与它一致。
                    PlanFeatures.Write(samples[index], samples[index].NowMs + step.HorizonMs, features, mask);

                    // episode 键要让"同一段游走里的相邻状态"落在同一侧，否则验证集里全是
                    // 训练集邻居，验证损失会明显偏乐观。这里用「阶段 + 起点」当分组：
                    // 同一个起点散出来的 8 个状态是同一次游走，天然相关。
                    examples.Add(new PlanTrainingExample(
                        (float[])features.Clone(),
                        label.ReturnToGo,
                        $"stage{(int)step.Stage}-start{start:00}"));
                }

                perStage.Add($"{step.Stage}/s{start:00}:terminal={stageTerminal}/{produced}");
            }
        }

        Console.WriteLine(
            $"train-model: examples={examples.Count} truncated={truncated} unreadable={unreadable} "
            + $"starts={starts} budget={budget} stages={PlanCurriculum.Steps.Length} scenarios={scenarios}");

        // **场景口径必须留在读数里。** 均值分与它的方差是两件事：方差可读的样本数少于
        // 样本数，说明"这条读数是单世界线猜的"，而不是"这个局面很稳定"。
        if (scenarios > 0)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"train-model: rollouts={rolloutTotal} varianceKnown={varianceSamples} "
                + $"meanVariance={(varianceSamples == 0 ? 0d : varianceSum / varianceSamples):G6}"));
        }

        // **每个起点都印出来**：一条完整回报都没产出的阶段，问题在装置（终点没落进窗口、
        // 预算太小），而"聚合总数"看不出是哪一种。
        foreach (var line in perStage)
            Console.WriteLine($"  train-model: {line}");

        if (examples.Count < 16)
        {
            return FailGate(
                $"train-model: only {examples.Count} complete-return example(s); need at least 16 to split three ways "
                + "(a stage with terminal=0 produced no complete return — check that the combat end lands inside its window)");
        }

        PlanTrainingReport report;
        try
        {
            report = PlanMlpTrainer.Train(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(examples));
        }
        catch (ArgumentException error)
        {
            return Fail($"train-model: {error.Message}");
        }

        var factsHash = FactsHashOf();
        var mechanicsHash = MechanicsHashOf(kernel);
        var bundle = PlanMlpTrainer.ToBundle(report, factsHash, mechanicsHash);

        // **先验再写。** 装载器是"这份 bundle 能不能用"的唯一判据，导出侧自己再写一套
        // 只会出现两套判据；直接借它。
        var environment = new PlanModelLoadEnvironment(factsHash, mechanicsHash);
        var verdict = PlanModelBundleLoader.Inspect(bundle, environment);
        if (!verdict.IsAccepted)
        {
            return FailGate(
                $"train-model: the exported bundle would be refused ({verdict.Rejection}: {verdict.Detail})");
        }

        // 走一遍真实装载：`Inspect` 只对账黄金向量，`Load` 还会把模型真正建出来。
        _ = PlanModelBundleLoader.Load(bundle, environment);
        PlanModelBundleSerializer.Save(bundle, output);

        // **重载一遍再报读数**：落盘的那份才是交付物，内存里那份不是。
        var reloaded = PlanModelBundleSerializer.LoadFile(output);
        var model = PlanModelBundleLoader.Load(reloaded, environment);
        var probe = examples[0].Features;
        var drift = Math.Abs(model.Evaluate(probe) - report.Predict(probe));

        Console.WriteLine($"train-model: {report.Describe()}");
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"train-model: split={report.TrainCount}/{report.ValidationCount}/{report.SealedCount} "
            + $"bestEpoch={report.BestEpoch} epochs={report.EpochsRun} "
            + $"trainMSE={report.TrainLoss:G6} validationMSE={report.ValidationLoss:G6} "
            + $"targetScale={report.TargetScale:G6}"));
        Console.WriteLine(
            $"train-model: out={output} bundleHash={reloaded.Hash} reloadDrift={drift:G3} "
            + "certification=none scope=development-only");

        if (!(drift <= 1e-4f))
            return FailGate($"train-model: the reloaded bundle drifts {drift:G6} from the trained model");

        // **每个集合至少要两条。** 一条的话"验证损失"只是那一条的误差，样本方差无处可算，
        // 而它读起来与"验证过了"完全同形。这在本装置上很容易触发：划分按 episode 键哈希分桶，
        // 只有十几个 episode 时桶分配可以极度倾斜（实测 `--starts 6` 得到 8/1/7）。
        // 所以这不是"数据太少"的软提示，而是**读数会撒谎**的硬条件。
        if (report.TrainCount < 2 || report.ValidationCount < 2 || report.SealedCount < 2)
        {
            return FailGate(
                $"train-model: the split came out {report.TrainCount}/{report.ValidationCount}/{report.SealedCount}; "
                + "every bucket needs at least two episodes or its loss is a single sample dressed up as a measurement "
                + "(raise --starts to add episodes)");
        }

        return ExitOk;
    }


    private static int RunBench(string[] args)
    {
        var rounds = 100;
        if (args.Length == 3 && args[1] == "--rounds"
            && !int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out rounds))
        {
            return Fail($"bench: --rounds needs an integer (got '{args[2]}')");
        }

        if (rounds < 20 || rounds > 2000)
            return Fail("bench: --rounds must be between 20 and 2000");

        var kernel = new BardPlanningKernel(60_000);
        var baseline = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref baseline, PlanTargetId.For(7UL, 1));
        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];

        // **必须用拟合的线性 V，不能用常数估值器。**
        //
        // 上一版量的是 `static (_, _) => 0f`——常数估值器，于是 `f = accumulated`，
        // **完全不走估值路径**。而线上跑的一定是拟合模型，所以那个读数系统性低估了真实代价。
        // 评审实测：换成拟合 V 后 p50 4.0→7.5ms、分配 1852→7469 KiB（约 2× 与 4×）。
        // 一个"成本更低"的假读数比没有读数更危险——它会让预算决策建立在错的数上。
        //
        // 各场景各自拟合一次（视界相同、环境不同）。
        //
        // **"机制密集"曾经做不到**：`LatePhase` 只设 `Phase = 2`，`PlanEnvironmentStarts`
        // 没有时间轴参数、bench 也从不填 `TimelineEvents`，所以"覆盖机制密集场景"那句话
        // 在上一版**不成立**。现在 `MechanismDense` 族会写四条时间轴事件，而事件已有两个
        // 真实消费者（`BardEventSchedule` 报成事件、`IsLegal` 用可攻击区间否决），
        // 于是这一族**能**改变搜索行为——是否真改变了由 `timelineEvents`/`nodes` 读数回答。
        PlanEnvironmentFamily[] scenarios =
        [
            PlanEnvironmentFamily.SingleTargetBaseline,
            PlanEnvironmentFamily.TwoEnemies,
            PlanEnvironmentFamily.LatePhase,
            PlanEnvironmentFamily.MechanismDense
        ];

        foreach (var family in scenarios)
        {
            var state = PlanEnvironmentStarts.Make(
                family, baseline, PlanTargetId.For(8UL, 1), baseline.NowMs + 1_000);
            var horizon = state.NowMs + 1_800;

            var samples = new double[rounds];
            var allocatedTotal = 0L;

            // 预热：第一轮包含 JIT 与静态初始化，计进去会把 p99 抬高一个数量级，
            // **在该场景上拟合一个线性 V**（一次性训练成本，不计入每帧读数）。
            // 用常数估值器量的数会系统性低估真实代价——线上跑的一定是拟合模型。
            var value = FitLinearValue(kernel, state, horizon, candidateBuffer);

            // 而那与"稳态每帧多慢"无关。
            _ = PlanValueInducedSearch.Run(
                kernel, state, horizon, nodeBudget: 60, maxDepth: 12,
                (s, h) => value.ValueOf(s, h), candidateBuffer);

            for (var round = 0; round < rounds; round++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                var result = PlanValueInducedSearch.Run(
                    kernel, state, horizon, nodeBudget: 60, maxDepth: 12,
                (s, h) => value.ValueOf(s, h), candidateBuffer);
                watch.Stop();
                allocatedTotal += GC.GetAllocatedBytesForCurrentThread() - before;

                if (result.StepCount <= 0)
                    return FailGate($"bench: {family} produced no plan at node budget 60");

                samples[round] = watch.Elapsed.TotalMicroseconds;
            }

            var distribution = PlanLatencySampler.Summarize(
                samples, (double)allocatedTotal / rounds);

            // **把"这一族到底有没有改变搜索"变成读数，而不是注释里的断言。**
            //
            // 上一版三族的分配读数 7.30/7.32/7.30 MiB 几乎逐位相同，那不是三份覆盖率证据，
            // 是同一份读数量了三遍。现在每族额外印出时间轴条数、展开节点数与方案步数：
            // 机制密集族若与基线在这些量上也相同，那它同样只是基线的副本，读数会直接说出来。
            var probe = PlanValueInducedSearch.Run(
                kernel, state, horizon, nodeBudget: 60, maxDepth: 12,
                (s, h) => value.ValueOf(s, h), candidateBuffer);
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"bench: scenario={family} {distribution.Describe()} "
                + $"timelineEvents={state.TimelineEventCount} "
                + $"steps={probe.StepCount} score={probe.Score:F2}"));
        }

        // **如实标注未判定的部分**：门槛未冻结，所以这里没有 pass/fail。
        Console.WriteLine(
            "bench: verdict=reported-only budgetNotFrozen=true "
            + "reason=plan-12.3-requires-freezing-online-budget-before-acceptance");

        return ExitOk;
    }

    /// <summary>
    /// **真实 200 帧执行回路**：缓存的一条方案被逐帧执行，世界按内核推演的结果前进。
    ///
    /// <para>
    /// 旧版本只跑触发器判定：循环体**从不改变 `state`**，所以 `keeps` 恒为 `frames - 1`，
    /// "触发器省下了工作"这句话是恒真的，与执行回路毫无关系。本版本把
    /// <see cref="PlanExecutionLoop"/> 接进来，读数是**执行了多少步**、重算了几次、
    /// 跳过了几个已经过去的推进步。
    /// </para>
    /// <para>
    /// <b>世界怎么前进</b>：这里没有真实战斗，所以"世界"就是内核本身——回路执行出的下一步状态
    /// 直接成为下一帧的起点。这是一次**开环推演**，不是与真实战斗对账；它证明的是
    /// "回路能在时间上连续跑通并持续推进"，不证明方案在真实战斗里仍是最优。
    /// 后者的门是 §3.1 的 sealed 测试，不是这条命令。
    /// </para>
    /// </summary>
    private static int RunReplan(string[] args)
    {
        var frames = 200;
        var staleAfterMs = 5_000L;
        var requireCoverage = false;

        for (var index = 1; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--frames":
                    if (index + 1 >= args.Length
                        || !int.TryParse(args[index + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out frames))
                    {
                        var given = index + 1 < args.Length ? args[index + 1] : "<missing>";
                        return Fail($"replan: --frames needs an integer (got '{given}')");
                    }

                    index++;
                    break;

                // **把"诊断"与"门"分开。** 见下面覆盖那一段的注释：
                // 帧数小时这一位走不到，那不是缺陷；但"走不到也算过"是。
                case "--require-coverage":
                    requireCoverage = true;
                    break;

                default:
                    return Fail($"replan: unknown option '{args[index]}'");
            }
        }

        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
        var cache = new PlanReplanCache();
        var loop = new PlanExecutionLoop(kernel, cache, staleAfterMs);

        var state = start;
        var versions = state.Versions;

        var replans = 0;
        var keeps = 0;
        var executedActions = 0;
        var executedAdvances = 0;
        var waitingFrames = 0;
        var drillFrames = 0;
        var lastReason = PlanReplanReason.VersionsUnchanged;

        // 两处**注入**的观测，用来在真实回路上走一遍演练处置：
        // 中间一帧给一份"比现在旧 2 秒、允许 100ms"的观测 ⇒ `Reobserve`；
        // 后面一帧给一次控制面变化 ⇒ `DiscardPlanAndReplan`。
        // 它们必须是**注入**而不是等世界自己产生：这个开环世界没有观测延迟，也没有玩家。
        var staleFrame = frames / 3;
        var controlFrame = (frames * 2) / 3;
        var reobserves = 0;
        var controlDiscards = 0;

        // **第三处注入：一次真实的版本变化。**
        //
        // 评审指出（M4）：`versions` 从头到尾没有重新赋值，于是 `PlanReplanTrigger` 里
        // 逐分量比对的 Model/Constraint/Environment/State 四维在这个命令里**永远不变**，
        // "触发器在连续帧之间省下搜索"只验证了 stale 计时与方案可用性两个分量。
        //
        // 修法**不能**写成 `versions = state.Versions`：`PlannerState.AdvanceTo` 每次都
        // 递增 `StateVersion`，而这个世界每帧都在推进时间，于是缓存键每帧都变、
        // 缓存永不命中——那正是当初实测到并修掉的那个缺陷（读数会显示"触发器工作正常"）。
        // 世界声明的版本必须由**世界**给出，不能从活状态里读。
        //
        // 所以这里刻意在某一帧声明一次约束变化。它是注入的（这个开环世界没有约束来源），
        // 但它走的是**真实**的判定路径：`PlanReplanTrigger.Evaluate` 逐分量比对后
        // 判 `ConstraintsChanged`，观测名为 `VersionDriven` 的重算次数。
        var versionFrame = frames / 6;
        var versionReplans = 0;

        // **第四处注入：一次"搜索没证完"的方案。**
        //
        // 为什么必须注入：其余帧用 `new FakeClock()`（`MicrosecondsPerRead = 0`）⇒ 时钟永不推进
        // ⇒ 每次搜索都跑成 `Exhausted`。于是"方案是暂定的"这一档**在真实读数里永远走不到**，
        // 新加的可观测性会变成又一个"看起来在那里"的分支。
        //
        // 注入的方式**不伪造标签**：第 `provisionalReplan` 次重算换成 `MicrosecondsPerRead = 100`
        // 的时钟，让 `PlanDeadline.After(clock, 1_000_000)` 在约一万次读取后真的到期，
        // `isConclusive` 仍然直接取自 `plan.IsComplete`。这与真实预算下的情形同形——
        // 实测视界 1800 ms 要展开 217717 个节点才可能穷尽，远超一帧预算，
        // 所以生产路径上"搜不完"本来就是常态，这里只是把它放到确定的那一次上以便断言。
        //
        // **为什么是 3。** 默认 200 帧跑出 55 次重算，所以第 3 次必然落在中段：
        // 前面已有两次重算把回路跑起来（第 1 次是冷启动），后面还有足够帧数去执行那份方案。
        // 取 1 会让"暂定方案"正好撞上冷启动那一帧（那时还没有任何可执行的步），
        // 取接近末尾的值会让注入之后没有帧去执行它。**它还要求重算至少发生 3 次**——
        // 跑得太短的帧数根本走不到注入点，那种情况由下面第 ⑦ 组门分开报（见那里的三种情形）。
        var provisionalReplan = 3;
        var conclusivePlans = 0;
        var provisionalPlans = 0;
        // 暂定方案里一共有多少步。用来区分"注入了但那份方案是空的（无法执行）"
        // 与"注入了、方案有步、却一帧都没执行"——两者的处置完全不同。
        var provisionalPlanSteps = 0;
        // **从报告位上数**，而不是只看回路的累计读数。
        //
        // 这两个计数器存在的理由就是评审那次变异：把 `StepAdvance` 报告里的 `IsConclusive`
        // 改成常量 `false`，回路累计数不受影响（它记的是 `RecordConclusion` 那一处），
        // 于是 CLI 读数与退出码**逐位不变**。也就是说原来的门只证明了
        // "`entry.IsConclusive` → 计数器"，完全没证明 "`entry.IsConclusive` → 报告"，
        // 而后者才是"结论过缓存边界"的本体。现在两条路都有判据。
        var reportConclusive = 0;
        var reportProvisional = 0;

        for (var frame = 0; frame < frames; frame++)
        {
            // 世界在这一帧声明了一次新的约束版本。（只发生一次，且不可回退。）
            if (frame == versionFrame)
                versions = versions.WithNextConstraints();

            var observation = default(PlanDrillObservation);
            if (frame == staleFrame)
            {
                observation = new PlanDrillObservation(
                    ObservedAtMs: state.NowMs - 2_000, NowMs: state.NowMs, AllowedLagMs: 100,
                    ActionArrivedLate: false, SubmissionRejected: false,
                    ControlChangedSincePlan: false, ModelLoadRefused: false);
            }
            else if (frame == controlFrame)
            {
                observation = new PlanDrillObservation(
                    ObservedAtMs: state.NowMs, NowMs: state.NowMs, AllowedLagMs: 0,
                    ActionArrivedLate: false, SubmissionRejected: false,
                    ControlChangedSincePlan: true, ModelLoadRefused: false);
            }

            // 这是开环推演：`state` 就是这个世界，上一帧回路推演出的下一状态就是这一帧的起点。
            var report = loop.Step(state, versions, out var next, in observation);

            if (report.NeedsReobserve)
            {
                // 这一帧什么都没做，等调用方重读。**不计成一次重算**——见下面的断言。
                reobserves++;
                if (report.Drill != PlanDrillKind.None)
                    drillFrames++;
                continue;
            }

            if (report.NeedsPlan)
            {
                replans++;
                lastReason = report.ReplanReason;
                if (report.ReplanReason.IsVersionDriven())
                    versionReplans++;
                if (report.Drill != PlanDrillKind.None)
                    drillFrames++;
                if (report.Drill == PlanDrillKind.ControlChanged)
                    controlDiscards++;

                // **视界只覆盖几步。** 这条命令要证明的是"回路能在时间上连续跑通"，
                // 不是"方案覆盖得够久"。写大了会让每次搜索爆炸（实测 4 000 ms 直接跑不完），
                // 而写小了只是让重算更频繁——判据因此用"保留帧多于重算帧"，不用绝对次数。
                var horizon = state.NowMs + 1_800;

                // **结论档必须带过缓存边界。** 在此之前 `plan.StopReason` 与 `plan.IsIncumbent`
                // 在这一行就被丢掉了，于是执行方只能把"缓存里有条目"读成"我们知道最优方案"。
                // 注入点为什么选第 `provisionalReplan` 次重算、时钟为什么换成会走的那个，
                // 见上面"第四处注入"那一段——这里只做，不重复理由。
                var plan = replans == provisionalReplan
                    ? PlanDeadlineSearch.Run(
                        kernel, state, horizon,
                        PlanDeadline.After(new FakeClock { MicrosecondsPerRead = 100 }, 1_000_000),
                        maxDepth: 24, static (_, _) => 0f, candidateBuffer)
                    : PlanDeadlineSearch.Run(
                        kernel, state, horizon,
                        PlanDeadline.After(new FakeClock(), 1_000_000), maxDepth: 24,
                        static (_, _) => 0f, candidateBuffer);

                if (plan.IsComplete)
                    conclusivePlans++;
                else
                {
                    provisionalPlans++;
                    provisionalPlanSteps += plan.StepCount;
                }

                cache.Store(new PlanCacheEntry(
                    versions, plan.Steps, state.NowMs, horizon, plan.Score)
                {
                    IsConclusive = plan.IsComplete,
                });
                continue;
            }

            keeps++;
            if (report.Outcome == PlanLoopOutcome.ExecutedAction)
                executedActions++;
            else if (report.Outcome == PlanLoopOutcome.ExecutedAdvance)
                executedAdvances++;
            else if (report.IsWaiting)
                waitingFrames++;

            // 从**报告位**上再数一遍。与 `loop.ConclusiveExecutions`/`ProvisionalExecutions`
            // 走的是同一批帧，但取的是报告里那个布尔而不是回路的累计数——
            // 两条路各自独立，任何一条断了都会让下面的守恒断言变红。
            if (report.Executed)
            {
                if (report.IsConclusive)
                    reportConclusive++;
                else
                    reportProvisional++;
            }

            // 世界前进到回路推演出的下一状态。`Waiting` 档不改变状态，下一帧再问。
            state = next;
        }

        var replansText = replans.ToString(CultureInfo.InvariantCulture);
        var keepsText = keeps.ToString(CultureInfo.InvariantCulture);
        var framesText = frames.ToString(CultureInfo.InvariantCulture);
        var staleText = staleAfterMs.ToString(CultureInfo.InvariantCulture);
        var actionsText = executedActions.ToString(CultureInfo.InvariantCulture);
        var advancesText = executedAdvances.ToString(CultureInfo.InvariantCulture);
        var skippedText = loop.SkippedAdvances.ToString(CultureInfo.InvariantCulture);
        var waitingText = waitingFrames.ToString(CultureInfo.InvariantCulture);
        var drillText = drillFrames.ToString(CultureInfo.InvariantCulture);
        var nowText = state.NowMs.ToString(CultureInfo.InvariantCulture);
        var reobserveText = reobserves.ToString(CultureInfo.InvariantCulture);
        var discardText = controlDiscards.ToString(CultureInfo.InvariantCulture);
        var versionText = versionReplans.ToString(CultureInfo.InvariantCulture);
        var conclusiveText = loop.ConclusiveExecutions.ToString(CultureInfo.InvariantCulture);
        var provisionalText = loop.ProvisionalExecutions.ToString(CultureInfo.InvariantCulture);
        var conclusivePlansText = conclusivePlans.ToString(CultureInfo.InvariantCulture);
        var provisionalPlansText = provisionalPlans.ToString(CultureInfo.InvariantCulture);
        var reportConclusiveText = reportConclusive.ToString(CultureInfo.InvariantCulture);
        var reportProvisionalText = reportProvisional.ToString(CultureInfo.InvariantCulture);
        // **这一格不能无条件印 "carried-both-ways"。** 评审实测：`--frames 5` 那一次
        // `executedProvisional=0`，这一行仍然印 `carried-both-ways` —— 一次**通过**的运行
        // 里写下了它没做到的事。那正是这次提交要修的那类不诚实，只是换了个位置。
        // 现在它由实际读数算出，与下面那几档说明共用同一个判据。
        var conclusionText =
            loop.ProvisionalExecutions == 0 || loop.ConclusiveExecutions == 0
                ? "carried-one-way"
                : "carried-both-ways";

        Console.WriteLine(
            $"replan: frames={framesText} replans={replansText} keeps={keepsText} "
            + $"executedActions={actionsText} executedAdvances={advancesText} "
            + $"waitingFrames={waitingText} skippedAdvances={skippedText} drills={drillText} "
            + $"reobserves={reobserveText} controlDiscards={discardText} versionReplans={versionText} "
            + $"executedConclusive={conclusiveText} executedProvisional={provisionalText} "
            + $"plansConclusive={conclusivePlansText} plansProvisional={provisionalPlansText} "
            + $"reportedConclusive={reportConclusiveText} reportedProvisional={reportProvisionalText} "
            + $"endNowMs={nowText} lastReason={lastReason.Describe()} staleAfterMs={staleText} "
            + $"scope=execution-loop world=open-loop drills=driven conclusions={conclusionText}");

        // **这几条是本命令真的证明的事**，都不是恒真句：
        // ① 执行过动作步 —— 回路真的在推进行动，不只是空转；
        // ② 执行过推进步 与 时间真的前进 —— 机制边界真的被走过去了；
        // ③ 保留帧多于重算帧 —— 触发器在连续帧之间确实省下了搜索；
        // ④ 两处注入的演练观测各走了一遍自己的处置 —— 判定层不再只是查表。
        // ⑤ 版本变化这一维真的进过判定 —— 否则"逐分量比对"只有一半被走过。
        // ⑥ **结论档真的过了缓存边界**，两条路各查一遍（见下）。
        //
        // ⑥ 的判据必须区分三种情形，否则它是一个**随 `--frames` 单调性都不成立**的假门：
        //    独立评审实测 `--frames 5/6/10/12/15` 全 exit 1，其中 15 的
        //    `plansProvisional=1` 证明注入真的发生了、时钟真的到期，
        //    只是那份方案没被执行到。原来的报文把"夹具太短"说成"机制没接线"。
        //
        //    (a) 注入根本没发生（重算不足 `provisionalReplan` 次）⇒ **夹具太短**；
        //    (b) 注入了，但那份方案一步都没有（`StepCount == 0`）⇒ 没有东西可执行；
        //    (c) 注入了、方案有步、却一帧都没执行到 ⇒ 这一帧数下**没走到**。
        //
        //    **三种都是"这一位在本次运行里未被行使"，不是代码缺陷**，所以都只印一行说明、
        //    不判失败。把它们判成失败的错误在于：`--frames` 是诊断旋钮，短程运行本来就
        //    覆盖不到这条路径，而退出码"随帧数 1→0→1→1→1→0 非单调"本身就是假失败的证据。
        //
        //    真正会让这一位**失败**的是下面两条守恒判据（报告位 vs 累计数、
        //    报告位之和 vs 执行帧数）——它们在任何帧数下都必须成立，断掉就是接线错了。
        //    而"两种方案都被执行过"这条**覆盖声明**不是恒真的，所以它不在这里判：
        //    要靠 `--require-coverage` 显式要求（CI 与验收用后者，调参用前者）。
        if (provisionalPlans == 0)
        {
            Console.WriteLine(
                "replan: note=conclusion-flag-unexercised reason=no-provisional-plan-injected "
                + $"replans={replansText} provisionalReplan=3 "
                + "(run more frames to reach the injected provisional plan)");
        }
        else if (provisionalPlanSteps == 0)
        {
            Console.WriteLine(
                "replan: note=conclusion-flag-unexercised reason=provisional-plan-had-no-steps");
        }
        else if (loop.ProvisionalExecutions == 0)
        {
            Console.WriteLine(
                "replan: note=conclusion-flag-unexercised reason=injected-but-not-executed "
                + $"provisionalPlanSteps={provisionalPlanSteps.ToString(CultureInfo.InvariantCulture)} "
                + "(this frame count never reaches the injected plan)");
        }
        else if (loop.ConclusiveExecutions == 0)
        {
            Console.WriteLine(
                "replan: note=conclusion-flag-half-exercised reason=no-conclusive-plan-executed");
        }
        else
        {
            Console.WriteLine("replan: conclusion-flag=exercised-both-arms");
        }

        // **`--require-coverage`：把上面那句说明变成门。**
        //
        // 评审指出的第二条 must-fix：上一版写"只有 exercised-both-arms 才算证明"，
        // 但那句话只是一行 `Console.WriteLine`——`--frames 5` 在
        // `executedProvisional=0` 的情况下照样 exit 0。声明与执行不符。
        //
        // 为什么不默认开：`--frames` 是诊断旋钮，短程运行走不到这条路径**不是缺陷**，
        // 把它判成失败就是上一版那个"假失败"（评审实测 5/6/10/12/15 全 exit 1）。
        // 所以给它一个独立的开关：默认只印说明，显式要求覆盖时才判失败。
        // CI 与验收要的是后者，调参时是前者。
        if (requireCoverage && (loop.ProvisionalExecutions == 0 || loop.ConclusiveExecutions == 0))
        {
            return FailGate(
                "replan: --require-coverage was requested but this run never executed both kinds of plan "
                + $"({conclusiveText} conclusive, {provisionalText} provisional executions), "
                + "so the conclusion flag was not carried across the cache boundary in both directions");
        }

        // **报告位与累计数必须一致。** 这一条是评审那次变异的直接产物：
        // 把 `StepAdvance` 报告里的 `IsConclusive` 改成常量 `false` 时，
        // 累计数不受影响（它记的是 `RecordConclusion`），于是 CLI 读数与退出码逐位不变。
        // 现在两边都数，任何一处接线断掉都会让这条变红。
        if (reportConclusive != loop.ConclusiveExecutions || reportProvisional != loop.ProvisionalExecutions)
        {
            return FailGate(
                "replan: the conclusion reported on each frame disagrees with the running counters "
                + $"({reportConclusiveText} vs {conclusiveText} conclusive, "
                + $"{reportProvisionalText} vs {provisionalText} provisional), "
                + "so one of the two wirings of the flag is broken");
        }

        if (reportConclusive + reportProvisional != executedActions + executedAdvances)
        {
            return FailGate(
                "replan: every executed frame must carry exactly one conclusion, "
                + $"but {reportConclusiveText} + {reportProvisionalText} != "
                + $"{(executedActions + executedAdvances).ToString(CultureInfo.InvariantCulture)}");
        }

        // ③ 的守恒式：**触发器必须真的省下工作**。这条对短程运行**不成立**——
        //    5 帧里只有 2 次重算、2 次保留，那个比例说明不了任何事，因为每次重算之间
        //    根本没有足够的帧去命中缓存。判据因此只在帧数够长时才下：
        //    这不是把门放宽，而是把"这句话只在什么条件下有意义"写在判据里，
        //    短程运行时下面那行 note 会明说它没有被断言过。
        if (frames >= 50)
        {
            if (keeps <= replans)
            {
                return FailGate(
                    "replan: the trigger is not saving work, "
                    + $"{replansText} replans vs {keepsText} keeps over {framesText} frames");
            }
        }
        else
        {
            Console.WriteLine(
                "replan: note=keep-ratio-not-asserted "
                + $"frames={framesText} (the trigger-saving claim needs at least 50 frames)");
        }

        if (versionReplans == 0)
        {
            return FailGate(
                "replan: the injected constraint-version change produced no version-driven replan, "
                + "so the per-component comparison is unexercised");
        }

        if (executedActions == 0)
            return FailGate("replan: the loop never executed an action step, so the execution path is unproven");

        if (executedAdvances == 0)
            return FailGate("replan: the loop never executed an advance step, so event alignment is unproven");

        if (state.NowMs <= start.NowMs)
            return FailGate("replan: the loop never advanced time, so advances are not reaching the state");

        if (reobserves == 0)
        {
            return FailGate(
                "replan: the injected stale observation was not answered with a reobserve, "
                + "so the state-lag response never ran on the loop");
        }

        if (controlDiscards == 0)
        {
            return FailGate(
                "replan: the injected control change did not discard and replan, "
                + "so the control-change response never ran on the loop");
        }

        return ExitOk;
    }

    private static int RunSealed(string[] args)
    {
        // `sealed [--rerun <reason> --supersedes <artifactHash>]`。没有参数 = 首次运行口径。
        //
        // **重跑必须指名它取代的是哪一份产物**，而且那个哈希要与磁盘上那条记录逐字相等。
        // 这道机械条件的意义在于：它让"删掉记录重跑"做不到——删掉之后就没有哈希可填了。
        // 于是唯一的重跑方式留下了一条可审计的链：旧哈希 → 新记录。
        //
        // **哈希必须由人从旧记录里抄过来，不能由本程序从磁盘读出来填。**
        // 旧写法是 `prior?.ArtifactHash ?? string.Empty`——操作者只要敲
        // `sealed --rerun "任意理由"`，哈希就由程序自动补齐，于是
        // `PlanSealedGate.Decision.RerunSupersedesMismatch` 那一档**永远命中不了**。
        // 而 `PlanSealedGate` 类注释把"必须先读过旧记录"立成了机械可查的条件
        // （`src/AEAssist.ACR.Shared/Planning/PlanSealedGate.cs:138-148`），
        // 自动填充恰好把那句话变成空话：删文件仍做不到，但"不读旧记录"轻易就做到了。
        // 现在要求操作者显式给 `--supersedes`，传错了走 mismatch 档。
        string? rerunReason = null;
        string? supersedesHash = null;
        if (args.Length > 1)
        {
            if (args.Length != 5 || args[1] != "--rerun" || args[3] != "--supersedes")
            {
                return Fail(
                    "sealed takes either no arguments or " +
                    "--rerun <reason> --supersedes <artifactHash> " +
                    $"(got {args.Length - 1} argument(s)); the superseded hash must be copied " +
                    "from the existing record, not derived by this tool");
            }

            rerunReason = args[2];
            supersedesHash = args[4];
        }

        var recordPath = Path.Combine("artifacts", "planner", "sealed-run.json");
        var prior = ReadSealedRecord(recordPath);
        var decision = PlanSealedGate.Evaluate(prior, null);
        var rerunRequest = rerunReason is null
            ? (PlanSealedGate.RerunRequest?)null
            : new PlanSealedGate.RerunRequest(rerunReason, supersedesHash ?? string.Empty);
        if (rerunRequest is not null)
            decision = PlanSealedGate.Evaluate(prior, rerunRequest);

        // **先问能不能跑，再动手。** 顺序反了就等于"跑完再拒绝"，那时结果已经看见了。
        if (!PlanSealedGate.IsAllowed(decision))
        {
            var refusal = PlanSealedGate.DescribeRefusal(prior, rerunRequest) ?? "sealed refused";
            return FailGate($"sealed: {refusal}");
        }

        if (decision == PlanSealedGate.Decision.DeliberateRerunAllowed)
            Console.WriteLine($"sealed: rerun allowed, supersedes artifact={prior!.Value.ArtifactHash} reason={rerunReason}");

        var kernel = new BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref seed, PlanTargetId.For(7UL, 1));

        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
        PlanCurriculumStage[] frozenStages =
        [
            PlanCurriculumStage.MinimalVerifiable,
            PlanCurriculumStage.BasicMechanics
        ];

        var readings = PlanCurriculumInduction.Run(
            kernel, seed, startsPerStage: 8, induceNodeBudget: 60, maxDepth: 12, candidateBuffer, frozenStages);

        var withinBound = true;
        var measured = 0;
        foreach (var stage in frozenStages)
        {
            var reading = readings[(int)stage];
            var meanText = float.IsNaN(reading.MeanGap)
                ? "NaN"
                : reading.MeanGap.ToString("F1", CultureInfo.InvariantCulture);
            var worstText = float.IsNaN(reading.WorstGap)
                ? "NaN"
                : reading.WorstGap.ToString("F1", CultureInfo.InvariantCulture);
            Console.WriteLine(
                $"  sealed: {reading.Stage} comparable={reading.ComparableCount}/{reading.Starts.Length} "
                + $"distinctStarts={reading.DistinctStartCount} meanGap={meanText} worstGap={worstText}");

            if (reading.ComparableCount <= 0 || float.IsNaN(reading.MeanGap) || reading.WorstGap > 200f)
                withinBound = false;
            else
                measured++;
        }

        var verdict = measured == 0 ? "untested-only" : withinBound ? "pass" : "fail";
        var meanOfMeans = frozenStages
            .Select(stage => readings[(int)stage].MeanGap)
            .Where(gap => !float.IsNaN(gap))
            .DefaultIfEmpty(float.NaN)
            .Average();
        var worstOfWorst = frozenStages
            .Select(stage => readings[(int)stage].WorstGap)
            .Where(gap => !float.IsNaN(gap))
            .DefaultIfEmpty(float.NaN)
            .Max();

        Console.WriteLine(
            $"sealed: stages={frozenStages.Length}/{PlanCurriculum.Steps.Length} measured={measured} "
            + $"meanGap={(float.IsNaN(meanOfMeans) ? "NaN" : meanOfMeans.ToString("F1", CultureInfo.InvariantCulture))} "
            + $"worstGap={(float.IsNaN(worstOfWorst) ? "NaN" : worstOfWorst.ToString("F1", CultureInfo.InvariantCulture))} "
            + $"verdict={verdict} frozenBound=200 "
            + $"coverage=shortHorizonOnly stagesWithoutGap={PlanCurriculum.Steps.Length - frozenStages.Length}");


        // **§3.2 承诺"拟合成本必须与搜索成本并列出现"，这里兑现它。**
        //
        // 拟合是**一次性训练成本**：每格在可达状态上各解一次已证最优 V 当标签，
        // 而"搜索成本"是每次决策付的（60 节点 + 数百次 O(1) 估值调用）。
        // 不并列打印，"60 个节点"就会被读成从零开始的全部代价——那正是上一轮
        // 把 oracle 估值的搜索误读成"8 个节点达到最优"的同一个形状。
        var fitLabelCount = 0;
        foreach (var stage in frozenStages)
            fitLabelCount += readings[(int)stage].FitFromProvenLabels + readings[(int)stage].FitFromTeacherLabels;

        Console.WriteLine(
            $"sealed: fitLabels={fitLabelCount} fitSolves={fitLabelCount} "
            + "fitCost=oneOffTraining searchCost=perDecision "
            + "note=fitSolves are full oracle solves and dominate total cost");
        var record = new PlanSealedRunRecord(
            RanAtUtc: DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            FrozenOn: "2026-10-29",
            // **这里原来写的是 `Sha256(string.Join(",", frozenStages))`——哈希的是阶段名。**
            //
            // 那是一根钉子钉在空气里：阶段名是常量，于是这个"产物哈希"在任何一次运行、
            // 任何一份模型、任何一套事实表下都完全相同。它长得像凭据，什么也没钉住。
            // 这正是"用同名对象填空列"的老形状：`ArtifactHash` 这一栏存在、有值、
            // 非空、能过 `IsComplete`，而它声称固定的东西一件也没固定。
            //
            // 现在用真正的产物头：事实表 / 机制 / 模型 / 策略四个哈希，
            // 与 `explore` 走的是同一套 `FactsHashOf`/`MechanicsHashOf`/`ModelHashOf`/`PolicyHashOf`，
            // 所以"sealed 用的是哪份产物"与"部署门认的是哪份产物"是同一个口径。
            ArtifactHash: PlannerArtifactHeader.Create(
                FactsHashOf(),
                MechanicsHashOf(kernel),
                ModelHashOf(fitLabelCount, float.IsNaN(meanOfMeans) ? float.NaN : meanOfMeans),
                PolicyHashOf("sealed-curriculum")).ComputeSelfHash(),
            Stages: string.Join(",", frozenStages.Select(stage => stage.ToString())),
            StartsPerStage: 8,
            MeanGap: float.IsNaN(meanOfMeans) ? "NaN" : meanOfMeans.ToString("F1", CultureInfo.InvariantCulture),
            WorstGap: float.IsNaN(worstOfWorst) ? "NaN" : worstOfWorst.ToString("F1", CultureInfo.InvariantCulture),
            Verdict: verdict)
        {
            // 首次运行两栏都留空；刻意重跑则两栏都填——理由来自命令行，被取代的哈希来自旧记录。
            Reason = rerunReason ?? string.Empty,
            Supersedes = rerunReason is null ? string.Empty : prior?.ArtifactHash ?? string.Empty
        };

        // 重跑时旧记录已存在，必须允许覆盖；首次运行反之，防止并发首跑互相覆盖。
        WriteSealedRecord(recordPath, record, overwrite: rerunReason is not null);
        Console.WriteLine($"sealed: record written to {recordPath}");

        // **verdict != pass 是门失败，不是用法错。** 这条曾走 `Fail`（2），
        // 于是"sealed 没通过"与"参数写错"同码；当时唯一让缺陷不可见的原因
        // 是磁盘上那份记录的 verdict 恰好是 `pass`。改走 `FailGate`（1）。
        return verdict == "pass" ? ExitOk : FailGate($"sealed: verdict={verdict}");
    }

    // 读凭据；文件不存在返回 null（"没跑过"），内容坏掉抛（不静默当成没跑过）。
    private static PlanSealedRunRecord? ReadSealedRecord(string path)
    {
        if (!File.Exists(path))
            return null;

        var text = File.ReadAllText(path);
        // **坏掉的凭据不能被读成"没跑过"**——那等于给了一次免费重跑。
        var record = System.Text.Json.JsonSerializer.Deserialize<PlanSealedRunRecord>(text);
        return record;
    }

    // 写凭据：先写 .tmp 再 Move，避免半写文件被当成完整记录。
    //
    // `overwrite` 只在**刻意重跑**时为真：首次运行必须用 `overwrite: false`，
    // 否则两个并发的首次运行会互相覆盖，而"只跑一次"就不成立了。
    // 重跑时旧记录本来就在，`overwrite: false` 会在跑完、读数已经打印之后
    // 抛 IOException——那是"看见了结果却没留下凭据"的最坏形状。
    //
    // **落盘字段逐个列出，不用 `Serialize(record)`**：`System.Text.Json` 会序列化
    // get-only 属性，于是一份凭据里会混进 `IsComplete` / `IsDeliberateRerun` /
    // `IsSelfConsistent` 三个**派生**值。它们是读的时候现算的，不是被记录下来的事实，
    // 却和真正的字段长得一样——审计时无法分辨"这条记录声明自己完整"与"这条记录确实完整"。
    // 凭据文件里只该有人填过或程序测定过的字段。
    private static void WriteSealedRecord(string path, PlanSealedRunRecord record, bool overwrite)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var persisted = new
        {
            record.RanAtUtc,
            record.FrozenOn,
            record.ArtifactHash,
            record.Stages,
            record.StartsPerStage,
            record.MeanGap,
            record.WorstGap,
            record.Verdict,
            record.Reason,
            record.Supersedes
        };

        var temp = path + ".tmp";
        File.WriteAllText(temp, System.Text.Json.JsonSerializer.Serialize(persisted));
        File.Move(temp, path, overwrite);
    }

    /// <summary>用法错误：参数不认、数据文件读不了。退出码 2。</summary>
    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        Console.Error.WriteLine("try '--help'");
        return ExitUsage;
    }

    /// <summary>
    /// **门失败**：命令照常跑完了，是被测的性质没达标。退出码 1。
    ///
    /// <para>
    /// 与 <see cref="Fail"/> 分开是有理由的：工具自己的 <c>AGENTS.md</c> 写着
    /// "0 过、1 门失败、2 用法或数据文件错"。以前两者共用一个 `Fail`，
    /// 于是 `replan --frames 5` 打印的是"2 次重算对 2 次保留，触发器没省下工作"
    /// 这种**门失败**，却报成退出码 2（用法错）。CI 与人都无法区分"这个性质没达到"
    /// 与"我参数打错了"，而这两件事的处置完全相反。
    /// </para>
    /// </summary>
    private static int FailGate(string message)
    {
        Console.Error.WriteLine(message);
        return ExitGateFailed;
    }

    /// <summary>
    /// 自检用的玩具机制：一个 GCD 动作，potency 100，在 <c>[2500, 5000)</c> 内 ×2。
    /// 它刻意与测试工程里的 `ToyKernel` 同构（但独立实现），这样"两处算出一致"才有意义。
    /// </summary>
    private sealed class SelfTestKernel : IPlanningKernel
    {
        private const int ActionId = 1;
        private const long GcdMs = 2_500;

        public PlannerState CreateStart()
        {
            var state = default(PlannerState);
            state.NowMs = 0;
            state.GcdDurationMs = GcdMs;
            state.Hp = 100_000;
            state.MaxHp = 100_000;
            state.CombatEndMs = 5_000;
            return state;
        }

        public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
        {
            if (action.IsWait)
            {
                if (action.WaitUntilMs <= state.NowMs || action.WaitUntilMs > 5_000)
                {
                    reason = "wait moves outside the horizon";
                    return false;
                }

                reason = null;
                return true;
            }

            if (state.GcdRemainingMs > 0)
            {
                reason = "gcd is not ready";
                return false;
            }

            reason = null;
            return true;
        }

        public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
        {
            truncated = false;
            var count = 0;
            var attack = PlanAction.Of(ActionId, PlanActionKind.Gcd, PlanTarget.Self);
            if (IsLegal(state, attack, out _))
            {
                if (count < destination.Length)
                    destination[count++] = attack;
                else
                    truncated = true;
            }

            Span<PlanWaitInstant> instants = stackalloc PlanWaitInstant[4];
            var instantCount = 0;
            if (state.GcdRemainingMs > 0)
                instants[instantCount++] = PlanWaitInstant.At(state.NowMs + state.GcdRemainingMs, PlanWaitReason.NextReadiness);
            if (state.NowMs < 2_500)
                instants[instantCount++] = PlanWaitInstant.At(2_500, PlanWaitReason.TransitionBoundary);

            Span<PlanAction> waits = stackalloc PlanAction[PlanCapacity.WaitCandidates];
            Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];
            var waitCandidates = PlanWaitGenerator.Generate(state.NowMs, 5_000, instants[..instantCount], waits, reasons);
            // 等待生成器自报的截断同样要往外传：否则"等待被丢掉"与"本来没有等待"同形。
            truncated |= waitCandidates.Truncated;
            for (var index = 0; index < waitCandidates.Count; index++)
            {
                if (count >= destination.Length)
                {
                    truncated = true;
                    break;
                }

                destination[count++] = waits[index];
            }

            return count;
        }

        public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
        {
            nextState = state;
            effectiveAtMs = state.NowMs;

            if (action.IsWait)
            {
                nextState.AdvanceTo(action.WaitUntilMs);
                return true;
            }

            // GCD 动作在 NowMs 生效，下一格在 NowMs + GcdMs 打开；推进到那一刻时 GCD 已经就绪，
            // 所以剩余量为 0（这与测试工程里的 ToyKernel 同一口径）。
            nextState.AdvanceTo(state.NowMs + GcdMs);
            nextState.GcdRemainingMs = 0;
            return true;
        }

        public float RewardOfTransition(in PlannerState before, in PlanAction action, in PlannerState after, long fromMs, long toMs)
        {
            if (action.IsWait)
                return 0f;
            return toMs >= 2_500 && toMs < 5_000 ? 200f : 100f;
        }

        /// <summary>
        /// 搜索区间剩余部分的收益：走到视界的那一刻区间已经用尽，**确定的 0**；
        /// 没走到末端时本内核不估这段价值（返回 <c>NaN</c>，理由与 <see cref="EstimateTerminalValue"/> 同一段注释）。
        /// </summary>
        public float HorizonScore(in PlannerState state, long horizonMs) =>
            state.NowMs >= horizonMs ? 0f : float.NaN;

        public bool IsTerminal(in PlannerState state, long horizonMs) => state.NowMs >= horizonMs;

        public bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs)
        {
            var nextMs = Math.Min(horizonMs, state.NowMs + Math.Max(state.GcdRemainingMs, 0));
            nextState = state;
            nextState.AdvanceTo(nextMs);
            atMs = PlanEventOrder.Key(nextMs, PlanEventKind.GcdReady);
            return true;
        }

        /// <summary>
        /// 视界截断补偿：本内核里视界就是战斗结束（<see cref="CreateStart"/> 把 <c>CombatEndMs</c> 设成 5000），
        /// 所以末端之后**确实没有未来**，<c>0</c> 是确定的结论而不是"没算出来"。
        /// 若将来这个自检内核允许视界早于战斗结束，这里就必须改成真算，否则 0 会变成乐观的假话。
        /// </summary>
        public float EstimateTerminalValue(in PlannerState state, long horizonMs) =>
            state.NowMs >= horizonMs ? 0f : float.NaN;

        /// <summary>
        /// 训练标签 <c>ReturnToGo</c>：**本自检不算它**，返回 <see cref="float.NaN"/>（"算不出"）。
        ///
        /// <para>
        /// 这里曾经写过一个闭式替代量——"剩余槽位数 × 每发威力"——它恰好是契约
        /// （<c>docs/contracts/planner-v1.md</c> "收益与标签"）点名禁止的那类式子：它把窗口倍率整段漏掉，
        /// 于是标签系统性低估临近窗口的状态。契约对"算不出"的要求是**返回 NaN**，不是返回一个像样的近似。
        /// </para>
        /// <para>
        /// 为什么不在这里补一次真倒推：那需要在 CLI 里再抄一份带记忆表的倒推（<c>ToyKernel</c> 已经有一份，
        /// 且在测试工程里被断言着），两份实现迟早分叉，而分叉时没有任何断言看得见——正是这条禁令要防的形状。
        /// 本命令的职责是**链接验证**（共享内核在包 / 测试 / CLI 三处编的是同一份源码，且 oracle 在这里跑得出数），
        /// 不是产生训练标签；`oracle-selftest` 复核的是累计收益与手算最优值，不读这个字段。
        /// 标签的正确性由测试工程里 `ToyKernel` 的倒推与其 Bellman 断言承担。
        /// </para>
        /// </summary>
        public float EstimateReturnToGo(in PlannerState state, long horizonMs) => float.NaN;
    }

    /// <summary>
    /// **探索 / 轨迹改进 / 预算扫描 / 滚动标签**——把 P3 剩下那几个**零生产调用点**的类型接上。
    ///
    /// <para>
    /// 它们原本各自都有测试，但 <c>src/</c> + <c>tools/</c> 里**一个调用点都没有**：
    /// `PlanStateExplorer`、`PlanTrajectoryImprover`、`PlanBudgetScanner`、`PlanRollingTeacher`、
    /// `PlanIndependentReplay` 全是"类型存在、生产路径没有输入"。
    /// 那是本仓前几轮反复出现的缺陷形状——测试全绿，而功能在交付物上不存在。
    /// </para>
    /// <para>
    /// 这条命令把它们串成一条真实链路并各自**打印可复核的读数**：
    /// 探索覆盖率、轨迹改进前后分数、预算扫描的逐档 gap、滚动标签的逐段数值。
    /// 判据不是"跑完了"，而是每项都印出"变了多少"——全零的读数会被看见。
    /// </para>
    /// </summary>
    private static int RunExplore(string[] args)
    {
        var budget = PlanOracleLimits.Small.NodeBudget;
        for (var index = 1; index < args.Length; index++)
        {
            if (args[index] is "--budget" && index + 1 < args.Length)
            {
                if (!int.TryParse(args[++index], NumberStyles.Integer, CultureInfo.InvariantCulture, out budget) || budget <= 0)
                    return Fail($"--budget needs a positive integer, got '{args[index]}'");
                continue;
            }

            return Fail($"explore: unknown option '{args[index]}'");
        }

        var kernel = new BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref seed, PlanTargetId.For(7UL, 1));

        var candidateBuffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = PlanOracleLimits.Small with { NodeBudget = budget };
        var step = PlanCurriculum.Step(PlanCurriculumStage.FullCycle);
        var horizon = seed.NowMs + step.HorizonMs;

        // ① 状态探索：从一批种子出发，看**新状态**是否真的被生产出来。
        //
        // **种子必须带上义务面。** 第一次我直接从 `CreateStart` 采样，于是
        // `withObligations=0`、`coversAllSurfaces=False`——探索永远走不到"欠着义务"的状态，
        // 而那一面正是 P3 后三格要考的。义务由课程注入（不点名任何动作 id）。
        var explorationSeed = seed;
        PlanCurriculum.ApplyMechanicSurface(PlanCurriculumStage.Obligations, ref explorationSeed);

        var seeds = new PlannerState[4];
        var seedCount = new PlanStateSampler(kernel, seed: 11).Sample(explorationSeed, 60_000, 4, 4, seeds);
        if (seedCount <= 0)
            return FailGate("explore: the sampler produced no seed states");

        var explored = new PlannerState[64];
        var produced = PlanStateExplorer.Explore(
            kernel,
            seeds.AsSpan(0, seedCount),
            new long[] { horizon },
            horizon,
            maxStepsPerWalk: 6,
            randomSeed: 31,
            explored);

        var coverage = PlanStateExplorer.Measure(seedCount, explored.AsSpan(0, produced));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"explore: seeds={seedCount} produced={produced} attempted={coverage.Attempted} fresh={coverage.Fresh} " +
            $"withObligations={coverage.WithObligations} withTargets={coverage.WithTargets} " +
            $"freshness={coverage.Freshness:F3} coversAllSurfaces={coverage.CoversAllSurfaces}"));

        // ② 轨迹改进：从一个**被饿过的**基线出发，在几个切点上试着改得更好。
        //
        // **基线必须是一条弱轨迹，否则"改进"没有意义。** 实测（视界 12 000）：
        //   maxActions=2/3/4（任何预算）⇒ improvingCuts=0
        //   maxActions=6, budget=200/2000 ⇒ improvingCuts=1
        //   maxActions=6, budget=20000    ⇒ improvingCuts=0（基线已经够好，没得改）
        // 也就是说默认夹具下"改不动"是**正确行为**，不是功能缺失——
        // 一条已经饱和的最优轨迹不该被"改进"。要考改进就得给它改进空间。
        // **`MaxActions` 必须取课程给这一格的值（`LimitsFor`），不能直接用 `Small` 的。**
        // 上面那次 `improvedCuts=0` 的真正原因就是这个：`limits` 是
        // `PlanOracleLimits.Small with { NodeBudget = … }`，它的 `MaxActions` 是 `Small` 自己声明的，
        // 而不是 `FullCycle` 那一格的 6。实测同一起点同预算下 `MaxActions=6` ⇒ 有一个切点可改
        // （`918 -> 1378`），`MaxActions=4` ⇒ 一个都没有。
        var improveLimits = PlanCurriculum.LimitsFor(step, limits) with { NodeBudget = 2_000 };
        var label = PlanTeacher.Label(kernel, seed, horizon, improveLimits, candidateBuffer);
        if (!label.CanBeReplayed)
            return FailGate("explore: the teacher produced no replayable trajectory");

        var improvedCount = 0;
        var totalGain = 0f;
        // **`destination` 必须比轨迹本身宽，否则 `Improve` 静默返回"没改进"。**
        //
        // 这里踩过一次：原来给的是 `new PlanStep[label.Trajectory.Length]`，
        // 而改进后的轨迹可能比原轨迹长——缓冲装不下时 `Improve` 返回 `None`，
        // 于是读数显示 `improvedCuts=0`，与"这条轨迹已经最优"完全同形。
        // 实测同一起点同预算：缓冲 11 格 ⇒ 0 个可改切点；缓冲 64 格 ⇒ 1 个（`941 -> 1401`）。
        // **"装不下"与"没有改进"必须不同形**，所以这里给满宽缓冲。
        var improvedSteps = new PlanStep[PlanCapacity.CandidateActions];
        for (var cut = 1; cut < label.Trajectory.Length; cut++)
        {
            var improvement = PlanTrajectoryImprover.Improve(
                kernel, seed, label.Trajectory, cut, label.ReturnToGo, horizon, improveLimits,
                candidateBuffer, improvedSteps);
            if (!improvement.Improved)
                continue;
            improvedCount++;
            totalGain += improvement.After - improvement.Before;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  improve: cut={cut} before={improvement.Before:F2} after={improvement.After:F2} gain={improvement.After - improvement.Before:F2}"));
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"improve: baseline={label.ReturnToGo:F2} budget={improveLimits.NodeBudget} " +
            $"maxActions={improveLimits.MaxActions} improvedCuts={improvedCount} totalGain={totalGain:F2}"));

        // ②' **checkpoint 提速**：工作项第 6 条原话是"null-test 之后再用于**提速**"。
        //
        // null-test 早就有了（`SuffixReplayAgreesWithFullReplayOnTheRealDomain`），
        // 但"提速"这件事**从来没有被量过**——一个只做 null-test 不做加速的 checkpoint
        // 满足不了"再用于提速"。这里量它：同一段 suffix，从 checkpoint 起搜
        // 比从起点起搜少展开多少节点。
        //
        // 判据是**节点数之比**而不是墙钟：墙钟不可逐位复现（本 CLI 自己的约定），
        // 而节点数是确定性的。
        var checkpointIndex = label.Trajectory.Length / 2;
        if (checkpointIndex > 0)
        {
            // 从头搜：整条轨迹的视界。
            var fullSolve = PlanOracle.Solve(kernel, seed, horizon, improveLimits, candidateBuffer);

            // 从 checkpoint 起搜：先把前缀重放出来，再以那个状态为起点。
            // `TryReplayForImprovement` 收的是**整条 steps 跨度**（它不做截断），
            // 所以这里自己把前缀切片传进去。
            var prefix = label.Trajectory.AsSpan(0, checkpointIndex).ToArray();
            if (PlanCheckpoint.TryReplayForImprovement(
                    kernel, seed, prefix, horizon, out var checkpointState))
            {
                var suffixSolve = PlanOracle.Solve(kernel, checkpointState, horizon, improveLimits, candidateBuffer);
                var fullNodes = Math.Max(1, fullSolve.Statistics.ExpandedNodes);
                var suffixNodes = suffixSolve.Statistics.ExpandedNodes;
                var ratio = (float)suffixNodes / fullNodes;
                // **前缀重放本身也要算进成本。** 只报 suffix 的节点数会漏掉
                // "为了到达 checkpoint 已经付过的那部分"——那正是提速的代价。
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"checkpoint: index={checkpointIndex}/{label.Trajectory.Length} " +
                    $"fullNodes={fullNodes} suffixNodes={suffixNodes} " +
                    $"nodeRatio={ratio:F3} checkpointAtMs={checkpointState.NowMs}"));

                // **如实报告"没提速"。** 工作项第 6 条要求"null-test 之后再用于**提速**"，
                // 而实测在诗人域上 `nodeRatio ≈ 1.000`：从 checkpoint 起搜几乎不省节点。
                //
                // 原因不是 checkpoint 写错了，而是这件事**本来就不该省**：
                // checkpoint 只砍掉前缀那段**已有的轨迹**，可 oracle 仍要在
                // `[checkpoint, horizon]` 里重新穷举——而这一段的搜索树深度只少了前缀的步数，
                // 分支因子完全没变。前缀 5 步 × 域宽 33 ≈ 被砍掉的分支在总节点数里占比极小，
                // 因为节点数由**剩余视界的分支因子**主导。
                //
                // 所以"checkpoint 提速"在**穷举 oracle** 上不成立；它的价值在
                // `PlanTrajectoryImprover` 那条路径上——那里 checkpoint 省的是
                // "重新展开前缀"这件事本身，而不是省 oracle 的节点。
                // 这里不把 `nodeRatio≈1` 说成提速，也不因为它就判门失败：
                // 它是**已知的、有解释的负结果**，记录在案。
                if (ratio < 0.95f)
                {
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"checkpoint-speedup: measured ratio={ratio:F3} (checkpoint saves work)"));
                }
                else
                {
                    var ratioText = ratio.ToString("F3", CultureInfo.InvariantCulture);
                    Console.WriteLine(
                        $"checkpoint-speedup: none (ratio={ratioText}); exhaustive search re-enumerates the suffix, "
                        + "so truncating the prefix barely changes node count");
                }
            }
            else
            {
                // 重放失败不是"没有提速"——它是"没测到"，必须可区分。
                Console.WriteLine($"checkpoint: index={checkpointIndex} replay=false (speedup unmeasured)");
            }
        }


        // **必须用 oracle 能自证最优的那一格，而且种子要干净。**
        //
        // 两次空读数记录在这里，因为它们形状完全一样（都是 `comparable=0`、都被安静放过）：
        //   ① 用 `FullCycle`（视界 12 000）⇒ 三档全 `comparable=0`：
        //      那一格 oracle 在默认预算内拿不到"已证最优"（`teacher-labels` 里 `proven=0`）；
        //   ② 用带义务的种子 + `BasicMechanics` ⇒ 又是 `comparable=0`：
        //      义务让 oracle 在预算内证不出最优。
        // 所以这一项**单独采样一组干净种子**：每个测量用对它合适的夹具，
        // 而不是让一个夹具同时承担两件互相冲突的事（探索要义务面、证最优要干净域）。
        var sweepSeed = seed;
        var sweepSeeds = new PlannerState[4];
        var sweepSeedCount = new PlanStateSampler(kernel, seed: 11).Sample(sweepSeed, 60_000, 4, 4, sweepSeeds);
        if (sweepSeedCount <= 0)
            return FailGate("explore: the sweep sampler produced no seed states");

        var sweepStep = PlanCurriculum.Step(PlanCurriculumStage.BasicMechanics);

        // **预算必须从"真的约束搜索"的那一段跨到"装得下"的那一段。**
        //
        // 第三次空读数的原因：三档取 `budget/×4/×16`，而 `budget` 默认 500 000——
        // 三档全在阈值之上，于是 `meanGap` 三次相同、`comparable` 三次相同，
        // 一条平线。实测 `BasicMechanics`（h=1 800）的阈值区间：
        //   nodes=50/200/1 000/5 000/50 000 ⇒ comparable=0（**算不出**）
        //   nodes=500 000                  ⇒ comparable=1, gap=160
        // 所以要让低档落在阈值**之下**，才能测到"预算从不够到够"那一段的响应。
        var budgets = new[] { budget / 100, budget / 20, budget, budget * 4 };
        if (budgets[0] < 1)
            budgets[0] = 1;
        var points = new PlanBudgetPoint[budgets.Length];
        var sweep = PlanBudgetScanner.Run(
            kernel, sweepSeeds.AsSpan(0, sweepSeedCount), sweepStep.HorizonMs, budgets, sweepStep.MaxActions,
            candidateBuffer, new PlanGreedyReferenceSolver(), points);

        var sweepComparable = 0;
        for (var index = 0; index < sweep.Count; index++)
        {
            var point = sweep.Points[index];
            sweepComparable += point.Report.ComparableCount;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  budget: nodes={point.NodeBudget} comparable={point.Report.ComparableCount} meanGap={point.MeanGap:F2}"));
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"sweep: stage={sweepStep.Stage} comparableTotal={sweepComparable} " +
            $"monotone={sweep.ImprovesWithBudget} responds={sweep.RespondsToBudget}"));

        // ④' **真 V**：在小视域上 oracle 能自证最优时，那个已证最优值**就是** V。
        //
        // 这是 P4 的前置。在此之前 `EstimateReturnToGo` 对**所有**非末端状态返回 `NaN`，
        // 于是六格的 `IsValueEstimate` 全为假，标签只是"这条轨迹已经赚到的"。
        // 实测（`PlanOracleLimits.Small`，全部 `OptimalityProven`）：
        //   h=600 → 400.00，h=1200 → 660.00，h=1800 → 1040.00
        // 而 h≥2500 撞预算 ⇒ 证不出 ⇒ 仍是 `NaN`（如实报"算不出"，不编）。
        var exactValueHorizons = new long[] { 600, 1_200, 1_800 };
        foreach (var exactHorizon in exactValueHorizons)
        {
            var value = BardExactValue.ReturnToGo(
                kernel, seed, seed.NowMs + exactHorizon, PlanOracleLimits.Small, candidateBuffer);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  exactV: h={exactHorizon} value={value:F2}"));
        }

        // 大视域上必须仍是 NaN——"能算小视域"不等于"能算大视域"。
        var unprovable = BardExactValue.ReturnToGo(
            kernel, seed, seed.NowMs + step.HorizonMs, PlanOracleLimits.Small, candidateBuffer);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"exactV: provableHorizons={exactValueHorizons.Length} " +
            $"unprovableIsNaN={float.IsNaN(unprovable)} atStageHorizon={step.HorizonMs}"));


        // ③' **优势数据集 + 三向拆分**：把标签真的装进产物、过版本门、**按整场**拆开。
        //
        // 第一次实现踩了契约明令禁止的那个错：只标了**一个状态**的 33 个动作，
        // 然后用 `fight-{index % 8}` 当组键——于是"8 场战斗"其实是同一帧的 8 段切片，
        // **同一帧的相邻行被分进了 train 和 sealed**。那正是
        // "相邻帧随机拆开不算泛化"，而 CLI 还印出 `problem=none` 的绿色读数。
        //
        // 现在的做法：从多个**结构不同的状态**各标一遍，组键是那个状态的
        // 真实身份（`fight-{StateKey}`），所以组与组之间真的不同源。
        var advantageLabels = new List<PlanAdvantageLabel>();
        var fightKeys = new List<string>();
        // 标签帧只取小视域（可证 V），否则 NextValue 全 NaN。
        var labelHorizonMs = 1_200;

        // **缓冲要够大，否则枚举被静默截断。** 第一版用了
        // `PlanCapacity.CandidateActions`（64）当可达缓冲，而深度 3 的枚举实测有 65 个状态
        // ⇒ 只写进 64 个、`reachCount` 也是 64，**看起来正常**。
        // 枚举自己的 `truncated` 才是判据，所以这里显式检查它。
        var reachBuffer = new PlannerState[1024];
        var reachCount = PlanCoverage.EnumerateReachable(
            kernel, [seed], depth: 3, reachBuffer, default, candidateBuffer, out var reachTruncated);
        if (reachTruncated)
            return FailGate("explore: the reachable enumeration was truncated, so the label set would be incomplete");

        // **只取"还有真实动作可打"的状态当标签帧。**
        //
        // 第一版把枚举结果的前 8 个直接当种子，结果只有根状态产出了标签
        // （`groups=1`）：实测 `seed[1..7]` 各自只有 **1 个候选**——那是"等待"，
        // 而等待不是动作选择（见下面的排除逻辑），于是它们一条标签都产不出来。
        // 一个"标签帧"的前提是**那一帧真的有可比较的动作**。
        var labelSeeds = new List<PlannerState>();
        for (var index = 0; index < reachCount; index++)
        {
            if (labelSeeds.Count >= 8)
                break;

            var probeCount = kernel.CandidateActions(reachBuffer[index], candidateBuffer, out _);
            var actionable = 0;
            for (var probe = 0; probe < probeCount; probe++)
            {
                if (!candidateBuffer[probe].IsWait)
                    actionable++;
            }

            // 至少两个动作才谈得上"选哪个更好"。
            if (actionable >= 2)
                labelSeeds.Add(reachBuffer[index]);
        }

        if (labelSeeds.Count == 0)
            return FailGate("explore: no reachable state had two or more non-wait actions, so nothing could be labelled");

        foreach (var labelSeed in labelSeeds)
        {
            var labelHorizon = labelSeed.NowMs + labelHorizonMs;
            var value = BardExactValue.ReturnToGo(kernel, labelSeed, labelHorizon, PlanOracleLimits.Small, candidateBuffer);
            if (float.IsNaN(value))
                continue;

            var labelled = kernel.CandidateActions(labelSeed, candidateBuffer, out _);
            if (labelled == 0)
                continue;

            // **组键 = 这个状态的真实身份**，不是行号。
            var fightKey = string.Create(CultureInfo.InvariantCulture, $"fight-{labelSeed.ComputeCheapKey()}");
            var labelledAny = false;
            for (var index = 0; index < labelled; index++)
            {
                // **等待不是"动作选择"，不进优势标签。**
                //
                // 等待的 `ActionId` 是 0，而 0 同时也是"没有动作"的哨兵；
                // 把它当候选会让"最优动作"被印成 `0`（实测 `worstPair=0->3558`），
                // 而那个 0 既指"等一会儿"又指"什么都没选"。优势是"选哪一发更好"的量，
                // 不适用于"要不要等"，所以这里直接排除。
                if (candidateBuffer[index].IsWait)
                    continue;

                if (!kernel.Apply(labelSeed, candidateBuffer[index], out var next, out var effectiveAtMs))
                    continue;

                advantageLabels.Add(new PlanAdvantageLabel(
                    StateKey: labelSeed.ComputeCheapKey(),
                    AtMs: labelSeed.NowMs,
                    ActionId: candidateBuffer[index].ActionId,
                    ActionKind: candidateBuffer[index].Kind,
                    Target: candidateBuffer[index].Target,
                    Reward: kernel.RewardOfTransition(
                        labelSeed, candidateBuffer[index], next, labelSeed.NowMs, effectiveAtMs),
                    // **后继状态可能已经越过视界**（一发把时间推过去了），
                    // 而 `PlanOracle.Solve` 要求 `horizon >= start.NowMs`。
                    // 那种情形下"它的 V"在语法上不存在——给 `NaN`（"算不出"），
                    // 不是给 0。这也是相对/绝对视界在本仓第六次咬人。
                    NextValue: next.NowMs <= labelHorizon
                        ? BardExactValue.ReturnToGo(
                            kernel, next, labelHorizon, PlanOracleLimits.Small, candidateBuffer)
                        : float.NaN,
                    Value: value));
                fightKeys.Add(fightKey);
                labelledAny = true;
            }

            _ = labelledAny;
        }

        var advantageMax = PlanAdvantageLabel.MaxAdvantage(advantageLabels.ToArray());

        // **四个哈希必须来自真实事实，不能凭空写一个常量。**
        // 这里用"这次实际产出了什么"拼出规范串再取 SHA256：它至少能区分
        // "换了动作表 / 换了模型 / 换了策略"这三件事，而不是一个永远相同的占位值。
        var header = PlannerArtifactHeader.Create(
            FactsHashOf(),
            MechanicsHashOf(kernel),
            ModelHashOf(advantageLabels.Count, advantageMax),
            PolicyHashOf("explore-advantage"));

        // 过版本门：用同一个头装载一次（真实路径），再用一个**改过的头**证明它会被拒载。
        var dataset = PlanAdvantageDataset.Load(header, header, advantageLabels.ToArray());
        var tamperedRejected = false;
        try
        {
            PlanAdvantageDataset.Load(
                header,
                header with { ModelHash = new string('f', 64) },
                advantageLabels.ToArray());
        }
        catch (InvalidDataException)
        {
            tamperedRejected = true;
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"advantage: labels={dataset.Count} trainable={dataset.HasTrainableLabels} " +
            $"maxA={advantageMax:F2} tamperedHeaderRejected={tamperedRejected}"));

        // 按"整场"分组拆分：**组键是真实的状态身份**（`fight-{StateKey}`），不是行号。
        //
        // 首次实现用 `fight-{index % 8}`，而全部 33 条标签来自**同一个状态**
        // ⇒ "8 场"是同一帧的 8 段切片、相邻行被拆进 train 与 sealed，
        // 而 CLI 还印 `problem=none`。那正是契约禁止的那件事。
        var groupKeys = fightKeys.ToArray();
        // **这一份分桶是读数用的，不参与任何选择。** 方法里另有一份同类型、同百分比、
        // 但组键不同的分桶（下面按 `state-{CheapKey}` 切训练样本的那份），**那一份才决定模型**。
        // 名字里带 `Dataset` 就是为了让下一个读者不会误以为"改这里能改变选模型的结果"。
        var datasetBuckets = new PlanDatasetSplit.Bucket[dataset.Count];
        PlanDatasetSplit.Assign(groupKeys, validationPercent: 30, sealedPercent: 30, datasetBuckets);

        var splitProblem = PlanDatasetSplit.Validate(groupKeys, datasetBuckets);
        var splitSizes = new int[3];
        foreach (var bucket in datasetBuckets)
            splitSizes[(int)bucket]++;

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"split: groups={groupKeys.Distinct().Count()} train={splitSizes[0]} validation={splitSizes[1]} " +
            $"sealed={splitSizes[2]} problem={splitProblem ?? "none"}"));

        if (splitProblem is not null)
            return FailGate($"explore: the dataset split is invalid: {splitProblem}");

        // ③'' **反例回灌读数**（P4 第 4 条）：模型错得最狠的那些样本值多少代价。
        //
        // 计划 §10.4 要求"有针对性的反例"。这里把"反例"量化成后悔值，
        // 并按降序取出最强的几条——采集顺序就是回灌顺序。
        // 缓冲要装得下**全部**反例：这里 8 个标签帧 × 最多 33 个动作，`CandidateActions`（64）不够。
        var counterExamples = new PlanCounterExample[1024];
        var mined = PlanCounterExampleMiner.Mine(
            dataset.Labels.Span, minRegret: 1f, counterExamples, out var minedTruncated);
        PlanCounterExampleMiner.SortByRegretDescending(counterExamples.AsSpan(0, mined));

        var worstRegret = mined > 0 ? counterExamples[0].Regret : float.NaN;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"counterExamples: count={mined} truncated={minedTruncated} worstRegret={worstRegret:F2} " +
            $"worstPair={(mined > 0 ? $"{counterExamples[0].ChosenActionId}->{counterExamples[0].BestActionId}" : "none")}"));

        // ③''' **部署产物门**（P4 第 6 条）：产物能不能装载，以及为什么。
        //
        // 这里把三种拒绝都印出来，因为它们**各自要做的事不同**：
        // 哈希不符 ⇒ 重新拟合；质量未过 ⇒ 继续训练；未测 ⇒ 去测。
        // 只印一个"拒绝"会让运维无法处置。
        var acceptedGate = new PlanDeploymentGate(
            Header: header,
            QualityEvaluated: true,
            QualityPassed: worstRegret >= 50f,
            QualitySummary: string.Create(CultureInfo.InvariantCulture, $"worstRegret={worstRegret:F2}"));

        var acceptedVerdict = acceptedGate.Evaluate(header);
        var untestedGate = acceptedGate with { QualityEvaluated = false };
        var mismatchedGate = acceptedGate with { Header = header with { ModelHash = new string('e', 64) } };

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"deploy: accepted={acceptedVerdict} untested={untestedGate.Evaluate(header)} " +
            $"mismatched={mismatchedGate.Evaluate(header)} canDeploy={acceptedGate.CanDeploy(header)}"));

        // **未测与哈希不符都必须是"不可部署"**——这两条是本仓的硬要求，
        // 而它们各自都能在不报错的情况下放行，所以在这里逐条断言。
        if (untestedGate.CanDeploy(header))
            return FailGate("explore: an untested artifact was accepted for deployment");

        if (mismatchedGate.CanDeploy(header))
            return FailGate("explore: an artifact from a different environment was accepted for deployment");

        if (acceptedVerdict != PlanDeploymentVerdict.Accepted)
        {
            var rejection = acceptedGate.DescribeRejection(header) ?? "no reason recorded";
            return FailGate($"explore: this artifact is not deployable: {rejection}");
        }


        // ③'' **诱导搜索达到冻结质量门**（P4 的退出判据）。
        //
        // 退出判据要的是"有限预算内的**诱导搜索**达到预冻结质量门"。
        // 这里把它印出来，并**同时**报"同预算下没有引导会怎样"——
        // 只报前者会被"盲搜也能达到"满足（实测 budget=20 时两者都是 1040）。
        //
        // **估值函数必须先拟合，不能用 oracle。**
        // 第一版直接传 `BardExactValue`（每次都是一次 oracle 求解），于是"8 个节点达到最优"
        // 是**假读数**：实测那条路径要 98 次 oracle 求解、每次上限 182 099 个节点——
        // 比穷举还贵。搜索的预算只有在估值**便宜**时才有意义，
        // 所以这里先在训练样本上拟合一个线性 V，再用它引导。
        var inductionHorizon = seed.NowMs + 1_800;
        static float NoValue(PlannerState _, long __) => 0f;

        // 训练样本：可达状态上取真 V 当目标（标签必须用真值，搜索只需估计）。
        //
        // **视界必须与查询时一致，否则"剩余视域"这一维没有数据支撑。**
        //
        // 旧写法是 `sampleHorizon = sample.NowMs + inductionHorizon`——给每个样本各自
        // 加 1800。于是 `PlanLinearValue.FeaturesOf` 的第一维
        // `remaining = horizonMs - state.NowMs` 在**全部训练样本上恒等于 1800**。
        //
        // 这本身不会让正规方程奇异（常量列就是截距项，只要 self/enemy 非常量就满秩，
        // 实测 det(ata)=2.15e10、归一化后 0.71、`w0*1800` 与独立拟合的截距在 6 位小数上一致），
        // 但它让 `w0` 退化成"截距 ÷ 1800"这个**重参数化**的结果：训练集里没有任何样本
        // 告诉模型"剩余视域从 1800 降到 600 时价值怎么变"。
        //
        // 而查询时这一维**是变的**：`PlanValueInducedSearch` 把同一个固定 `horizonMs`
        // 传给每个节点，节点的 `NowMs` 各不相同 ⇒ `remaining` 从 1800 一路降到 0。
        // 实测后果：换一个同样合法的 `w0`（0.404360 而非 0.468862，两者只差截距分解方式）
        // 会在深度 4 可达集的 **105 756 / 363 519（29.1%）个可比状态对上翻转排序**。
        // 也就是说搜索在跨时刻比较节点时，用的是**没有训练数据支撑的外推**。
        //
        // 修法：所有样本用**同一个绝对视界**（与 `inductionOracle`、`induced`、`blind`
        // 三处查询用的 `inductionHorizon` 完全一致）。代价是 `NowMs >= inductionHorizon`
        // 的样本被丢弃——这个数要如实印出来，不能静默。
        var trainFeatures = new List<float[]>();
        var trainTargets = new List<float>();
        var trainDroppedPastHorizon = 0;
        var sampleKeys = new List<string>();
        for (var index = 0; index < reachCount; index++)
        {
            var sample = reachBuffer[index];
            if (sample.NowMs >= inductionHorizon)
            {
                trainDroppedPastHorizon++;
                continue;
            }

            var target = BardExactValue.ReturnToGo(
                kernel, sample, inductionHorizon, PlanOracleLimits.Small, candidateBuffer);
            if (float.IsNaN(target))
                continue;
            trainFeatures.Add(PlanLinearValue.FeaturesOf(sample, inductionHorizon));
            trainTargets.Add(target);

            // 组键是**状态身份**，不是行号：同一帧的相邻行不许跨集合。
            sampleKeys.Add(FormattableString.Invariant($"state-{sample.ComputeCheapKey():X16}"));
        }

        if (trainTargets.Count < PlanLinearValue.FeatureCount)
            return FailGate("explore: too few labelled states to fit a value function");

        // ⑤ **训练 / validation 拆分必须真的选一次模型**，否则它就只是"分出来了"。
        //
        // 这一段是本项（P4 隔离）此前唯一缺的东西：`buckets` 早就在上面算过，
        // 但只被 `foreach` 数了条数；真正进搜索的 `linearValue` 与它零数据流，
        // 于是"validation 桶"没有任何一次决定依赖过它。
        //
        // 现在的接线：在**训练桶**上拟合，在**validation 桶**上给两个候选（不用模型 /
        // 线性模型）各算一次均方误差，按 validation 误差挑。sealed 桶**不参与**选择，
        // 它留给 `sealed` 子命令那次一次性验收。
        //
        // **这条拆分的真实边界**：抽样来自 seed 的深度 3 邻域，样本之间不是独立战斗，
        // 所以这里的 validation 误差衡量的是"对邻域内未见状态"的泛化，**不是**对未见战斗。
        // 读数里 `scope=neighborhood-only` 就是这句话的机器可读形式，不许省略。
        var sampleBuckets = new PlanDatasetSplit.Bucket[trainTargets.Count];
        PlanDatasetSplit.Assign(sampleKeys.ToArray(), validationPercent: 30, sealedPercent: 30, sampleBuckets);

        var fitFeatures = new List<float[]>();
        var fitTargets = new List<float>();
        var validationFeatures = new List<float[]>();
        var validationTargets = new List<float>();
        // **sealed 桶在丢弃处计数，不靠事后相减。**
        // 原先这一格是 `default: break;`，`sealedRows` 由
        // `trainTargets.Count - fitTargets.Count - validationTargets.Count` 反推出来——
        // 数字恰好对，但没有任何人在"丢"的那一行记过数，所以一旦有人在这里加一个
        // 新分支，读数的变化不会出现在丢弃点，而会以"减法结果变了"的形式出现。
        var sealedRows = 0;
        for (var index = 0; index < trainTargets.Count; index++)
        {
            switch (sampleBuckets[index])
            {
                case PlanDatasetSplit.Bucket.Train:
                    fitFeatures.Add(trainFeatures[index]);
                    fitTargets.Add(trainTargets[index]);
                    break;
                case PlanDatasetSplit.Bucket.Validation:
                    validationFeatures.Add(trainFeatures[index]);
                    validationTargets.Add(trainTargets[index]);
                    break;
                case PlanDatasetSplit.Bucket.SealedTest:
                    sealedRows++;
                    break;
                default:
                    return FailGate(
                        FormattableString.Invariant(
                            $"explore: the sample at row {index} landed in an unknown split bucket"));
            }
        }

        if (fitTargets.Count < PlanLinearValue.FeatureCount)
            return FailGate(
                FormattableString.Invariant(
                    $"explore: the training bucket holds only {fitTargets.Count} labelled states, fewer than the {PlanLinearValue.FeatureCount} features"));

        if (validationTargets.Count == 0)
            return FailGate("explore: the validation bucket is empty, so nothing can be chosen with it");

        var linearValue = PlanLinearValue.Fit(fitFeatures.ToArray(), fitTargets.ToArray());

        var readings = new[]
        {
            new PlanValueModelReading(
                PlanValueModelSelection.BlindName,
                PlanValueModelSelection.BlindMeanSquaredError(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(fitTargets)),
                PlanValueModelSelection.BlindMeanSquaredError(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(validationTargets))),
            new PlanValueModelReading(
                PlanValueModelSelection.LinearName,
                PlanValueModelSelection.MeanSquaredError(linearValue, fitFeatures.ToArray(), fitTargets.ToArray()),
                PlanValueModelSelection.MeanSquaredError(linearValue, validationFeatures.ToArray(), validationTargets.ToArray()))
        };
        var chosenIndex = PlanValueModelSelection.ChooseByValidation(readings);
        var chosenReading = readings[chosenIndex];
        var chosenName = chosenReading.Name;

        var selectionText = string.Join(" ", readings.Select(static reading => reading.Describe()));
        Console.WriteLine(
            $"modelSelection: chosen={chosenName} fitRows={fitTargets.Count} "
            + $"validationRows={validationTargets.Count} sealedRows={sealedRows} "
            + $"{selectionText} scope=neighborhood-only");

        // **两个分支都必须真的能走到。** 原先这里写的是局部三元
        // `usesValue ? linearValue.ValueOf(s, h) : 0f`，而盲搜的 validation 误差是
        // 线性模型的 29 倍 ⇒ 选择永远落在 `linear` ⇒ `blind` 那一支从未被执行过。
        // 挪进 `PlanValueModelSelection.ValueOf` 之后，两支都由单元测试直接覆盖。
        float ValueOf(PlannerState s, long h) =>
            PlanValueModelSelection.ValueOf(chosenReading, linearValue, PlanLinearValue.FeaturesOf(s, h));

        // **拟合诊断读数。** 上一轮这处缺陷是靠三个手写探针才发现的；把每列的取值
        // 个数印出来，下次退化会在读数里直接显形，而不是等人去猜。
        // 某列 `distinct=1` 说明该维在训练集上没有变差——它仍可能是合法的截距列
        // （见上面的长注释），但**绝不能**是"我们用了 3 个特征"的证据。
        var featureDistinct = new int[PlanLinearValue.FeatureCount];
        for (var column = 0; column < PlanLinearValue.FeatureCount; column++)
        {
            var seen = new HashSet<float>();
            for (var row = 0; row < fitFeatures.Count; row++)
                seen.Add(fitFeatures[row][column]);
            featureDistinct[column] = seen.Count;
        }

        var remainingText = string.Join("/", featureDistinct);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"fit: rows={fitTargets.Count} droppedPastHorizon={trainDroppedPastHorizon} " +
            $"distinctRemainingSelfEnemy={remainingText} horizon={inductionHorizon}"));

        var inductionOracle = PlanOracle.Solve(kernel, seed, inductionHorizon, PlanOracleLimits.Small, candidateBuffer);
        // **预算取 60 是实测的**：线性 V 在 8/20 时只拿到 660/880（不如盲搜），
        // 60 才达到已证最优 1040，而 200/600 同样是 1040（不再改善）。
        // 取 8 会得到"诱导反而不如盲搜"的读数——那不是 V 无用，是预算小于它的收敛点。
        const int induceBudget = 60;
        var induced = PlanValueInducedSearch.Run(
            kernel, seed, inductionHorizon, induceBudget, maxDepth: 12, ValueOf, candidateBuffer);
        var blind = PlanValueInducedSearch.Run(
            kernel, seed, inductionHorizon, induceBudget, maxDepth: 12, NoValue, candidateBuffer);
        var inducedGap = float.IsNaN(induced.Score)
            ? float.NaN
            : inductionOracle.Reward.Score - induced.Score;

        // **`fittedOn` 必须报"真正参与拟合的行数"，不是"切分前有多少条标签"。**
        // 它曾印 `trainTargets.Count`（54，全部可用样本），而产生这个分数的那份
        // `linearValue` 只在 `fitTargets.Count`（20）行上拟合过——一个名字叫
        // "在多少行上拟合"的读数报了另一个数，正是本仓反复被咬的那种形状。
        // 两个数现在是分开的两栏：`fittedOn` 是拟合行数，`labelled` 是切分前的标签总数。
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"induced: fittedOn={fitTargets.Count} labelled={trainTargets.Count} nodes={induced.ExpandedNodes} steps={induced.StepCount} " +
            $"score={(float.IsNaN(induced.Score) ? "NaN" : induced.Score.ToString("F1"))} " +
            $"gap={(float.IsNaN(inducedGap) ? "NaN" : inducedGap.ToString("F1"))} " +
            $"blindScore={(float.IsNaN(blind.Score) ? "NaN" : blind.Score.ToString("F1"))} " +
            $"oracleNodes={inductionOracle.Statistics.ExpandedNodes}"));
        if (induced.StepCount <= 0 || float.IsNaN(induced.Score))
            return FailGate("explore: the induced search produced no plan within its budget");

        // **模型影响读数**（计划 §9.1 / P5 第 2 项："学习模型仅辅助排序/估值"）。
        //
        // 判据是搜索**自己报的**候选计数，不是拿两个展开数相减。
        // 我第一版正是那样做的：`max(0, induced.Expanded - nanValue.Expanded)`。
        // 实测两次都恰好展开 60 个节点（`BudgetReached=True`），所以那个差值**恒为 0**——
        // 一个结构性为零的读数，却被当成证据写进了计划。
        //
        // 现在的两个计数含义不同，必须分开读：
        // **候选守恒**：`offered == enqueued + rejected + dropped` 是这条读数的核心。
        //
        // 上一版只报 `dropped == 0`，而那个字段**从未自增**——断言它等于 0 是同义反复。
        // 守恒式不一样：任何在候选循环里新加的、不计数的 `continue` 都会让它失衡，
        // 所以"偷偷按估值剪枝"这件事会被抓出来，不管写在哪一行。
        var offeredText = induced.CandidatesOffered.ToString(CultureInfo.InvariantCulture);
        var enqueuedText = induced.CandidatesEnqueued.ToString(CultureInfo.InvariantCulture);
        var kernelRejectedText = induced.CandidatesRejectedByKernel.ToString(CultureInfo.InvariantCulture);
        var accountedText = induced.CandidatesAreAccountedFor ? "True" : "False";
        var orderingOnlyText = induced.RespectsModelOrderingOnly ? "True" : "False";
        Console.WriteLine(
            $"modelInfluence: offered={offeredText} enqueued={enqueuedText} "
            + $"kernelRejected={kernelRejectedText} "
            + $"accounted={accountedText} orderingOnly={orderingOnlyText}");

        if (!induced.CandidatesAreAccountedFor)
            return FailGate(
                $"explore: candidates are not conserved (offered={offeredText} vs "
                + $"enqueued={enqueuedText}+rejected={kernelRejectedText}), "
                + "so some candidate left the loop without being counted");

        if (!(inducedGap <= 200f))
            return FailGate(
                FormattableString.Invariant($"explore: the induced search gap {inducedGap:F1} exceeds the frozen teacher-gap bound 200"));

        if (!(induced.Score > blind.Score + 0.01f))
            return FailGate(
                FormattableString.Invariant($"explore: value guidance did not help (guided={induced.Score:F1}, blind={blind.Score:F1}), ")
                + "so induced search would be indistinguishable from blind search");

        if (mined <= 0)
            return FailGate("explore: no counter-example was mined, so the feedback loop would have nothing to feed back");

        // ③''' **课程范围评测**：冻结门槛点名的案例集是"六格课程；每格 8 个采样起点"。
        //
        // 只跑 oracle 能自证最优的前两格——差距（gap）按定义需要一侧是已证最优，
        // 后四格撞 50 万节点预算、`proven=0`，在那里"差距"这个量**不存在**。
        // 逐格印，不用总平均：一格崩了不该被另一格盖住。
        PlanCurriculumStage[] provableStages =
        [
            PlanCurriculumStage.MinimalVerifiable,
            PlanCurriculumStage.BasicMechanics
        ];
        var stageReadings = PlanCurriculumInduction.Run(
            kernel, seed, startsPerStage: 8, induceNodeBudget: 60, maxDepth: 12, candidateBuffer, provableStages);

        var stageGapWithinBound = true;
        foreach (var stage in provableStages)
        {
            var reading = stageReadings[(int)stage];
            var meanText = float.IsNaN(reading.MeanGap)
                ? "NaN"
                : reading.MeanGap.ToString("F1", CultureInfo.InvariantCulture);
            var worstText = float.IsNaN(reading.WorstGap)
                ? "NaN"
                : reading.WorstGap.ToString("F1", CultureInfo.InvariantCulture);
            Console.WriteLine(
                $"  stage: {reading.Stage} comparable={reading.ComparableCount}/{reading.Starts.Length} "
                + $"distinctStarts={reading.DistinctStartCount} "
                + $"fitProven={reading.FitFromProvenLabels} fitTeacher={reading.FitFromTeacherLabels} "
                + $"meanGap={meanText} worstGap={worstText}");

            if (reading.ComparableCount <= 0 || float.IsNaN(reading.MeanGap) || reading.WorstGap > 200f)
                stageGapWithinBound = false;
        }

        // **必须说明"测了几格"，否则绿灯会被读成"六格都过"。**
        //
        // 评审指出：只印 `withinFrozenBound=True` 时，读者（不逐字比对文档的人）
        // 会把它理解成"整个课程达标"。实测只有 2 格可测，另 4 格**根本没跑**——
        // 那 4 格的 oracle 证不出最优，所以在那里"差距"这个量不存在。
        var skippedStages = PlanCurriculum.Steps.Length - provableStages.Length;
        var measuredText = provableStages.Length.ToString(CultureInfo.InvariantCulture);
        var totalText = PlanCurriculum.Steps.Length.ToString(CultureInfo.InvariantCulture);
        var skippedText = skippedStages.ToString(CultureInfo.InvariantCulture);
        // **"skipped" 必须显式标成 Untested，不能与"pass"同形。**
        //
        // 契约 §3.3 把门槛的适用域收窄到"oracle 能自证最优的那几格"（实测 2/6），
        // 其余格记 `Untested`。冻结规则 3：**未测不得算过**。
        Console.WriteLine(
            $"curriculum: measured={measuredText}/{totalText} skipped={skippedText} "
            + $"withinFrozenBound={stageGapWithinBound} "
            + $"skippedVerdict=Untested "
            + "skippedReason=oracle-cannot-prove-optimality-so-gap-does-not-exist");
        if (!stageGapWithinBound)
            return FailGate("explore: a provable curriculum stage exceeds the frozen teacher-gap bound 200");

        if (!(worstRegret >= 50f))
        {
            var regretText = worstRegret.ToString("F2", CultureInfo.InvariantCulture);
            return FailGate(
                $"explore: the strongest counter-example is only worth {regretText}, "
                + "which is too cheap to be a targeted counter-example");
        }

        if (!tamperedRejected)
            return FailGate("explore: a tampered artifact header was accepted, so the version gate is not load-bearing");


        // ④ 滚动标签：把视界切成若干段，逐段给 return-to-go。
        const int segmentCount = 3;
        var rollingTrajectory = new PlanStep[PlanCapacity.CandidateActions];
        var rolling = PlanRollingTeacher.LabelRolling(
            kernel, seed, horizon, segmentCount, limits, candidateBuffer, rollingTrajectory);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"rolling: segments={segmentCount} rtt={rolling.ReturnToGo:F2} " +
            $"isValueEstimate={rolling.IsValueEstimate} steps={rolling.StepCount} usable={rolling.IsUsable}"));

        // ⑤ 独立重放：第二个实现必须与标签一致（null-test 的另一侧）。
        if (!PlanIndependentReplay.TryReplay(kernel, seed, label.Trajectory, horizon, out var replay))
            return FailGate("explore: the independent replay could not reproduce the trajectory");

        var delta = replay.Score - label.ReturnToGo;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"replay: independent={replay.Score:F2} label={label.ReturnToGo:F2} delta={delta:F2} " +
            $"usable={replay.IsUsable} steps={replay.StepCount}"));

        // **判据：两条重放实现必须逐位一致。** 不一致说明两份实现分叉了，
        // 而"哪一份对"这个问题不能用同一份代码回答。
        if (Math.Abs(delta) > 0.01f)
            return FailGate($"explore: the independent replay disagrees with the label by {delta}");

        // **探索必须真的产出新状态。** 只重打种子等于没探索。
        if (produced <= seedCount)
            return FailGate($"explore: exploration produced {produced} states from {seedCount} seeds, so nothing new was found");

        // **把"空测量"显式计数并据此判门。**
        //
        // 上面有三项读数**可能为空**：轨迹改进没有任何切点能改好、预算扫描一对可比结果都没有、
        // 探索没有覆盖到义务面。空读数的形状与"测了但没差别"完全一样，
        // 所以它必须单独报出来——否则"五项都印了数"会被读成"五项都合格"。
        var empty = 0;
        if (improvedCount == 0)
            empty++;
        if (sweepComparable == 0)
            empty++;
        if (!coverage.CoversAllSurfaces)
            empty++;

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"measurements: empty={empty} (improveCuts={improvedCount} sweepComparable={sweepComparable} " +
            $"coversAllSurfaces={coverage.CoversAllSurfaces})"));

        if (sweepComparable == 0)
            return FailGate("explore: the budget sweep produced no comparable pair, so 'does more budget help' is unmeasured");

        // **"随预算变化可测"要的是变化，不是单调性。**
        //
        // 这条是第七次评审的 blocker：预算跨 16 倍、`meanGap` 三次都是 20.00，
        // 而旧判据 `ImprovesWithBudget` 仍然返回 `true`（它只拒绝"变差"）。
        // 一个恒定 gap 的实现与一个真的随预算改善的实现会打印完全相同——
        // 于是退出条件被满足得毫无内容。这里改判 `RespondsToBudget`。
        if (!sweep.RespondsToBudget)
            return FailGate("explore: the budget sweep never changed a reading, so 'quality varies with budget' is unmeasured "
                + "(all sampled budgets may sit on the same side of the threshold)");

        if (!coverage.CoversAllSurfaces)
            return FailGate("explore: the exploration never produced a state carrying an obligation, so the obligation surface is unexercised");

        Console.WriteLine($"explore: pass (trajectory-improvement found {improvedCount} improving cuts)");
        return ExitOk;
    }
}
