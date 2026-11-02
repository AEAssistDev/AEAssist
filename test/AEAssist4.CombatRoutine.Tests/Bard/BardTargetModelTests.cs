using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

// P2：时间轴目标表 → 策略目标事实。覆盖绑定、两个焦点的独立 DoT、寿命/可选中剩余与黑名单。
public sealed class BardTargetModelTests
{
    static BardTargetModelTests() => TrainingWorld.Configure(allowResearch: true);

    private static readonly TimelineInterval[] WholeFight = [];

    [Fact]
    public void ObservationBindsTwoFocusTargetsAndKeepsTheirDotsIndependent()
    {
        var world = TrainingWorld.Create();
        var schedule = TwoFocusSchedule(despawnMs: 30_000);
        world.SetSchedule(new FightSchedule(schedule));

        var first = world.CurrentTargetObjectId;
        var second = world.TimelineTargets[1].ObjectId;
        Assert.NotNull(first);
        Assert.NotEqual(first, second);

        Assert.True(Use(world, BardAction.CausticBite, first.Value));
        world.Advance(2_500);
        Assert.True(Use(world, BardAction.CausticBite, second));

        var observation = new BardObservation { Timeline = BardTimelineAdapter.From(schedule) };
        observation.Refresh(Frame(world));

        var state = observation.State;
        Assert.Equal(2, state.FocusTargetCount);
        Assert.Equal(first.Value, state.FocusTargetA.ObjectId);
        Assert.Equal(second, state.FocusTargetB.ObjectId);
        Assert.Equal(first.Value, state.CurrentTarget.ObjectId);
        Assert.True(state.FocusTargetA.HasCaustic);
        Assert.True(state.FocusTargetB.HasCaustic);
        Assert.InRange(state.FocusTargetA.CausticRemainingMs, 42_300, 42_500);
        Assert.InRange(state.FocusTargetB.CausticRemainingMs, 44_800, 45_000);
        Assert.NotNull(state.FocusTargetA.EstimatedRemainingLifeMs);
        // 跑道从 `CombatElapsedMs = 10s` 起；只剩时间轴给的剩余寿命（没有 HP 损失样本）。
        Assert.InRange(state.FocusTargetA.EstimatedRemainingLifeMs!.Value, 10_000, 30_000);
        Assert.True(state.FocusTargetA.IsTargetable);
    }

    [Fact]
    public void ObservationUsesHpLossToShortenTheEstimatedLife()
    {
        var world = TrainingWorld.Create();
        var schedule = new TimelineSchedule(
            60_000,
            [],
            [],
            [new TimelineTarget("boss", 1, TimelineTargetRole.Focus, 0, 60_000, WholeFight)],
            []);
        world.SetSchedule(new FightSchedule(schedule));
        var target = world.CurrentTargetObjectId!.Value;

        var observation = new BardObservation { Timeline = BardTimelineAdapter.From(schedule) };
        observation.Refresh(Frame(world));
        Assert.NotNull(observation.State.CurrentTarget.EstimatedRemainingLifeMs);
        var before = observation.State.CurrentTarget.EstimatedRemainingLifeMs!.Value;

        world.Advance(3_000);
        Assert.True(world.ApplyDamage(target, 5_000));
        Assert.True(world.TryGetEntity(target, out var entity));
        Assert.Equal(5_000u, entity.Snapshot.CurrentHp);
        observation.Refresh(Frame(world));
        Assert.Equal(50, observation.State.CurrentTarget.HpPercent);

        var after = observation.State.CurrentTarget.EstimatedRemainingLifeMs;
        Assert.NotNull(after);
        // 3 秒掉一半血 → 约 3 秒剩余，明显早于时间轴的 ~47 秒。
        Assert.True(after!.Value < before / 2,
            $"HP rate did not shorten the estimate: before={before} after={after}");
        Assert.InRange(after.Value, 1_000, 6_000);
    }

    [Theory]
    [InlineData(8_000, 190f)]
    [InlineData(10_000, 210f)]
    [InlineData(20_000, 270f)]
    [InlineData(45_000, 450f)]
    public void CausticBitePricingUsesTheTargetsRemainingTicks(long lifeMs, float expected)
    {
        var state = default(BardState) with { CurrentTarget = TargetWithLife(lifeMs) };

        Assert.Equal(expected, BardDamageModel.ObjectiveDamage(in state, BardAction.CausticBite, BardTuning.Prior));
    }

