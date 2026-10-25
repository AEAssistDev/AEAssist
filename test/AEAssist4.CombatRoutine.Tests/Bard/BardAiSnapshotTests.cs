using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

// Iron Jaws 的爆发快照（D2）：双 DoT 还很健康时，爆发窗口里的重拍也应该进候选。
//
// 机制事实：DoT 在施加/刷新那一刻锁面板（`docs/combat-routine-simulator-fixtures.md`），
// 3G100 的双 DoT 落在三个增伤之前、之后没有重拍，所以 BV/RF/Raging 对这两条 DoT 的收益是 0。
// 代码事实（objective v2 §5）：**动作层已经没有战术 mask**，伶牙俐齿任何时候都是候选
// （只要 Ready + 玩家没禁）；"现在值不值得打"只由 `BardObservation.ExpectedPotency` 定价。
// 所以本文件的两条断言从"在不在候选"改成了"进不进 argmax"——旧版本的
// `IronJawsIsNotACandidateWhenNoBurstAndDotsAreHealthy` 在 v2 里必然为假（候选集不再看 DoT 剩余）。
//
// 前两条测试走真实观测链（`WorldFramePump` → `BardObservation`），不是手搓 `BardState`：
// 候选表与生产 `ResolveGcd` 是同一套 mask 与打分。
public class BardAiSnapshotTests
{
    static BardAiSnapshotTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void IronJawsIsACandidateWhenBurstIsActiveAndBothDotsAreHealthy()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        var frame = Observe(WorldWithBothDots(burst: true));
        policy.ResolveGcd(frame);

        Assert.Contains(BardAction.IronJaws, GcdCandidates(policy));
    }

    // v2 的**行为版本**：没有爆发 buff、两条 DoT 都健康（各剩约 40 秒）时，伶牙俐齿照样是候选
    // ——mask 只剩 "Ready + 控制"。它拿不到 argmax 的原因在估值表里：倍率恒 1 时快照口径的刷新增量为 0，
    // 所以它只剩 100 基础威力，打不过 220 的填充（旧 mask 替它做了这个判断）。
    // **不是**"从候选里删掉"：那是 v1 的写法，等于把一条战术判断藏在 mask 里。
    [Fact]
    public void IronJawsIsACandidateButNotChosenWhenNoBurstAndDotsAreHealthy()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        var frame = Observe(WorldWithBothDots(burst: false));
        policy.ResolveGcd(frame);

        Assert.Contains(BardAction.IronJaws, GcdCandidates(policy));
        Assert.True(policy.LastGcdCandidate != BardAction.IronJaws,
            $"the GCD lane chose Iron Jaws with healthy DoTs and no burst: {policy.LastGcdCandidate}");
    }

    // **必须补**是硬规则，不走搜索投票：军神期间双 DoT 里较短那条落进安全冗余（默认 2 秒）时，
    // GCD lane 直接改判成伶牙俐齿（`BardPolicy.EnsureSequenceDecision` 的覆盖）。这条世界是
    // "打了双 DoT、切到军神、一路推到狂风蚀箭只剩 1.5 秒"，没有任何 buff 参与，所以它只钉
    // `IronJawsMustRefresh` 的第二个场景。
    [Fact]
    public void IronJawsIsForcedWhenAnArmysPaeonDotIsInsideTheSafetyMargin()
    {
        var world = TrainingWorld.Create();
        Assert.True(Use(world, BardAction.Stormbite), "the dummy must accept Stormbite");
        world.Advance(2_500);
        Assert.True(Use(world, BardAction.CausticBite), "the dummy must accept Caustic Bite");
        world.Advance(2_500);
        Assert.True(Use(world, BardAction.ArmysPaeon), "the dummy must accept Army's Paeon");
        world.Advance(700);
        // 推到狂风蚀箭剩 ~1.5 秒（军神还在唱）。
        world.Advance(38_500);

        var policy = BardPolicy.Create(BardTuning.Prior);
        var frame = Observe(world);
        policy.ResolveGcd(frame);

        Assert.Equal(BardAction.IronJaws, policy.LastGcdCandidate);
    }

    [Fact]
    public void IronJawsRefreshInsideBurstRaisesDotDamage()
    {
        // 同一时刻、同一条 DoT 相位：唯一差别是重拍那一刻画面上有没有增伤/发动率 buff。
        var refreshed = WorldWithBothDots(burst: true);
        var control = WorldWithBothDots(burst: true);
        Assert.True(Use(refreshed, BardAction.IronJaws), "the dummy must accept Iron Jaws");

        var refreshedStock = refreshed.RemainingDotExpectedDamage;
        var controlStock = control.RemainingDotExpectedDamage;
        Assert.True(refreshedStock > 0d, "the refreshed world has no DoT stock");
        Assert.True(controlStock > 0d, "the control world has no DoT stock");

        // 两边的 DoT 都在目标身上，12 秒里的跳数相同；存量下降的差值只能来自快照倍率/发动率。
        refreshed.Advance(12_000);
        control.Advance(12_000);
        var refreshedDotDamage = refreshedStock - refreshed.RemainingDotExpectedDamage;
        var controlDotDamage = controlStock - control.RemainingDotExpectedDamage;

        Assert.True(refreshedDotDamage > controlDotDamage * 1.05d,
            $"snapshot did not raise DoT damage: refreshed={refreshedDotDamage:0.0} control={controlDotDamage:0.0}");
    }

    // 先双 DoT（各隔一个 GCD），再按需开猛者/战斗之声；返回时 GCD 已转好、buff 仍在。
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
            // oGCD 也有 600ms 动画锁：不推进世界就再交一发会被世界拒。
            world.Advance(700);
            Assert.True(Use(world, BardAction.BattleVoice), "the dummy must accept Battle Voice");
            world.Advance(700);
        }

        // 动画锁结束后 GCD 组与 oGCD 都再次可用（pull 跑道没有初始复唱）。
        world.Advance(100);
        return world;
    }

    // 与 `ForkStatusVisibilityTests` 同一套提交调用：自身技打自己、敌对技打木桩。
    private static bool Use(SimulatedCombatWorld world, BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        var target = def.Target == ActionTargetCompatibility.Hostile
            ? TrainingWorld.MainTargetObjectId
            : TrainingWorld.PartyMemberObjectId;
        return world.TryUseAction(def.CanonicalId, MemActionKind.Action, ResolvedActionTarget.ForObjectId(target))
            .Succeeded;
    }

    // 让这一份世界出版一帧，交给真实观测层；策略的首次观测锚点与世界时钟对齐（新开一场）。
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

        public string Name => "snapshot-capture";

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