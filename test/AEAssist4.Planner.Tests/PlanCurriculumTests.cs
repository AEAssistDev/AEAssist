using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **冷启动课程**（计划 §10.2 的六格）：P3 第 4 条退出条件里唯一缺的部分。
///
/// <para>
/// 评审原话："`grep Curriculum|课程|冷启动` 在 `src/`+`tools/` 只有一条注释，零实现"。
/// 这一组钉三件事：① 六格齐全且难度单调递进；② 前三格在真实域上**真的能自证最优**
/// （否则课程没有标准答案）；③ **课程不含任何职业优先级**。
/// </para>
/// </summary>
public sealed class PlanCurriculumTests
{
    /// <summary>
    /// **六格齐全，且难度参数单调递进。**
    ///
    /// <para>
    /// 判据是"视界与动作上限都不减，且至少有一格严格增加"。
    /// 只验格数会漏掉"六格写成一样"——那样课程等于没有。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSixStagesAreMonotonicallyHarder()
    {
        var steps = PlanCurriculum.Steps;
        Assert.Equal(6, steps.Length);

        // 六格必须是六个不同的枚举值（不能重复）。
        var seen = new HashSet<PlanCurriculumStage>();
        foreach (var step in steps)
            Assert.True(seen.Add(step.Stage), $"duplicate stage {step.Stage}");

        // **严格递增，不是"不减"。**
        //
        // P3 第三次评审：原判据用 `>=`，而第 4/5 格参数**逐位相同**，
        // 于是"4→5 这一级没升"被恒绿放过。课程的意义是"每一级都更难"，
        // 重复格让"六级"退化成"五级"而读数上看不出来。
        for (var index = 1; index < steps.Length; index++)
        {
            Assert.True(
                steps[index].HorizonMs > steps[index - 1].HorizonMs,
                $"horizon must strictly grow at stage {steps[index].Stage}, " +
                $"got {steps[index - 1].HorizonMs} then {steps[index].HorizonMs}");
            Assert.True(
                steps[index].MaxActions > steps[index - 1].MaxActions,
                $"action budget must strictly grow at stage {steps[index].Stage}, " +
                $"got {steps[index - 1].MaxActions} then {steps[index].MaxActions}");
        }

        // 至少有一格严格更难（否则六格是同一个问题问六遍）。
        Assert.True(steps[^1].HorizonMs > steps[0].HorizonMs);
        Assert.True(steps[^1].MaxActions > steps[0].MaxActions);
    }

    /// <summary>
    /// **前三格在真实诗人域上真的能自证最优**——这是"可验证完整问题"的定义。
    ///
    /// <para>
    /// 计划第一格要求"少量动作、短时域、**可验证完整问题**"。若 oracle 在这一格
    /// 都不能自证，那"课程的正确答案"就不存在，学生学到的东西无法校验。
    /// </para>
    /// <para>
    /// 后三格刻意**不**要求自证（`RequiresProvenOptimum = false`）——
    /// 它们的机制面太宽，真实域默认预算内枚举不完。把后面几格也要求自证
    /// 等于把课程设计成永远达不成。
    /// </para>
    /// </summary>
    [Fact]
    public void TheFirstStagesAreActuallyVerifiableOnTheRealDomain()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 只验**声明可验证**的那几格。第三格（20 秒完整周期）今天是
        // `RequiresProvenOptimum: false`——真实域上 2500ms 就撞 50 万节点预算，
        // 20 秒的自证不可能，所以它如实标成未达成。
        //
        // 这条断言同时守两件事：① 被标成可验证的格子**真的**可验证；
        // ② 未来若有人把第三格改回 `true` 而没有让它真的可验证，这条会红。
        // 遍历**所有**标成可验证的格子——不是硬编码前两格。
        // 那样课程表改了之后这条测试仍然守得住。
        var verified = 0;
        foreach (var step in PlanCurriculum.Steps)
        {
            if (!step.RequiresProvenOptimum)
                continue;

            verified++;
            var limits = PlanCurriculum.LimitsFor(step, PlanOracleLimits.Small);
            var result = PlanOracle.Solve(kernel, start, start.NowMs + step.HorizonMs, limits, buffer);

            Assert.Equal(PlanResultStatus.Feasible, result.Status);
            Assert.True(
                result.OptimalityProven,
                $"{step.Stage} says it is verifiable but the real domain could not prove it " +
                $"(nodes={result.Statistics.ExpandedNodes}, budgetReached={result.Statistics.BudgetReached})");
            Assert.True(result.Reward.HasScore);
        }