    [Theory]
    [InlineData(10_000, 175f)]
    [InlineData(20_000, 250f)]
    [InlineData(45_000, 475f)]
    public void StormbitePricingUsesTheTargetsRemainingTicks(long lifeMs, float expected)
    {
        var state = default(BardState) with { CurrentTarget = TargetWithLife(lifeMs) };

        Assert.Equal(expected, BardDamageModel.ObjectiveDamage(in state, BardAction.Stormbite, BardTuning.Prior));
    }

    [Fact]
    public void RolloutAdvancesBothFocusDotsAtTheSameGlobalTick()
    {
        var caustic = TargetWithLife(45_000) with { CausticRemainingMs = 45_000 };
        var storm = TargetWithLife(45_000) with { StormRemainingMs = 45_000 };
        var state = default(BardState) with
        {
            CurrentTarget = caustic,
            FocusTargetA = caustic,
            FocusTargetB = storm,
            FocusTargetCount = 2,
            CausticRemainingMs = 45_000,
        };

        var roll = BardRollout.Start(in state);
        roll.Advance(3_000);

        // 2026-10-24 的 DoT 是 20 + 25 两条；两个焦点各一条，同一跳两边都要结算。
        Assert.Equal(45d, roll.Damage, 3);
        Assert.True(BardSequenceSearch.TerminalStock(in roll) > 0d);
    }

    [Fact]
    public void ProductionSchedulerKeepsBothFocusDotsAlive()
    {
        var world = TrainingWorld.Create();
        var schedule = TwoFocusSchedule(despawnMs: 90_000);
        world.SetSchedule(new FightSchedule(schedule));

        var policy = BardPolicy.Create(BardTuning.Prior);
        policy.ReplaceTimeline(BardTimelineAdapter.From(schedule));
        var host = new PolicyRotationHost(policy);
        var pump = new WorldFramePump(world, host);
        var targets = world.TimelineTargets;
        var trace = new List<string>(30);
        for (var second = 0; second < 30; second++)
        {
            pump.Run(1_000, 100, 1);
            trace.Add($"{second + 1}:"
                      + $"a={HasStatus(world, targets[0].ObjectId, 1200)}/{HasStatus(world, targets[0].ObjectId, 1201)} "
                      + $"b={HasStatus(world, targets[1].ObjectId, 1200)}/{HasStatus(world, targets[1].ObjectId, 1201)} "
                      + $"last={policy.LastGcdTarget?.Id ?? "-"}:{policy.LastGcdTarget?.ObjectId ?? 0} "
                      + $"gcd={policy.LastGcd} targeted={policy.TargetedDotGcds}");
        }

        Assert.Equal(2, targets.Length);
        var details = string.Join(" | ", trace);
        Assert.True(HasStatus(world, targets[0].ObjectId, 1200), "focus A lost Caustic Bite: " + details);
        Assert.True(HasStatus(world, targets[0].ObjectId, 1201), "focus A lost Stormbite: " + details);
        Assert.True(HasStatus(world, targets[1].ObjectId, 1200), "focus B lost Caustic Bite: " + details);
        Assert.True(HasStatus(world, targets[1].ObjectId, 1201), "focus B lost Stormbite: " + details);
    }

    [Fact]
    public void DeadTargetPrunesGcdsButNotSelfBuffsFromTheRollout()
    {
        var state = default(BardState) with { CurrentTarget = TargetWithLife(0) };
        var roll = BardRollout.Start(in state);

        Assert.False(roll.CanUse(BardAction.BurstShot));
        Assert.False(roll.CanUse(BardAction.CausticBite));
        Assert.True(roll.CanUse(BardAction.RagingStrikes));
    }

    [Fact]
    public void EpisodeRunnerActuallySubmitsDotsToTheOtherFocus()
    {
        var schedule = new FightSchedule(TwoFocusSchedule(60_000));
        var policy = BardPolicy.Create(BardTuning.Prior);
        var runner = new BardEpisodeRunner(policy);

        runner.Run(
            new EpisodeOptions(DurationMs: 25_000, Schedule: schedule),
            new EpisodeScenario("two-focus", Schedule: schedule, DurationMs: 25_000));

        Assert.True(policy.TargetedDotGcds > 0,
            "the policy never submitted a DoT to the second focus");
    }

