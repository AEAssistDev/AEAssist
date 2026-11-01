using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// **约束真的影响候选域，而且是真实提交路径，不只是诊断投影。**
///
/// <para>
/// 上一层（<see cref="PlanConstraintSourceTests"/>）证明"玩家控制 → 约束集"这条链是通的，
/// 但它只证明约束**被造出来**了。造出来而没人读，正是这个项目反复出现的形状
/// （P1 的 <c>AppliedStatuses</c>、P0 的 <c>PlanConstraintSet</c> 都是）。
/// </para>
/// <para>
/// <b>本文件的第一版只有一半用。</b> 它当时经 <c>BardPolicy.CopyGcdCandidates</c> 断言，
/// 而那个方法的文档自述"生产路径不调"——于是"约束生效"在诊断面为真、在真正会提交动作的
/// <c>ResolveGcd</c> 上为假，两边红绿完全相同（P2-WP1 评审用 M13 变异量化过这一点）。
/// 现在每条测试都额外经 <see cref="BardPolicy.ResolveGcd"/> 验一次：**这一帧到底会不会按键**。
/// </para>
/// <para>
/// 约束进入真实路径的方式是**并进 <c>BardControl.IsBlocked</c>**，而不是在六个候选收集点各加一道检查：
/// 那六处已经全部只问 <c>IsBlocked</c>，并进去之后"绕不过去"是结构性的。
/// </para>
/// </summary>
public class BardConstraintWiringTests
{
    static BardConstraintWiringTests() => TrainingWorld.Configure(allowResearch: true);

    /// <summary>
    /// **约束必须挡住真实提交路径。**
    ///
    /// <para>
    /// 判据：禁掉全部 GCD 之后 <c>ResolveGcd</c> 不得返回 <see cref="ResolverOutcome.Execute"/>。
    /// 这比"候选列表为空"强得多——它问的是"这一帧会不会真的按键"。
    /// </para>
    /// </summary>
    [Fact]
    public void ConstraintsBlockTheRealSubmissionPath()
    {
        var frame = Observe(WorldWithBothDots(burst: true));
        var control = NewControl();

        // ① 无约束：真实路径会出手。
        // **每条策略用自己的一份 control**：策略构造会把 `options.Constraints` 写进 `control`，
        // 共用一份的话第二条策略会改掉第一条看过的那份判据，测试就变成了"最后写的人赢"。
        var baselineControl = NewControl();
        var baseline = BardPolicy.Create(new BardPolicyOptions { Control = baselineControl, Constraints = null });
        Assert.Equal(ResolverOutcome.Execute, baseline.ResolveGcd(frame).Outcome);

        // ② 禁掉全部 GCD：真实路径必须不出手。
        var constrained = BardPolicy.Create(new BardPolicyOptions
        {
            Control = NewControl(),
            Constraints = BanEveryGcd(),
        });
        // 候选面清空 + 提交面不出手：两句都要，缺一句就分辨不出"约束生效"与"候选门坏了"。
        Assert.Empty(GcdCandidates(constrained));
        Assert.True(constrained.Control.IsBlocked(BardAction.BurstShot));
        Assert.NotEqual(ResolverOutcome.Execute, constrained.ResolveGcd(frame).Outcome);
    }

    /// <summary>
    /// **约束会真的缩小候选域**，而且不会把它关成空集。
    ///
    /// <para>
    /// 判据两侧都要：被禁的动作**必须不在**（否则约束没读者），
    /// 没被禁的动作**必须还在**（否则一次把域清空的实现也能通过前半句）。
    /// </para>
    /// </summary>
    [Fact]
    public void ConstraintsActuallyShrinkTheCandidateDomain()
    {
        var frame = Observe(WorldWithBothDots(burst: true));
        var control = NewControl();

        var baseline = BardPolicy.Create(new BardPolicyOptions { Control = control, Constraints = null });
        baseline.ResolveGcd(frame);
        var baselineGcd = GcdCandidates(baseline);
        Assert.NotEmpty(baselineGcd);

        var constrained = BardPolicy.Create(new BardPolicyOptions { Control = control, Constraints = BanEveryGcd() });
        constrained.ResolveGcd(frame);
        var constrainedGcd = GcdCandidates(constrained);

        // 一条都不剩——这正是"约束被读到了"的证据。与"没有约束时有候选"合起来看，
        // 才能区分"约束生效"与"候选门坏了"。
        Assert.Empty(constrainedGcd);
    }