        Assert.True(verified >= 2, $"the curriculum must keep at least two verifiable stages, found {verified}");
    }

    /// <summary>
    /// **课程不含任何职业优先级**——判据是"同一格里，参数只有难度，没有顺序"。
    ///
    /// <para>
    /// 计划原文："课程只改变问题难度，**不提供职业优先级或固定爆发顺序**"，
    /// 以及第 3 条"不依赖手写职业策略冷启动或兜底"。
    /// </para>
    /// <para>
    /// 这条用结构判据而不是文本判据：<see cref="PlanCurriculumStep"/> 的字段里
    /// **没有**任何"动作 id / 顺序 / 优先级"位——只有视界、动作上限、
    /// 两个布尔要求和一行说明。若以后有人往里加"期望起手"，这条会红。
    /// </para>
    /// <para>
    /// 它验的是类型的形状，不是注释里的承诺——那是这两种证据里更硬的一种。
    /// </para>
    /// </summary>
    [Fact]
    public void ACurriculumStepCarriesDifficultyOnlyNotAPriority()
    {
        var fields = typeof(PlanCurriculumStep).GetProperties();
        var names = fields.Select(field => field.Name).ToArray();

        // 允许的字段集合：全是难度参数。
        var allowed = new HashSet<string>
        {
            nameof(PlanCurriculumStep.Stage),
            nameof(PlanCurriculumStep.HorizonMs),
            nameof(PlanCurriculumStep.MaxActions),
            nameof(PlanCurriculumStep.RequiresProvenOptimum),
            nameof(PlanCurriculumStep.RequiresTarget),
            nameof(PlanCurriculumStep.DifficultyNote)
        };

        foreach (var name in names)
        {
            Assert.True(
                allowed.Contains(name),
                $"a curriculum step must not carry a strategy field, found '{name}'");
        }

        // 而且字段里不能出现"动作"类型的值（那会是手写优先级）。
        foreach (var field in fields)
        {
            Assert.False(
                field.PropertyType == typeof(PlanAction) || field.PropertyType == typeof(PlanAction[]),
                $"a curriculum step must not carry actions, found '{field.Name}'");
        }
    }

    /// <summary>
    /// **越界级别被拒绝**，不是静默返回最后一格。
    ///
    /// <para>
    /// 静默返回会让"我要第六格"和"我要第九格"得到同一份参数——
    /// 而那意味着课程表被悄悄截断，调用方却不知道。
    /// </para>
    /// </summary>
    [Fact]
    public void AnOutOfRangeStageIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PlanCurriculum.Step((PlanCurriculumStage)6));
    }
    /// <summary>
    /// **六格课程在真实诗人域上都能产出可用标签，且 null-test 全部通过。**
    ///
    /// <para>
    /// 我上一轮在 `progress.md` 里写"后四格的长视界标签不可用（`TerminalValue=NaN`）"。
    /// **那是错的**——错在 CLI 把**相对视界**传给了 `ReplayResidual`，而它要绝对视界。
    /// 修掉调用之后实测六格全是 `usable=8 replayable=8 meanResidual=0`。
    /// </para>
    /// <para>
    /// 这条测试钉的就是那个读数：**每一格**都要有可用标签，且**每一格**的轨迹
    /// 都能重放出同一个分数。判据不是"前两格最好"，而是"六格没有一格是空的"。
    /// </para>
    /// <para>
    /// 但它**不**声称六格都可自证——后四格实测 `proven=0`：长视界下 50 万节点枚举不完。
    /// "有可用标签"与"标签已证最优"是两件事，这条只钉前者。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryCurriculumStageYieldsUsableAndReplayableLabels()
    {
        var kernel = new BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref seed, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var samples = new PlannerState[2];

        // 采样只做一次，各格复用同一批起点：每格重采一次会让这条测试从 20s 涨到 120s，
        // 而"六格都能标"这件事与起点是否重采无关。
        var count = new PlanStateSampler(kernel, seed: 7).Sample(seed, 60_000, 2, 6, samples);
        Assert.True(count > 0, "the sampler produced no states");

        foreach (var step in PlanCurriculum.Steps)
        {
            var limits = PlanCurriculum.LimitsFor(step, PlanOracleLimits.Small);

            var labels = new PlanTeacherLabel[count];
            var produced = PlanTeacher.LabelAll(
                kernel, samples.AsSpan(0, count), step.HorizonMs, limits, buffer, labels);
            Assert.Equal(count, produced);

            for (var index = 0; index < produced; index++)
            {
                var label = labels[index];
                Assert.True(label.IsUsable, $"{step.Stage}: label {index} is not usable");
                Assert.True(label.CanBeReplayed, $"{step.Stage}: label {index} carries no trajectory");

                // **绝对视界**是这里的判据：`ReplayResidual` 不接受相对时长。
                var residual = PlanTeacher.ReplayResidual(
                    kernel, samples[index], label.Trajectory, label, samples[index].NowMs + step.HorizonMs);

                Assert.False(
                    float.IsNaN(residual),
                    $"{step.Stage}: label {index} could not be replayed (NaN residual)");
                Assert.InRange(residual, -0.01f, 0.01f);
            }
        }
    }
    /// <summary>
    /// **`meanResidual = 0` 不是空洞读数**——反例护栏。
    ///
    /// <para>
    /// 六格课程在 CLI 上都报 `meanResidual=0`。一个"永远返回 0"的实现会得到同样的输出，
    /// 而它完全不验证任何东西。这条用三格证明残差**会动**：
    /// </para>
    /// <list type="number">
    /// <item><description>未扰动 ⇒ `0`；</description></item>
    /// <item><description>标签数值 `+100` ⇒ 残差 `+100`（跟着走）；</description></item>
    /// <item><description>轨迹截断 ⇒ `NaN`（拒绝重放，而不是默默返回 0）。</description></item>
    /// </list>
    /// <para>
    /// 第三格尤其重要：截断轨迹仍然"能重放一段"，若实现只重放不比对末端，
    /// 它会返回一个非零但有限的数，看上去像"轨迹有点误差"而不是"轨迹被改了"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReplayResidualMovesWhenTheLabelOrTrajectoryChanges()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var step = PlanCurriculum.Step(PlanCurriculumStage.FullCycle);
        var limits = PlanCurriculum.LimitsFor(step, PlanOracleLimits.Small);
        var absoluteHorizon = start.NowMs + step.HorizonMs;

        var label = PlanTeacher.Label(kernel, start, absoluteHorizon, limits, buffer);
        Assert.True(label.CanBeReplayed);

        // ① 未扰动：残差为零。
        var baseline = PlanTeacher.ReplayResidual(kernel, start, label.Trajectory, label, absoluteHorizon);
        Assert.InRange(baseline, -0.01f, 0.01f);

        // ② 标签抬高 100：残差必须跟着走 100。
        var tampered = label with { ReturnToGo = label.ReturnToGo + 100f };
        var raised = PlanTeacher.ReplayResidual(kernel, start, label.Trajectory, tampered, absoluteHorizon);
        Assert.InRange(raised, 99.99f, 100.01f);

        // ③ 轨迹截断：必须拒绝（NaN），不是"有点误差"。
        Assert.True(label.Trajectory.Length > 1);
        var truncated = label.Trajectory.AsSpan(0, label.Trajectory.Length - 1).ToArray();
        var rejected = PlanTeacher.ReplayResidual(kernel, start, truncated, label, absoluteHorizon);
        Assert.True(
            float.IsNaN(rejected),
            $"a truncated trajectory must be rejected, got residual {rejected}");
    }
    /// <summary>
    /// **后三格真的注入了机制面，而不只是注释声称**（P3 第三次评审的实质缺口）。
    ///
    /// <para>
    /// 评审原话：六格共用同一批起点（seed 的 `ObligationCount = 0`、`Constraints = null`、
    /// `EnemyCount = 1`），所以第 4/5/6 格的 `DifficultyNote` 声称覆盖
    /// "proc / 复唱 / 目标状态"、"停手 / 目标变化 / 定时禁用"、"机制义务"，
    /// 而**一个机制面都没加**——课程在那三级上只是"同一个问题问得更久"。
    /// </para>
    /// <para>
    /// 判据：前三格注入后义务数不变（它们要保持可穷举），后三格注入后义务数**必须增加**。
    /// 只断言"能注入"不够——要断言注入前后**可观测的差异**。
    /// </para>
    /// <para>
    /// 而注入的**只有机制面**：`ApplyMechanicSurface` 不返回任何动作、不指定顺序，
    /// 与 §10.2 "课程不提供职业优先级或固定爆发顺序"一致。
    /// </para>
    /// </summary>
    [Fact]
    public void TheLaterStagesActuallyInjectTheirMechanicSurface()
    {
        var kernel = new BardPlanningKernel(60_000);

        foreach (var step in PlanCurriculum.Steps)
        {
            var state = kernel.CreateStart();
            BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
            var obligationsBefore = state.ObligationCount;

            var injected = PlanCurriculum.ApplyMechanicSurface(step.Stage, ref state);

            switch (step.Stage)
            {
                case PlanCurriculumStage.MinimalVerifiable:
                case PlanCurriculumStage.BasicMechanics:
                case PlanCurriculumStage.FullCycle:
                    // 前三格刻意保持"纯机制、无外部约束"，以便可穷举验证。
                    Assert.False(injected, $"{step.Stage} must not inject a mechanic surface");
                    Assert.Equal(obligationsBefore, state.ObligationCount);
                    break;

                default:
                    Assert.True(injected, $"{step.Stage} claims a mechanic surface but injected nothing");
                    Assert.True(
                        state.ObligationCount > obligationsBefore,
                        $"{step.Stage} must add at least one obligation, " +
                        $"still {state.ObligationCount}");
                    break;
            }
        }
    }
    /// <summary>
    /// **注入了义务的格子里，每一条义务都必须整段落在该格的视界之内。**
    ///
    /// <para>
    /// B1（第七次评审）：`Obligations` 格的第二格原来写 `[+20_000, +22_000)`，而这一格的
    /// `HorizonMs` 就是 `20_000`——窗口起点**正好等于视界**，于是它整段在搜索范围之外。
    /// 实测（视界 20 000）：只放那条窗口 ⇒ `Feasible` 且 `sat=0 missed=0`，
    /// 也就是**既不满足也不判错过**，纯粹是死重量；而注释还声称在考"两条不重叠窗口"。
    /// </para>
    /// <para>
    /// 判据是结构性的，不需要跑搜索：对每一格、每一条注入的义务，都要求
    /// <c>EndMs &lt;= 起点 + 该格视界</c>。这条能拦住"窗口建在视界之外"这一类错误，
    /// 而它在读数上只表现为"那一条义务从来没被满足过"，很难被肉眼发现。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryInjectedObligationLiesEntirelyInsideItsStageHorizon()
    {
        var kernel = new BardPlanningKernel(60_000);

        foreach (var step in PlanCurriculum.Steps)
        {
            var state = kernel.CreateStart();
            BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
            var origin = state.NowMs;
            PlanCurriculum.ApplyMechanicSurface(step.Stage, ref state);

            for (var index = 0; index < state.ObligationCount; index++)
            {
                var slot = state.Obligations[index];
                // 窗口是半开区间 [Start, End)，所以 End 必须不晚于"起点 + 视界"。
                var horizonEnd = origin + step.HorizonMs;
                Assert.True(
                    slot.EndMs <= horizonEnd,
                    $"{step.Stage}: obligation {slot.Kind}#{slot.Subject} ends at {slot.EndMs}, "
                    + $"but the stage horizon ends at {horizonEnd} ({step.HorizonMs}ms) — "
                    + "the obligation is unreachable and therefore inert");
            }
        }
    }

    /// <summary>
    /// **第 6 格的两条义务都必须真的被满足**（不只是"都登记了"）。
    ///
    /// <para>
    /// B1 的另一半：即使窗口落在视界内，如果两条义务挤在同一个 GCD 上，方案可能只满足一条。
    /// 所以这里跑一次真实 oracle，然后**重放方案**数末端有几条 `Satisfied`。
    /// 判据是"等于义务条数"，不是"大于 0"——后者会让"第二条是死重量"继续蒙混过去。
    /// </para>
    /// </summary>
    [Fact]
    public void TheObligationStageActuallySatisfiesBothOfItsWindows()
    {
        var kernel = new BardPlanningKernel(60_000);
        var step = PlanCurriculum.Step(PlanCurriculumStage.Obligations);
        var limits = PlanCurriculum.LimitsFor(step, PlanOracleLimits.Small);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));
        Assert.True(PlanCurriculum.ApplyMechanicSurface(step.Stage, ref start));
        var injected = start.ObligationCount;
        Assert.True(injected >= 2, $"this stage is supposed to inject two windows, got {injected}");

        var result = PlanOracle.Solve(kernel, start, start.NowMs + step.HorizonMs, limits, buffer);
        Assert.Equal(PlanResultStatus.Feasible, result.Status);

        // 重放方案，取末端状态的义务进度（`PlanResult` 不暴露末端状态，所以自己走一遍）。
        var tail = start;
        foreach (var planned in result.Steps.ToArray())
        {
            if (planned.IsAdvance)
            {
                BardMechanics.AdvanceTo(ref tail, planned.AdvancedToMs);
                continue;
            }

            if (kernel.Apply(tail, planned.Action, out var next, out _))
                tail = next;
        }

        var satisfied = 0;
        for (var index = 0; index < tail.ObligationCount; index++)
        {
            if (tail.Obligations[index].IsSatisfied)
                satisfied++;
        }

        Assert.Equal(injected, satisfied);
    }

    /// <summary>
    /// **第 6 格的方案里必须真的出现带目标动作**（P3 第四/五次评审 N7）。
    ///
    /// <para>
    /// 评审原话：六格 `targeted = 0/0/0/0/0/0`，"含目标"这条退出条件在交付物上没有证据。
    /// </para>
    /// <para>
    /// 我查清根因**不是**代码缺陷：在这个内核 + `CreateStart` 起点上，
    /// `bestSelf = 400~460` 而 `bestHostile = 150~172.5`——"先铺自我 buff"确实是更优解，
    /// oracle 正确地选了它。而把自我 buff 真的耗尽（`burned=6`）之后，
    /// **两边都变成 0**——它们是同一份资源的两种用法，不是两条独立的路。
    /// </para>
    /// <para>
    /// **B1 修好之后，这一条自己就成立了。** 我原先以为要靠"注入一条指名目标动作的义务"
    /// 来强迫它（P3 第五次评审驳回了那个做法：`ActionObligation` 按定义要点名动作 id，
    /// 而课程表里点名 id 违反 §10.2 "不提供职业优先级"）。
    /// </para>
    /// <para>
    /// 评审的预测是对的：**修完 B1（推进边的被动收益），N7 会自己消失**。
    /// 根因是 oracle 系统性低估——丢弃推进区间里的 DoT 跳伤之后，
    /// "打一发目标技能再把时间推过去"的收益被少算，于是它永远竞争不过自我 buff。
    /// 补上那笔收益之后，第 6 格不点名任何 id 也自然出现 `hostile=1`。
    /// </para>
    /// <para>
    /// 判据两侧：① 注入后方案里 `targeted &gt; 0`；② **不注入时 `targeted == 0`**
    /// ——否则"被迫"这个说法不成立，测试会变成空转。
    /// </para>
    /// </summary>
    [Fact]
    public void TheObligationStageForcesATargetedActionIntoThePlan()
    {
        var kernel = new BardPlanningKernel(60_000);

        static int CountTargeted(IPlanningKernel kernel, PlanOracleLimits limits, in PlannerState state, long horizonMs)
        {
            var buffer = new PlanAction[PlanCapacity.CandidateActions];
            var result = PlanOracle.Solve(kernel, state, horizonMs, limits, buffer);
            if (result.Status != PlanResultStatus.Feasible)
                return -1;

            // **数的是第二段义务窗口 `[16_000, 18_000)` 里的落地次数，不是全局带目标动作数。**
            //
            // 修完"候选域里混进了已被替换的低级动作"之后，最优解在全局上**本来就有**
            // 7 发带目标动作（`3560` 伶牙俐齿连着刷），所以"注入前 0 / 注入后 >0"
            // 这个判据恒假——它量的是"场上有没有敌人"，不是"义务承不承重"。
            // 而第二段窗口是最干净的一格：基线里它 **0 次**，注入后变成 **1 次**（实测）。
            var targeted = 0;
            long now = 0;
            foreach (var step in result.Steps.ToArray())
            {
                if (step.IsAdvance)
                {
                    now = step.AdvancedToMs;
                    continue;
                }

                if (step.Action.IsWait)
                {
                    now = step.Action.WaitUntilMs;
                    continue;
                }

                if (!step.Action.Target.Enemy.IsNone && now >= 16_000 && now < 18_000)
                    targeted++;
            }

            return targeted;
        }

        var step = PlanCurriculum.Step(PlanCurriculumStage.Obligations);
        var limits = PlanCurriculum.LimitsFor(step, PlanOracleLimits.Small);

        // ② 不注入：没有带目标动作（这是"被迫"的前提）。
        var plain = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref plain, PlanTargetId.For(7UL, 1));
        var withoutInjection = CountTargeted(kernel, limits, plain, plain.NowMs + step.HorizonMs);
        Assert.Equal(0, withoutInjection);

        // ① 注入后：必须出现带目标动作。
        var injected = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref injected, PlanTargetId.For(7UL, 1));
        Assert.True(PlanCurriculum.ApplyMechanicSurface(step.Stage, ref injected));

        var withInjection = CountTargeted(kernel, limits, injected, injected.NowMs + step.HorizonMs);
        Assert.True(
            withInjection > 0,
            $"the obligation stage must force a targeted action into the plan, got {withInjection}");
    }
    /// <summary>
    /// **`PrimeSelfBuffs` 两发之间必须推进时间**（P3 第五次评审 N2'，变异 D 存活）。
    ///
    /// <para>
    /// 诗人动作全瞬发，`Apply` 之后 `NowMs` 不变、而 GCD 已进入冷却 ⇒
    /// 下一轮域里只剩等待。不推进的话预置**永远只打一发**
    /// （我实测过：`applied=1` 恒定，无论 `maxSteps` 多大）。
    /// </para>
    /// <para>
    /// 判据：`maxSteps = 6` 时必须真的打出 **多于 1** 发，且结束时刻前进了。
    /// 只断言"返回了步数"会被"打一发就退出"骗过——那正是变异 D 存活的原因。
    /// </para>
    /// </summary>
    [Fact]
    public void PrimingSelfBuffsAdvancesTimeBetweenActions()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));

        var startNow = state.NowMs;
        var applied = PlanCurriculum.PrimeSelfBuffs(kernel, ref state, maxSteps: 6);

        Assert.True(
            applied > 1,
            $"priming must apply more than one self-buff, got {applied}");
        Assert.True(
            state.NowMs > startNow,
            $"priming must advance the clock, still at {state.NowMs}");
    }}