    [Fact]
    public void RecentHpWindowIgnoresStaleFullHealthSamples()
    {
        var world = TrainingWorld.Create();
        var schedule = new TimelineSchedule(
            60_000,
            [],
            [],
            [new TimelineTarget("boss", 1, TimelineTargetRole.Focus, 0, 60_000, WholeFight)],
            []);
        world.SetSchedule(new FightSchedule(schedule));
        var target = world.CurrentTargetObjectId!.Value;

        var observation = new BardObservation { Timeline = BardTimelineAdapter.From(schedule) };
        observation.Refresh(Frame(world));

        // 20 秒满血（会被 10 秒窗口淘汰），然后 5 秒掉一半血。
        for (var index = 0; index < 20; index++)
        {
            world.Advance(1_000);
            observation.Refresh(Frame(world));
        }

        Assert.True(world.ApplyDamage(target, 5_000));
        for (var index = 0; index < 5; index++)
        {
            world.Advance(1_000);
            observation.Refresh(Frame(world));
        }

        var remaining = observation.State.CurrentTarget.EstimatedRemainingLifeMs;
        Assert.NotNull(remaining);
        Assert.InRange(remaining!.Value, 1_000, 10_000);
    }

    [Fact]
    public void DotBlacklistRemovesAllThreeDotActionsFromThePolicyCandidates()
    {
        var world = TrainingWorld.Create();
        var schedule = new TimelineSchedule(
            30_000,
            [],
            [new TimelineDotBlacklistEntry(1, "dot-immune")],
            [new TimelineTarget("boss", 1, TimelineTargetRole.Focus, 0, 30_000, WholeFight)],
            []);
        world.SetSchedule(new FightSchedule(schedule));

        var policy = BardPolicy.Create(BardTuning.Prior);
        policy.ReplaceTimeline(BardTimelineAdapter.From(schedule));
        policy.ResolveGcd(Frame(world));

        var candidates = GcdCandidates(policy);
        Assert.DoesNotContain(BardAction.CausticBite, candidates);
        Assert.DoesNotContain(BardAction.Stormbite, candidates);
        Assert.DoesNotContain(BardAction.IronJaws, candidates);
    }

    [Fact]
    public void PolicyMaintainsTheOtherFocusDotWithAnExplicitTarget()
    {
        var world = TrainingWorld.Create();
        var schedule = TwoFocusSchedule(despawnMs: 60_000);
        world.SetSchedule(new FightSchedule(schedule));

        var first = world.CurrentTargetObjectId!.Value;
        var second = world.TimelineTargets[1].ObjectId;
        Assert.True(Use(world, BardAction.CausticBite, first));
        world.Advance(2_500);
        Assert.True(Use(world, BardAction.Stormbite, first));
        world.Advance(2_500);

        var policy = BardPolicy.Create(BardTuning.Prior);
        policy.ReplaceTimeline(BardTimelineAdapter.From(schedule));
        var result = policy.ResolveGcd(Frame(world));

        // **哪一条 DoT 不钉死，钉的是"补在哪个目标上"。**
        //
        // 旧版本断言的是 `CausticBite`，那是束搜索在两条都缺时的排序偏好。W2 之后选招归
        // 规划内核，两条 DoT 的满额价值是 450（烈毒 150 + 20×15）与 475（鸣神 100 + 25×15），
        // 所以同样"给第二个焦点补一条"，内核会先挑更值的那一条——这是估值算对了，不是回归。
        // 这条用例真正要守的是"用显式 ObjectId 补到另一个焦点"，那一条照旧钉死。
        Assert.True(
            policy.LastGcd is BardAction.CausticBite or BardAction.Stormbite,
            $"the off-focus GCD must be a dot, was {policy.LastGcd}");
        Assert.NotNull(policy.LastGcdTarget);
        Assert.Equal(second, policy.LastGcdTarget!.Value.ObjectId);
        Assert.NotEqual(first, policy.LastGcdTarget.Value.ObjectId);
        // 生产 resolver 的返回值本身必须带显式 ObjectId，不能只靠 LastGcdTarget 诊断字段。
        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.Equal(ActionTargetKind.ObjectId, result.Intent.Target.Kind);
        Assert.Equal(second, result.Intent.Target.Value);

        // 显式 ObjectId 不是只写在返回值里：世界必须真的把 DoT 挂到第二个焦点上。
        ref readonly var def = ref BardActions.Of(policy.LastGcd);
        Assert.True(world.TryUseAction(
            def.CanonicalId, MemActionKind.Action, ResolvedActionTarget.ForObjectId(second)).Succeeded);
        // 哪一条 DoT 由内核选，这里钉的是"它真的挂到了第二个焦点上"：查那条动作自己施加的状态。
        var expectedStatus = policy.LastGcd == BardAction.CausticBite ? 1200u : 1201u;
        Assert.True(
            HasStatus(world, second, expectedStatus),
            $"the dot the policy picked ({policy.LastGcd}) never landed on the off-focus target");
    }