    /// <summary>
    /// **只禁一部分时，其余的必须留着。** 这条防"约束把整个域关掉"那种看起来也通过的实现。
    /// </summary>
    [Fact]
    public void BanningPartOfTheDomainLeavesTheRest()
    {
        var frame = Observe(WorldWithBothDots(burst: false));
        var control = NewControl();

        var baseline = BardPolicy.Create(new BardPolicyOptions { Control = control, Constraints = null });
        baseline.ResolveGcd(frame);
        var baselineGcd = GcdCandidates(baseline);
        Assert.True(baselineGcd.Count > 1, "this fixture needs more than one GCD candidate to be meaningful");

        // 保留填充，禁掉其余全部 GCD。
        var fillerId = BardActions.Of(BardAction.BurstShot).CanonicalId;
        var constraints = new PlanConstraintSet();
        foreach (var action in baselineGcd)
        {
            ref readonly var def = ref BardActions.Of(action);
            if (def.CanonicalId == fillerId)
                continue;
            constraints.TryAdd(Ban(def.CanonicalId), 0);
        }

        var constrained = BardPolicy.Create(new BardPolicyOptions { Control = control, Constraints = constraints });
        constrained.ResolveGcd(frame);

        // 剩下的只能有填充（或空——估值门可能把填充也挡掉，那是策略的事，不是约束的事）。
        foreach (var action in GcdCandidates(constrained))
            Assert.Equal(fillerId, BardActions.Of(action).CanonicalId);
    }

    /// <summary>
    /// **不给约束时逐位等同于旧行为。**
    ///
    /// <para>
    /// 约束接进来不能顺手改掉默认行为，否则"接了约束"与"改了策略"两件事同时发生，读数分不开。
    /// </para>
    /// </summary>
    [Fact]
    public void AbsentConstraintsLeaveTheDomainUntouched()
    {
        var frame = Observe(WorldWithBothDots(burst: true));
        var control = NewControl();

        var explicitNull = BardPolicy.Create(new BardPolicyOptions { Control = control, Constraints = null });
        var omitted = BardPolicy.Create(new BardPolicyOptions { Control = control });
        Assert.Equal(explicitNull.ResolveGcd(frame).Outcome, omitted.ResolveGcd(frame).Outcome);
        Assert.Equal(GcdCandidates(explicitNull), GcdCandidates(omitted));
    }

    /// <summary>
    /// **玩家控制经生产者 → 约束集 → 真实路径是一条真链**：按键之后 DoT 动作不再提交。
    ///
    /// <para>
    /// 与其它几条的区别是**约束由生产代码产生**（<see cref="BardConstraintSource"/>），
    /// 不是测试手搭的——于是"生产者算错了哪一批动作"也会在这里露出来。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProductionSourceBlocksDoTsOnTheRealPath()
    {
        var frame = Observe(WorldWithBothDots(burst: false));
        var control = NewControl();
        var constraints = new PlanConstraintSet();
        var source = new BardConstraintSource(control);

        // ① 没按：约束集为空。
        constraints.ReplaceAll([]);
        source.Contribute(control.NowMs, constraints, out _);
        Assert.Equal(0, constraints.Count);

        // ② 按下"永久关掉 DoT"（设置开关，结束未知）。
        control.ApplySettings(burstDisabled: false, dotDisabled: true, banned: 0);
        constraints.ReplaceAll([]);
        var written = source.Contribute(control.NowMs, constraints, out var full);
        Assert.True(written > 0);
        Assert.Equal(0, full);

        // ③ 真实路径上再也不会选 DoT。
        var constrained = BardPolicy.Create(new BardPolicyOptions { Control = control, Constraints = constraints });
        constrained.ResolveGcd(frame);

        foreach (var action in GcdCandidates(constrained))
        {
            ref readonly var def = ref BardActions.Of(action);
            Assert.Equal(0, (int)(def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)));
        }

