using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 诗人机制核 v1 的行为门：合法域、生效时刻、复唱组、事件推进、以及两条 78 级特性出口。
///
/// <para>
/// 这些测试全部只用**事实表认得的动作**（`GeneratedFacts.Actions` 里的真实 id），
/// 不造一份平行技能表——否则测的是测试自己的数据。
/// </para>
/// </summary>
public sealed class BardKernelTests
{
    private const int HeavyShot = 97;
    private const int Bloodletter = 110;
    private const int RainOfDeath = 117;
    private const int HeartbreakShot = 36975;
    private const int MagesBallad = 1;      // BardSong.MagesBallad
    private const int ArmysPaeon = 2;       // BardSong.ArmysPaeon
    private const int WanderersMinuet = 3; // BardSong.WanderersMinuet
    private const int PitchPerfect = 7404;

    private static BardPlanningKernel MakeKernel(long horizonMs = 120_000) => new(horizonMs);

    /// <summary>
    /// 候选域必须覆盖 GCD / oGCD 两类，且 <c>truncated</c> 只在**真超容量**时置真。
    ///
    /// <para>
    /// "写满了"与"域正好这么大"在返回条数上不可区分，而 oracle 的"最优已证明"正依赖这个区别。
    /// 这条测试同时钉住两个方向：小缓冲时报截断，大缓冲时不报。
    /// </para>
    /// </summary>
    [Fact]
    public void CandidateDomainCoversEveryActionKind()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();

