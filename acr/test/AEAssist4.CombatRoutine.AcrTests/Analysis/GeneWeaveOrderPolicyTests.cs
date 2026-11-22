using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `weave-order` 基因注入点的语义门。
//
// 为什么值得单独一组断言：`analyze gene-miner` 的所有 oGCD 结论都建立在"包装器只改一列字节"这句话上。
// 如果空参数的包装器会改口、或者它连 GCD 车道也一起改，配对读数就把包装器自己的偏差算成了基因的收益。
// 这里把四条边界钉住：空参数一次都不改口、族级偏好真的改口、GCD 车道一个字节不动、
// 收益 ≤ 0 的偏好项不被越过（生产贪心不织，包装器也不织）。
public class GeneWeaveOrderPolicyTests
{
    // 两个动作的规范 id（`BardActions.Of(...).CanonicalId` 的同值），只服务本文件的候选域。
    private const int RadiantFinale = 25785;
    private const int EmpyrealArrow = 3558;

    /// <summary>
    /// 空参数的包装器是恒等变换：选中项、`Applied` 都与没有包装器时一致。
    /// 这是配对报告里「包装器等价性对照」那一行的单测版本。
    /// </summary>
    [Fact]
    public void EmptyOrderNeverChangesItsMind()
    {
        var candidates = Domain();
        var inner = new FixedPolicy(BardAction.EmpyrealArrow);
        var wrapper = new GeneWeaveOrderPolicy(inner, GeneWeaveOrder.None);

        Assert.True(GeneWeaveOrder.None.IsEmpty);
        Assert.True(wrapper.TrySelect(
            default, candidates, PlanActionKind.Ogcd, default, out var choice));
        Assert.Equal(BardAction.EmpyrealArrow, choice.Catalog);
        Assert.Equal(0, wrapper.Applied);
        Assert.Equal(1, wrapper.OgcdDecisions);
    }

    /// <summary>
    /// 族级偏好（buff 先于 damage-ogcd）在 oGCD 车道上真的改口：内层选了九天，包装器改交光明神。
    /// </summary>
    [Fact]
    public void PreferenceOverridesTheGreedyChoiceOnTheOgcdLane()
    {
        var candidates = Domain();
        var wrapper = new GeneWeaveOrderPolicy(
            new FixedPolicy(BardAction.EmpyrealArrow),
            GeneWeaveOrder.Family(GeneFamily.Buff, GeneFamily.DamageOgcd));

        Assert.True(wrapper.TrySelect(
            default, candidates, PlanActionKind.Ogcd, default, out var choice));
        Assert.Equal(BardAction.RadiantFinale, choice.Catalog);
        Assert.Equal(1, wrapper.Applied);
    }

    /// <summary>
    /// GCD 车道不受影响：同一条偏好在 GCD 车道上一个字节都不改，也不计 oGCD 决策点。
    /// </summary>
    [Fact]
    public void GcdLaneIsNeverTouched()
    {
        var candidates = Domain();
        var wrapper = new GeneWeaveOrderPolicy(
            new FixedPolicy(BardAction.EmpyrealArrow),
            GeneWeaveOrder.Family(GeneFamily.Buff, GeneFamily.DamageOgcd));

        Assert.True(wrapper.TrySelect(
            default, candidates, PlanActionKind.Gcd, default, out var choice));
        Assert.Equal(BardAction.EmpyrealArrow, choice.Catalog);
        Assert.Equal(0, wrapper.Applied);
        Assert.Equal(0, wrapper.OgcdDecisions);
    }

    /// <summary>
    /// 偏好项收益 ≤ 0 时不越过生产语义：贪心不织的时刻，包装器也不织。
    /// </summary>
    [Fact]
    public void ZeroGainPreferenceIsIgnored()
    {
        GreedyCandidate[] candidates =
        [
            new(
                BardAction.RadiantFinale,
                PlanAction.Of(RadiantFinale, PlanActionKind.Ogcd, PlanTarget.Self),
                0f),
            new(
                BardAction.EmpyrealArrow,
                PlanAction.Of(EmpyrealArrow, PlanActionKind.Ogcd, PlanTarget.Self),
                400f)
        ];
        var wrapper = new GeneWeaveOrderPolicy(
            new FixedPolicy(BardAction.EmpyrealArrow),
            GeneWeaveOrder.Family(GeneFamily.Buff, GeneFamily.DamageOgcd));

        Assert.True(wrapper.TrySelect(
            default, candidates, PlanActionKind.Ogcd, default, out var choice));
        Assert.Equal(BardAction.EmpyrealArrow, choice.Catalog);
        Assert.Equal(0, wrapper.Applied);
    }