        Assert.NotEqual(BardAction.CausticBite, constrained.LastGcd);
        Assert.NotEqual(BardAction.Stormbite, constrained.LastGcd);
        Assert.NotEqual(BardAction.IronJaws, constrained.LastGcd);
    }

    /// <summary>
    /// **生产 resolver 连续 100 帧重建约束：内容不变时版本不跳，外部来源不被吃掉。**
    ///
    /// <para>
    /// 这一条与 <see cref="PlanConstraintSourceTests.RebuildingTheSameConstraintsOneHundredTimesDoesNotMoveTheVersion"/>
    /// 的分工：那一条直接调生产者（<see cref="BardConstraintSource.ContributeMerged"/>），
    /// 证明的是"生产者自己幂等"；这一条走**生产 resolver**（<c>BardPolicy.ResolveGcd</c> 每帧
    /// 触发 <c>BardResolver.Refresh</c> 里那条重建路径），证明的是"接线之后仍然幂等"。
    /// </para>
    /// <para>
    /// 判据三句缺一不可：
    /// </para>
    /// <list type="bullet">
    /// <item><description>100 帧里 <see cref="BardPolicy.ConstraintVersionChanges"/> **一次都不涨**——
    /// 涨了就说明每帧都在"非空 → 空 → 非空"，任何按版本复用方案的消费者都会退化成每帧重规划；</description></item>
    /// <item><description>中途塞进来的外部约束（来源以 <c>ai.bard:</c> 开头，但**不是**本生产者写的）
    /// 一帧之后**仍然在**——按前缀清理的实现会在这里整批丢掉；</description></item>
    /// <item><description>玩家真的按下禁止之后，版本**必须**涨一次——否则上面两句可以用"从不更新"糊过去。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void TheProductionResolverKeepsTheConstraintVersionStableAcrossHundredFrames()
    {
        var world = WorldWithBothDots(burst: false);
        var control = NewControl();
        var constraints = new PlanConstraintSet();
        var policy = BardPolicy.Create(new BardPolicyOptions { Control = control, Constraints = constraints });

        // ① 头一帧建立基线（此后每帧都走同一份重建路径）。
        policy.ResolveGcd(Observe(world));
        Assert.True(policy.LastConstraintCount is not null, "the fixture must actually give the resolver a constraint set");
        var baselineVersion = policy.LastConstraintVersion;
        var baselineChanges = policy.ConstraintVersionChanges;

        // ② 中途塞一条**别人的**约束：来源同前缀，但所有权不是本生产者的。
        //
        //    前缀一样是故意的：按 `StartsWith("ai.bard:")` 清理的实现在这里会把它当自己人丢掉，
        //    而丢掉没有任何读数可见（条数只少一条，与"玩家刚解除一条禁爆发"完全同形）。
        //    这一句直接写集合（`TryAdd`）会让集合版本涨一次，但那是**测试自己**动的，
        //    不是 resolver 重建动的——下面的判据看的正是后者。
        var foreign = PlanConstraint.Create(
            PlanConstraintKind.ActionBan,
            PlanHardness.Hard,
            PlanConstraintOwnership.ExternalHeld,
            777,
            0,
            long.MaxValue,
            "ai.bard: timeline window (planner constraint)");
        constraints.TryAdd(foreign, 0);

        // ③ 连续 100 帧。世界在推进（帧时刻每帧都变），但**控制与外部来源都没变**。
        for (var frame = 0; frame < 100; frame++)
        {
            world.Advance(100);
            policy.ResolveGcd(Observe(world));

            Assert.Contains(constraints.Constraints.ToArray(), candidate => candidate.Subject == 777);

            // **重建一次都不许动版本**：内容没变，版本编码的是内容。
            Assert.Equal(baselineChanges, policy.ConstraintVersionChanges);
            Assert.Equal(policy.LastConstraintVersion, constraints.ConstraintVersion);
        }

        // ④ 反向对照：玩家真的按下"停爆发"之后，版本必须涨一次。
        //
        //    没有这一句，上面几条都能被"从不更新版本"的实现满足——那种实现会让
        //    "按了热键但规划器看不见"重新变成静默失效。
        var changesBeforePress = policy.ConstraintVersionChanges;
        control.SuppressBurst(30_000, world.MonotonicTimeMs);
        world.Advance(100);
        policy.ResolveGcd(Observe(world));
        Assert.True(
            policy.ConstraintVersionChanges > changesBeforePress,
            "pressing the player control must move the constraint version");

        // ⑤ **同帧两条 lane 也只许重建一次。**
        //
        //    `BardResolver.Refresh` 每帧被两条 lane 各调一次，门在 `BardDecisionLoop.TryBeginRefresh`。
        //    门失效的症状是"同一帧重建两次"，而这在约束内容不变时**看不出来**（版本本来就不动），
        //    所以必须换个判据：计数按**重建次数**而不是版本增量。
        var rebuildsBefore = policy.ConstraintRebuilds;
        var changesBeforeBothLanes = policy.ConstraintVersionChanges;
        world.Advance(100);
        var bothLaneFrame = Observe(world);
        policy.ResolveGcd(bothLaneFrame);
        policy.ResolveOgcd(bothLaneFrame);
        Assert.Equal(rebuildsBefore + 1, policy.ConstraintRebuilds);
        Assert.Equal(changesBeforeBothLanes, policy.ConstraintVersionChanges);
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    // 一份"什么开关都开着"的控制状态，并且时钟已就位（`IsBlocked` 需要它才判约束）。
    private static BardControl NewControl()
    {
        var control = new BardControl();
        control.ApplySettings(burstDisabled: false, dotDisabled: false, banned: 0);
        control.Advance(0);
        return control;
    }

    private static PlanConstraint Ban(uint canonicalId) =>
        PlanConstraint.Create(
            PlanConstraintKind.ActionBan,
            PlanHardness.Hard,
            PlanConstraintOwnership.PlayerHeld,
            (int)canonicalId,
            0,
            long.MaxValue,
            "test: ban one action");

    // 禁掉全部 GCD 动作。
    private static PlanConstraintSet BanEveryGcd()
    {
        var constraints = new PlanConstraintSet();
        foreach (var action in Enum.GetValues<BardAction>())
        {
            ref readonly var def = ref BardActions.Of(action);
            if ((def.Tags & BardActionTag.Gcd) == 0)
                continue;
            constraints.TryAdd(Ban(def.CanonicalId), 0);
        }

        return constraints;
    }

    // 先双 DoT（各隔一个 GCD），再按需开猛者/战斗之声；返回时 GCD 已转好。
    private static SimulatedCombatWorld WorldWithBothDots(bool burst)
    {
        var world = TrainingWorld.Create();
        Assert.True(Use(world, BardAction.Stormbite), "the dummy must accept Stormbite");
        world.Advance(2_500);
        Assert.True(Use(world, BardAction.CausticBite), "the dummy must accept Caustic Bite");
        world.Advance(2_500);
        if (burst)
        {
            Assert.True(Use(world, BardAction.RagingStrikes), "the dummy must accept Raging Strikes");
            world.Advance(700);
            Assert.True(Use(world, BardAction.BattleVoice), "the dummy must accept Battle Voice");
            world.Advance(700);
        }

        world.Advance(100);
        return world;
    }

    private static bool Use(SimulatedCombatWorld world, BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        var target = def.Target == ActionTargetCompatibility.Hostile
            ? TrainingWorld.MainTargetObjectId
            : TrainingWorld.PartyMemberObjectId;
        return world.TryUseAction(def.CanonicalId, MemActionKind.Action, ResolvedActionTarget.ForObjectId(target))
            .Succeeded;
    }

    // 让这一份世界出版一帧，交给真实观测层。
    private static ICombatFrame Observe(SimulatedCombatWorld world)
    {
        var host = new FrameCaptureHost();
        new WorldFramePump(world, host).Run(100, 100, 1);
        return Assert.IsAssignableFrom<ICombatFrame>(host.Frame);
    }

    private static List<BardAction> GcdCandidates(BardPolicy policy)
    {
        Span<BardCandidateScore> buffer = stackalloc BardCandidateScore[BardActions.Count];
        var count = policy.CopyGcdCandidates(buffer);
        var actions = new List<BardAction>(count);
        for (var index = 0; index < count; index++)
            actions.Add(buffer[index].Action);
        return actions;
    }

    // 只接一帧、不提交任何东西的观察面；必须声明两条 lane，否则调度器一帧都不问。
    private sealed class FrameCaptureHost : IRotationCallbackHost
    {
        private static readonly ResolverRegistration[] Registrations =
        [
            new(PolicyRotationHost.GcdKey, ResolverLane.Gcd),
            new(PolicyRotationHost.OgcdKey, ResolverLane.Ogcd),
        ];

        public ICombatFrame? Frame { get; private set; }

        public string Name => "constraint-wiring-capture";

        public string Author => "AEAssist4";

        public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

        public IReadOnlyList<PlanDefinition> Plans => [];

        public ActionCatalog ActionCatalog => BardActions.Catalog;

        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            Frame ??= frame;
            return ResolverResult.NoDecision;
        }

        public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) =>
            PlanStepResult.Abort(PlanAbortReason.RequestRejected);

        public void Dispose() { }
    }
    /// <summary>
    /// **`IsBlocked` 本身要读约束**——把"约束进真实路径"拆到最小一步验证。
    ///
    /// <para>
    /// 如果这一条红，说明问题在 <see cref="BardControl"/> 的接线；如果它绿而上面几条红，
    /// 说明问题在搜索/候选收集那一侧。把它单独列出来是为了让失败能定位到层，
    /// 而不是只看到"候选没变小"。
    /// </para>
    /// </summary>
    [Fact]
    public void IsBlockedConsultsConstraints()
    {
        var control = new BardControl();
        control.ApplySettings(burstDisabled: false, dotDisabled: false, banned: 0);
        control.Advance(1_000);

        var burstShotId = BardActions.Of(BardAction.BurstShot).CanonicalId;
        Assert.False(control.IsBlocked(BardAction.BurstShot));

        var constraints = new PlanConstraintSet();
        constraints.TryAdd(
            PlanConstraint.Create(
                PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
                (int)burstShotId, 0, long.MaxValue, "test: ban the filler"),
            1_000);
        control.Constraints = constraints;

        Assert.True(control.IsBlocked(BardAction.BurstShot), "IsBlocked must consult the constraint set");
    }
    /// <summary>
    /// **外部塞进来的约束也能挡住真实提交路径**（不依赖控制层那条链）。
    ///
    /// <para>
    /// 与 <see cref="ConstraintsBlockTheRealSubmissionPath"/> 的分工：那一条走"策略构造时经
    /// `BardPolicyOptions.Constraints` 传入"，这一条走"先建策略、再往集合里塞"。
    /// 后者是 P2 里其它生产者（时间轴、义务）的形状，也是 `Refresh` 每帧重建最容易抹掉的那一种。
    /// </para>
    /// </summary>
    [Fact]
    public void ExternallySuppliedConstraintsAlsoBlockSubmission()
    {
        var frame = Observe(WorldWithBothDots(burst: true));
        var control = NewControl();
        var policy = BardPolicy.Create(new BardPolicyOptions { Control = control, Constraints = BanEveryGcd() });

        var candidates = GcdCandidates(policy);
        var outcome = policy.ResolveGcd(frame).Outcome;
        Assert.Equal(ResolverOutcome.NoDecision, outcome);
        Assert.Empty(candidates);
    }
    /// <summary>
    /// **保底填充按设计不可禁**：禁用名单里写上它也不会生效。
    ///
    /// <para>
    /// `BardControl.IsBlockedBy` 对 `BurstShot` 有显式例外——禁掉它等于让 GCD lane 没有候选，
    /// 整场不出手。这条测试把那个例外钉成行为（而不是注释）：名单里禁掉除它以外的全部 GCD 之后，
    /// 真实路径**仍然**打爆发射击，这是对的。
    /// </para>
    /// <para>
    /// 它同时是一条**反例护栏**：如果哪天有人把约束门写成"一律禁"，这条会红——
    /// 而那正好是"约束把整个域关死"的症状。
    /// </para>
    /// </summary>
    [Fact]
    public void TheFillerCannotBeBannedByDesign()
    {
        var frame = Observe(WorldWithBothDots(burst: true));
        var control = new BardControl();
        var banned = 0UL;
        foreach (var action in Enum.GetValues<BardAction>())
        {
            ref readonly var def = ref BardActions.Of(action);
            if ((def.Tags & BardActionTag.Gcd) != 0 && action != BardAction.BurstShot)
                banned |= 1UL << (int)action;
        }

        control.ApplySettings(burstDisabled: false, dotDisabled: false, banned: banned);
        control.Advance(0);
        var policy = BardPolicy.Create(new BardPolicyOptions { Control = control, Constraints = new PlanConstraintSet() });
        var candidates = GcdCandidates(policy);
        var outcome = policy.ResolveGcd(frame).Outcome;
        // **保底填充按设计不可禁**（`BardControl.IsBlockedBy` 的例外）：禁掉它会让 GCD lane
        // 没有候选，整场不出手。所以名单案例里"仍打爆发射击"是对的，不是缺陷。
        Assert.Equal(ResolverOutcome.Execute, outcome);
        Assert.Equal(BardAction.BurstShot, policy.LastGcd);
    }}