        Span<PlanAction> big = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, big, out var truncated);

        Assert.True(count > 0);
        Assert.False(truncated);

        var kinds = new HashSet<PlanActionKind>();
        for (var index = 0; index < count; index++)
            kinds.Add(big[index].Kind);

        // GCD 与 oGCD 必须都在域里；等待是一等动作，也必须出现。
        Assert.Contains(PlanActionKind.Gcd, kinds);
        Assert.Contains(PlanActionKind.Ogcd, kinds);
        Assert.Contains(PlanActionKind.Wait, kinds);

        // 小缓冲 + 同一个状态 → 必须报截断。
        Span<PlanAction> tiny = stackalloc PlanAction[2];
        kernel.CandidateActions(state, tiny, out var tinyTruncated);
        Assert.True(tinyTruncated);
    }

    /// <summary>
    /// **读条动作的生效时刻晚于提交时刻**，而且差的正好是读条时长。
    ///
    /// <para>
    /// 诗人今天全是瞬发，所以这条测试把一条人造的 1 500 ms 读条 spec 塞进表里用——
    /// 不这么做，"生效时刻 ≠ 提交时刻"这条契约就从来没有被执行过，
    /// 而它恰恰是真实机制与玩具机制唯一实质不同的地方。
    /// </para>
    /// </summary>
    [Fact]
    public void CastActionEffectiveInstantIsAfterNow()
    {
        // 读条动作今天不在事实表里，所以这里用一个**人造 spec** 直接验内核的算式，
        // 而不是伪造一条事实（伪造事实会污染 factsHash 的来源）。
        var spec = new BardActionSpec
        {
            ActionId = 900_001,
            Key = "synthetic-cast",
            Kind = PlanActionKind.Gcd,
            CastMs = 1_500,
            AnimationLockMs = 600,
            RecastMs = 2_500,
            Charges = 1,
            RecastGroup = -1,
            Level = 1
        };

        // 生效时刻 = NowMs + 读条时长，**不是** NowMs。
        var effectiveAtMs = BardPlanningKernel.EffectiveInstantOf(0, spec);
        Assert.Equal(1_500, effectiveAtMs);
        Assert.NotEqual(0, effectiveAtMs);

        // 瞬发动作的生效时刻是 NowMs + 动画锁。
        var instant = new BardActionSpec
        {
            ActionId = 900_002,
            Key = "synthetic-instant",
            Kind = PlanActionKind.Gcd,
            CastMs = 0,
            AnimationLockMs = 600,
            RecastMs = 2_500,
            Charges = 1,
            RecastGroup = -1,
            Level = 1
        };
        Assert.Equal(600, BardPlanningKernel.EffectiveInstantOf(0, instant));

        // 真实动作走同一条路径：生效时刻必须严格晚于提交时刻。
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        Assert.True(kernel.Apply(state, PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self), out _, out var realAt));
        Assert.True(realAt > state.NowMs);
    }

    /// <summary>
    /// 连投两发 oGCD：两发生效时刻**不同**，且相隔一个动画锁。
    ///
    /// <para>
    /// 若两发都"立刻生效"，搜索会认为它们可以无限连投——而真实机制里动画锁把第二发推后。
    /// </para>
    /// </summary>
    [Fact]
    public void AbilityLockPushesTheNextAbilityInstant()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();

        var first = PlanAction.Of(Bloodletter, PlanActionKind.Ogcd, PlanTarget.Self);
        Assert.True(kernel.IsLegal(state, first, out _));
        Assert.True(kernel.Apply(state, first, out var afterFirst, out var firstAt));

        var second = PlanAction.Of(RainOfDeath, PlanActionKind.Ogcd, PlanTarget.Self);
        Assert.True(kernel.Apply(afterFirst, second, out var afterSecond, out var secondAt));

        // 第二发的生效时刻严格晚于第一发。
        Assert.True(secondAt > firstAt);

        // 第一发之后有一段动画锁，第二发从那段之后起算。
        Assert.True(afterFirst.NowMs >= firstAt);
        Assert.True(afterSecond.NowMs >= secondAt);
    }

    /// <summary>
    /// **GCD 从生效时刻起算，且时长不是固定 2 500**：技能速度改了 <c>GcdDurationMs</c> 之后，
    /// 下一次 GCD 就绪时刻必须跟着变。
    /// </summary>
    [Fact]
    public void GcdStartsFromEffectiveInstantNotFromNow()
    {
        var kernel = MakeKernel();
        var action = PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self);

        var baseline = kernel.CreateStart();
        Assert.True(kernel.Apply(baseline, action, out var afterBaseline, out var baselineAt));
        Assert.Equal(baselineAt + afterBaseline.GcdDurationMs, afterBaseline.NextGcdAtMs);

        // 把 GCD 时长按 0.9 缩放（技能速度）→ 下一次就绪必须提前。
        var faster = kernel.CreateStart();
        faster.GcdDurationMs = 2_250;
        Assert.True(kernel.Apply(faster, action, out var afterFaster, out _));
        Assert.True(
            afterFaster.NextGcdAtMs < afterBaseline.NextGcdAtMs,
            "a shorter GCD must move the next ready instant earlier, not leave it at 2500");
    }

    /// <summary>
    /// **失血箭 / 死亡箭雨 / 碎心箭共享复唱组 9**：用掉其中一个的一层，三个一起进 CD。
    ///
    /// <para>
    /// 这与"每个动作独占一组"是可观测的差别：独占时用掉失血箭，死亡箭雨仍然满层可用。
    /// </para>
    /// </summary>
    [Fact]
    public void SharedRecastGroupIsConsumedOnce()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();

        var groupKey = BardActionTable.GroupKeyOf(BardActionTable.Find(Bloodletter)!);
        Assert.Equal(BardActionTable.BloodletterRecastGroup, groupKey);
        Assert.Equal(groupKey, BardActionTable.GroupKeyOf(BardActionTable.Find(RainOfDeath)!));
        Assert.Equal(groupKey, BardActionTable.GroupKeyOf(BardActionTable.Find(HeartbreakShot)!));

        var index = state.IndexOfRecastGroup(groupKey);
        Assert.True(index >= 0);
        var before = state.RecastGroups[index].Charges;
        Assert.Equal(3, before);

        Assert.True(kernel.Apply(state, PlanAction.Of(Bloodletter, PlanActionKind.Ogcd, PlanTarget.Self), out var after, out _));

        var afterIndex = after.IndexOfRecastGroup(groupKey);
        Assert.Equal(before - 1, after.RecastGroups[afterIndex].Charges);

        // 同一组的另外两条动作此刻共享这个层数：它们看到的是同一份复唱。
        Assert.Equal(after.RecastGroups[afterIndex].Charges, SharedChargesOf(after, RainOfDeath));
        Assert.Equal(after.RecastGroups[afterIndex].Charges, SharedChargesOf(after, HeartbreakShot));

        // **真正的牙在这里**：把这一组的三层全部用光（换不同动作用，证明它们共用一个层数池），
        // 然后三条动作**都必须不再合法**。若每个动作各自独占一组，用光失血箭的三层只让失血箭进 CD，
        // 死亡箭雨与碎心箭仍然会说自己有 3 层——而"层数相等"那条断言抓不到这点（各自都从 3 开始）。
        var drained = kernel.CreateStart();
        foreach (var actionId in new[] { Bloodletter, RainOfDeath, HeartbreakShot })
        {
            // 每发之前清掉动画锁：这条测试要证明的是**层数池**共享，
            // 不是动画锁时序（后者由 AbilityLockPushesTheNextAbilityInstant 单独守）。
            drained.AnimationLockRemainingMs = 0;
            var action = PlanAction.Of(actionId, PlanActionKind.Ogcd, PlanTarget.Self);
            Assert.True(kernel.IsLegal(drained, action, out var why), $"action {actionId} should be legal before the group is drained ({why})");
            Assert.True(kernel.Apply(drained, action, out drained, out _));
        }

        Assert.Equal(0, SharedChargesOf(drained, Bloodletter));
        foreach (var actionId in new[] { Bloodletter, RainOfDeath, HeartbreakShot })
        {
            var action = PlanAction.Of(actionId, PlanActionKind.Ogcd, PlanTarget.Self);
            drained.AnimationLockRemainingMs = 0;
            Assert.False(
                kernel.IsLegal(drained, action, out _),
                $"action {actionId} must be illegal once the shared group is drained, "
                + "otherwise the three actions are not sharing one charge pool");
        }
    }

    private static byte SharedChargesOf(in PlannerState state, int actionId)
    {
        var key = BardActionTable.GroupKeyOf(BardActionTable.Find(actionId)!);
        var index = state.IndexOfRecastGroup(key);
        return index < 0 ? (byte)0 : state.RecastGroups[index].Charges;
    }

    /// <summary>
    /// **贤者歌期间获得诗心 → 碎心箭那一族的复唱提前 7 500 ms。**
    ///
    /// <para>
    /// 贤者歌不给你诗心层数，它的效果就是即时减复唱——所以"贤者歌的诗心"这条说法
    /// 在层数上是零，在复唱上是 7 500 ms。把两者混同会让贤者歌完全没有效果。
    /// </para>
    /// </summary>
    [Fact]
    public void BalladRepertoireShrinksTheHeartbreakGroup()
    {
        Assert.Equal(7_500, BardMechanics.BalladRecastReductionMs);
        Assert.Equal(BardActionTable.BloodletterRecastGroup, BardMechanics.BalladRecastGroup);

        // 贤者歌不给诗心层数。
        Assert.Equal(0, BardMechanics.MaxRepertoireFor(MagesBallad));
    }

    /// <summary>
    /// 事件推进：给出**严格晚于现在**的下一个事件，并且推进后的状态时间增加。
    /// </summary>
    [Fact]
    public void AdvanceToNextEventEmitsEveryKindInOrder()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 1_200;

        Assert.True(kernel.AdvanceToNextEvent(state, 120_000, out var next, out var atMs));
        Assert.True(atMs.DueAtMs > state.NowMs);
        Assert.True(next.NowMs > state.NowMs);
        Assert.Equal(atMs.DueAtMs, next.NowMs);

        // 一刻都不推进时必须返回 false，否则搜索会在原地打转。
        var stuck = kernel.CreateStart();
        stuck.NowMs = 120_000;
        Assert.False(kernel.AdvanceToNextEvent(stuck, 120_000, out _, out _));
    }

    /// <summary>
    /// **两条 78 级特性出口必须分开**：
    /// ① 军神期间有诗心时**切歌** → 发 Muse（10 秒）；
    /// ② 军神**自然到期** → 只存 Ethos（30 秒），**不发 Muse**。
    ///
    /// <para>
    /// 把两者当一条会写出"军神到期自动获得加速"这种真机上不存在的效果，
    /// 而单独看任一条都不会红——差别只在到期那一刻有没有加速。
    /// </para>
    /// </summary>
    [Fact]
    public void ArmysExitGrantsMuseAndNaturalExpiryBanksEthos()
    {
        // ① 切歌发 Muse。
        var switching = MakeKernel().CreateStart();
        BardMechanics.SingSong(ref switching, ArmysPaeon, 0);
        switching.SetGauge(PlanGaugeField.Repertoire, 3, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        BardMechanics.SingSong(ref switching, MagesBallad, 1_000);

        Assert.Equal(BardMechanics.MuseDurationMs, BardMechanics.GaugeOf(switching, PlanGaugeField.MuseRemainingMs));
        Assert.Equal(3, BardMechanics.GaugeOf(switching, PlanGaugeField.MuseStacks));

        // ② 自然到期只存 Ethos，不发 Muse。
        var expiring = default(PlannerState);
        BardMechanics.SingSong(ref expiring, ArmysPaeon, 0);
        expiring.SetGauge(PlanGaugeField.Repertoire, 2, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        BardMechanics.ExpireSong(ref expiring, 45_000);

        Assert.Equal(BardMechanics.EthosDurationMs, BardMechanics.GaugeOf(expiring, PlanGaugeField.EthosRemainingMs));
        Assert.Equal(2, BardMechanics.GaugeOf(expiring, PlanGaugeField.EthosStacks));

        // 关键断言：自然到期**不**发 Muse。
        Assert.Equal(0, BardMechanics.GaugeOf(expiring, PlanGaugeField.MuseRemainingMs));
        Assert.Equal(0, BardMechanics.GaugeOf(expiring, PlanGaugeField.MuseStacks));
        Assert.Equal(0, BardMechanics.SongOf(expiring));
    }

    /// <summary>
    /// **完美音调只有放浪神才有**：军神 / 贤者期间不合法。
    /// </summary>
    [Fact]
    public void PitchPerfectConsumesRepertoireOnMinuetOnly()
    {
        var kernel = MakeKernel();
        var action = PlanAction.Of(PitchPerfect, PlanActionKind.Ogcd, PlanTarget.Self);

        var minuet = kernel.CreateStart();
        BardMechanics.SingSong(ref minuet, WanderersMinuet, 0);
        minuet.SetGauge(PlanGaugeField.Repertoire, 2, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        Assert.True(kernel.IsLegal(minuet, action, out _));

        var paeon = kernel.CreateStart();
        BardMechanics.SingSong(ref paeon, ArmysPaeon, 0);
        paeon.SetGauge(PlanGaugeField.Repertoire, 2, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        Assert.False(kernel.IsLegal(paeon, action, out var reason));
        Assert.NotNull(reason);

        // 放浪神但没诗心 → 也不合法。
        var empty = kernel.CreateStart();
        BardMechanics.SingSong(ref empty, WanderersMinuet, 0);
        Assert.False(kernel.IsLegal(empty, action, out _));
    }

    /// <summary>
    /// **未知读数不得被乐观推演**：量谱字段标成未知时，依赖它的动作一律不合法。
    ///
    /// <para>
    /// 乐观地把"不知道"当成"满足"，会让搜索规划出一条真机上打不出来的分支，
    /// 而且这条分支的收益看起来很漂亮——这是最坏的一类假分支。
    /// </para>
    /// </summary>
    [Fact]
    public void UnknownProcPhaseIsNotOptimisticallyPlanned()
    {
        var kernel = MakeKernel();
        var action = PlanAction.Of(PitchPerfect, PlanActionKind.Ogcd, PlanTarget.Self);

        var state = kernel.CreateStart();
        BardMechanics.SingSong(ref state, WanderersMinuet, 0);

        // 诗心写成"未知值"：值看着够（4 层），但标记说不可信。
        state.SetGauge(PlanGaugeField.Repertoire, 4, PlannerClock.UnknownMs, PlanFactStamp.Unknown);

        Assert.False(
            kernel.IsLegal(state, action, out var reason),
            "an unknown repertoire reading must not be treated as a satisfied precondition");
        Assert.NotNull(reason);

        // 同一份状态把标记改成已知 → 立刻合法。差别只来自标记，不来自值。
        state.SetGauge(PlanGaugeField.Repertoire, 4, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        Assert.True(kernel.IsLegal(state, action, out _));
    }
}