    /// <summary>
    /// 等价性对照的装配与生产默认同构：生产路径不传约束集，对照臂只多一个**空**约束集，
    /// 排班（`Schedule`）逐项相同。哪天有人给对照臂塞了真约束，这条立刻红。
    /// </summary>
    [Fact]
    public void ControlArmOnlyDiffersByAnEmptyConstraintSet()
    {
        var episode = new EpisodeOptions(150_000, 100, 2);
        var production = episode.ToPolicyOptions();
        var control = production with { Constraints = new PlanConstraintSet() };

        Assert.Null(production.Constraints);
        Assert.NotNull(control.Constraints);
        Assert.Equal(0, control.Constraints!.Count);
        Assert.Equal(production.Schedule, control.Schedule);
        Assert.Equal(production.ConstraintProfile, control.ConstraintProfile);
    }

    /// <summary>
    /// 端到端版本：同一场 episode，装上"空参数包装器 + 空约束集"与完全不装，`Summary()`
    /// （含 objective 与全部 M0 读数）逐字节相同。报告里「包装器等价性对照」那一行就是它跑出来的东西。
    /// </summary>
    [Fact]
    public void EmptyWrapperEpisodeMatchesThePlainProductionEpisode()
    {
        var episode = new EpisodeOptions(150_000, 100, 2);
        var scenario = EpisodeScenario.Free;
        var plainOptions = episode.ToPolicyOptions();
        var constraints = new PlanConstraintSet();
        var geneOptions = plainOptions with
        {
            Constraints = constraints,
            Policy = new GeneWeaveOrderPolicy(
                new GreedyPolicy(constraints, plainOptions.ConstraintProfile),
                GeneWeaveOrder.None)
        };

        var plain = Runner(plainOptions, episode).Run(episode, scenario);
        var wrapped = Runner(geneOptions, episode).Run(episode, scenario);

        Assert.Equal(plain.ObjectiveValue, wrapped.ObjectiveValue);
        Assert.Equal(plain.Summary(), wrapped.Summary());
    }

    // 与 `GenePairing.RunEpisode` 同一条装配（默认 opener、默认动画锁档、无扰动）。
    private static BardEpisodeRunner Runner(BardPolicyOptions options, in EpisodeOptions episode) =>
        new(
            BardPolicy.Create(options),
            episode.OpenerPlanKey,
            episode.PullReady,
            skillSpeed: episode.SkillSpeed,
            lockProfile: episode.LockProfile);

    // 候选域：一个 buff oGCD 加一个更高收益的 damage oGCD，两者都是正收益、目录序 buff 在前。
    private static GreedyCandidate[] Domain() =>
    [
        new(
            BardAction.RadiantFinale,
            PlanAction.Of(RadiantFinale, PlanActionKind.Ogcd, PlanTarget.Self),
            100f),
        new(
            BardAction.EmpyrealArrow,
            PlanAction.Of(EmpyrealArrow, PlanActionKind.Ogcd, PlanTarget.Self),
            400f)
    ];

    // 内层替身：固定交出给定动作的那个候选，模拟"生产贪心已经选定"。
    private sealed class FixedPolicy : IPolicyProvider
    {
        private readonly BardAction _action;

        public FixedPolicy(BardAction action) => _action = action;

        public bool TrySelect(
            in PlannerState state,
            ReadOnlySpan<GreedyCandidate> candidates,
            PlanActionKind lane,
            in WeaveCapacityFact weave,
            out GreedyCandidate choice)
        {
            foreach (var candidate in candidates)
            {
                if (candidate.Catalog != _action)
                    continue;
                choice = candidate;
                return true;
            }

            choice = default;
            return false;
        }
    }
}