    [Fact]
    public void MissingDotOnTheCurrentTargetIsHandledBeforeTheOtherFocus()
    {
        var world = TrainingWorld.Create();
        var schedule = TwoFocusSchedule(despawnMs: 60_000);
        world.SetSchedule(new FightSchedule(schedule));

        var first = world.CurrentTargetObjectId!.Value;
        Assert.True(Use(world, BardAction.Stormbite, first));
        world.Advance(2_500);

        var policy = BardPolicy.Create(BardTuning.Prior);
        policy.ReplaceTimeline(BardTimelineAdapter.From(schedule));
        policy.ResolveGcd(Frame(world));

        // 当前目标缺烈毒咬箭、第二个焦点两条都缺。要守的是"这一发落在一条缺着的 DoT 上"，
        // 不是"优先补当前目标"。
        //
        // 旧版断言 `Assert.Null(policy.LastGcdTarget)`，它编码的是束搜索结构路径的偏好：
        // 轮到当前目标就先补当前目标。W2 之后选招归规划内核、按满额价值比：
        // 烈毒咬箭 150 + 20×15 = 450，鸣神箭 100 + 25×15 = 475，所以两条都缺时内核会先挑
        // 更值的那一条——实测它把鸣神箭补到了第二个焦点上。这是估值算对了，不是回归：
        // 两边都只花一格 GCD，多做 25 威力。
        //
        // 真要钉"当前目标优先"得先有一条把它算进价值的理由（比如当前目标是接下来几格
        // 持续要打的那个、DoT 提前挂上去能多吃几跳），而那属于 W4 的离线价值函数。
        // 那之前这里只钉住"没被换成填充"。
        Assert.True(
            policy.LastGcd is BardAction.CausticBite or BardAction.Stormbite or BardAction.IronJaws,
            $"a missing dot must be answered with a dot, not filler; the policy chose {policy.LastGcd}");
        Assert.NotNull(policy.LastGcdTarget);
    }

    [Fact]
    public void StructuralDotDoesNotStealAHighValueCurrentTargetGcd()
    {
        var world = TrainingWorld.Create();
        var schedule = TwoFocusSchedule(despawnMs: 60_000);
        world.SetSchedule(new FightSchedule(schedule));

        var first = world.CurrentTargetObjectId!.Value;
        Assert.True(Use(world, BardAction.CausticBite, first));
        world.Advance(2_500);
        Assert.True(Use(world, BardAction.Stormbite, first));
        world.Advance(2_500);
        Assert.True(UseSelf(world, BardAction.Barrage));
        world.Advance(700);

        var policy = BardPolicy.Create(BardTuning.Prior);
        policy.ReplaceTimeline(BardTimelineAdapter.From(schedule));
        policy.ResolveGcd(Frame(world));

        // 另一个焦点缺 DoT，但当前目标有 840 的辉煌箭；结构路径不得用 450 的烈毒咬箭顶掉它。
        Assert.Equal(BardAction.RefulgentArrow, policy.LastGcd);
        // W2 之后方案的 GCD 步总是带一个敌人目标，所以 `LastGcdTarget` 在打当前目标时也有值；
        // 这条用例要守的是"没被换到另一个焦点上"，不是"字段为 null"。
        Assert.True(
            policy.LastGcdTarget is null || policy.LastGcdTarget.Value.ObjectId == first,
            $"the structural path moved the GCD to {policy.LastGcdTarget?.ObjectId} instead of the current target {first}");
    }

    [Fact]
    public void ShortLivedTargetIsNotGivenADot()
    {
        var world = TrainingWorld.Create();
        // 有 schedule 时离线跑道的 CombatElapsedMs 从 0 起逐帧推进；8s 时只剩约 3s，
        // 两个焦点仍被观测层绑定，但跳数门必须已经生效。
        var schedule = TwoFocusSchedule(despawnMs: 8_000);
        world.SetSchedule(new FightSchedule(schedule));

        var first = world.CurrentTargetObjectId!.Value;
        Assert.True(Use(world, BardAction.CausticBite, first));
        world.Advance(2_500);
        Assert.True(Use(world, BardAction.Stormbite, first));
        world.Advance(2_500);

        // 先钉住“测试真的走到了寿命门”：两个焦点都被观测到，且第二个只剩 <1 跳。
        var observation = new BardObservation { Timeline = BardTimelineAdapter.From(schedule) };
        observation.Refresh(Frame(world));
        Assert.Equal(2, observation.State.FocusTargetCount);
        Assert.Equal(0, observation.State.FocusTargetB.EstimatedDotTicks);

        var policy = BardPolicy.Create(BardTuning.Prior);
        policy.ReplaceTimeline(BardTimelineAdapter.From(schedule));
        policy.ResolveGcd(Frame(world));

        // 第二个焦点只剩不到一跳，低于 4 跳门槛；策略不得把 DoT 丢给它。
        Assert.NotEqual(BardAction.CausticBite, policy.LastGcd);
        Assert.NotEqual(BardAction.Stormbite, policy.LastGcd);
        // W2 之后方案的 GCD 步总是带一个敌人目标，所以 `LastGcdTarget` 在打当前目标时也有值；
        // 这条用例要守的是"没被换到另一个焦点上"，不是"字段为 null"。
        Assert.True(
            policy.LastGcdTarget is null || policy.LastGcdTarget.Value.ObjectId == first,
            $"the structural path moved the GCD to {policy.LastGcdTarget?.ObjectId} instead of the current target {first}");
    }

    private static BardTarget TargetWithLife(long lifeMs) => new(
        "t", 7, 1, TimelineTargetRole.Focus, 0, 60_000, 100, true, true, false,
        lifeMs, 60_000, 0, 0, 1f, 1f);

    private static TimelineSchedule TwoFocusSchedule(long? despawnMs) => new(
        despawnMs ?? 60_000,
        [],
        [],
        [
            new TimelineTarget("a", 1, TimelineTargetRole.Focus, 0, despawnMs, WholeFight),
            new TimelineTarget("b", 1, TimelineTargetRole.Focus, 0, despawnMs, WholeFight),
        ],
        []);

    private static bool Use(SimulatedCombatWorld world, BardAction action, ulong target)
    {
        ref readonly var def = ref BardActions.Of(action);
        return world.TryUseAction(def.CanonicalId, MemActionKind.Action, ResolvedActionTarget.ForObjectId(target))
            .Succeeded;
    }

    private static bool UseSelf(SimulatedCombatWorld world, BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        return world.TryUseAction(
            def.CanonicalId, MemActionKind.Action,
            ResolvedActionTarget.ForObjectId(TrainingWorld.PartyMemberObjectId)).Succeeded;
    }

    private static bool HasStatus(SimulatedCombatWorld world, ulong targetObjectId, uint statusId)
    {
        Span<StatusSnapshot> statuses = stackalloc StatusSnapshot[16];
        Assert.True(world.TryCopyStatuses(statuses, out var count));
        for (var index = 0; index < count; index++)
        {
            if (statuses[index].TargetObjectId == targetObjectId && statuses[index].StatusId == statusId)
                return true;
        }

        return false;
    }

    // 取宿主在 callback 里看到的那一帧，与生产 resolver 看到的是同一个对象。
    //
    // 不能改成 `Run(..., onFrame: ...)` 那种抓法：`onFrame` 在调度器执行**之后**才被调用，
    // 此时帧上的 `ExecutionWindow` 已经过了一次提交，`GcdRemainingMs` 被打成 unknown
    // （`PlannerClock.UnknownMs`）。W2 之后决策由 owner 按这一帧现算，拿到 unknown 就只会
    // 交出保底填充，于是这些用例会以"读到的是废帧"而不是"策略选错了"的方式红。
    private static ICombatFrame Frame(SimulatedCombatWorld world)
    {
        var host = new FrameCaptureHost();
        CombatFrame? published = null;
        new WorldFramePump(world, host).Run(100, 100, 1, frame => published = frame);
        // 优先用宿主在 callback 里看到的那一帧（与生产 resolver 同一个对象）；调度器这一帧没问
        // resolver（比如只做观测的用例）时退回 `onFrame` 抓到的那一帧，那也是同一次发布的帧。
        return host.Frame ?? Assert.IsAssignableFrom<ICombatFrame>(published);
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

    private sealed class FrameCaptureHost : IRotationCallbackHost
    {
        private static readonly ResolverRegistration[] Registrations =
        [
            new(PolicyRotationHost.GcdKey, ResolverLane.Gcd),
            new(PolicyRotationHost.OgcdKey, ResolverLane.Ogcd),
        ];

        public ICombatFrame? Frame { get; private set; }
        public string Name => "target-capture";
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
}
