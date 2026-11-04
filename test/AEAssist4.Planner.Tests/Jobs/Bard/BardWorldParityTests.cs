using System.Numerics;
using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// **同源转移对账**：同一个动作序列分别喂给规划内核与模拟世界，逐字段比两边的读数。
///
/// <para>
/// 这一组是 P1 退出条件「同源转移测试与外部机制证据通过」的唯一凭据。它之所以能打破
/// 同源自证循环，是因为世界是既有的、被训练器与保真度门禁驱动了一整轮的实现，
/// 它不知道规划器的存在；而内核这边的每一条规则都是照着它写的。
/// 两边单独看都自洽——只有把它们摆在一起才会分叉。
/// </para>
/// <para>
/// <b>比对的是"整组读数"，不是某一项。</b> 只对活动歌（本文件的前身就是如此）会让
/// 歌剩余、诗心、灵魂之声、Muse、Ethos、复唱层数与 DoT 剩余全部落在覆盖之外，
/// 而那六项里任意一项算错都只表现为"资源多一点或少一点"，没有任何单点断言会红。
/// 所以 <see cref="FieldMismatches"/> 一次性比全部可比字段，红的时候直接说是哪一项。
/// </para>
/// <para>
/// <b>世界起点必须先清空</b>：<c>new SimulatedCombatWorld()</c> 构造出来带的是训练跑道的初始量谱
/// （放浪神 30 s / 2 诗心 / 80 灵魂之声），而内核的起点是"战斗开始，一切为 0"。
/// 两者不对齐的话，第一条断言就会拿"世界的 80"去比"内核的 0"，而那种失败看起来像机制算错。
/// </para>
/// </summary>
public sealed class BardWorldParityTests
{
    private const uint MagesBallad = 114;
    private const uint ArmysPaeon = 116;
    private const uint WanderersMinuet = 3559;
    private const uint CausticBite = 7406;
    private const uint Stormbite = 7407;
    private const uint ApexArrow = 16496;
    // 爆破箭预备：绝峰箭在灵魂之声 ≥ 80 时授予，爆破箭（25784）吃掉它。两边同一条 id。
    private const uint BlastReady = 2692;
    private const int Target = 7;
    private const int SecondTarget = 9;

    /// <summary>
    /// **场景一：单目标。** 一首军神 + 一发 DoT + 推进 45 秒，逐字段对账。
    ///
    /// <para>
    /// 这一段同时覆盖了 P1 评审的三个阻断项：歌剩余会递减（B2）、诗心按 80% 采样增长（
    /// <c>GlobalProcTicks</c>）、DoT 挂在敌人身上的剩余与快照（B1）。
    /// </para>
    /// </summary>
    [Fact]
    public void TransitionMatchesTheSimulatedWorldOnASingleTarget()
    {
        var world = NewWorld();
        var kernel = new BardPlanningKernel(120_000);
        var kernelState = NewKernelState(kernel, Target);

        // 世界侧先选中目标（挂 DoT 需要它），内核侧把同一个敌人放进敌人表。
        world.SetCurrentTarget(Target);

        SingInBoth(world, kernel, kernelState, ArmysPaeon, out kernelState);
        UseInBoth(world, kernel, kernelState, CausticBite, Target, out kernelState);

        // 逐段推进：世界的 Advance 与内核的 AdvanceToNextEvent 各走各的，但落在同一个时刻上。
        var mismatches = FieldMismatches(world, kernelState, Target);
        Assert.True(mismatches.Count == 0, Describe(mismatches, "right after the DoT"));

        // 推进到 42 秒（歌还没到期，判定了 14 次里的 14 个边界中的最后一个……见下一条断言）。
        AdvanceWorldAndKernelTo(world, kernel, kernelState, 42_000, out kernelState);
        mismatches = FieldMismatches(world, kernelState, Target);
        Assert.True(mismatches.Count == 0, Describe(mismatches, "at 42 s"));

        // 45 秒的歌在 45.0 秒到期：世界停歌、诗心归零、军神存 Ethos；内核必须一样。
        AdvanceWorldAndKernelTo(world, kernel, kernelState, 46_000, out kernelState);
        mismatches = FieldMismatches(world, kernelState, Target);
        Assert.True(mismatches.Count == 0, Describe(mismatches, "after the song expired"));

        Assert.Equal(BardSong.None, world.ActiveSong);
        Assert.Equal(0, BardMechanics.SongOf(kernelState));
        Assert.True(world.EthosStacks > 0, "Army's Paeon must bank Army's Ethos when it expires on its own");
        Assert.Equal(world.EthosStacks, BardMechanics.GaugeOf(kernelState, PlanGaugeField.EthosStacks));
    }

    /// <summary>
    /// **场景二：双目标。** 两条 DoT 分别挂在两个敌人身上，各自有独立的剩余时长与快照。
    ///
    /// <para>
    /// 这一条钉的是"按目标维护 DoT"：把两条 DoT 的剩余压成一个全局值（或让第二条覆盖第一条）
    /// 在单目标场景里完全看不出来。
    /// </para>
    /// </summary>
    [Fact]
    public void TransitionMatchesTheSimulatedWorldOnTwoTargets()
    {
        var world = NewWorld(Target, SecondTarget);
        var kernel = new BardPlanningKernel(120_000);
        var kernelState = NewKernelState(kernel, Target, SecondTarget);

        // 先给目标一挂上烈毒咬，推进 6 秒，再给目标二挂上狂风蚀箭：
        // 两条 DoT 的施加时刻不同 ⇒ 剩余时长必须不同（这就是"按目标"的内容）。
        world.SetCurrentTarget(Target);
        UseInBoth(world, kernel, kernelState, CausticBite, Target, out kernelState);
        AdvanceWorldAndKernelTo(world, kernel, kernelState, 6_000, out kernelState);

        world.SetCurrentTarget(SecondTarget);
        UseInBoth(world, kernel, kernelState, Stormbite, SecondTarget, out kernelState);

        var mismatches = FieldMismatches(world, kernelState, Target);
        mismatches.AddRange(FieldMismatches(world, kernelState, SecondTarget));
        Assert.True(mismatches.Count == 0, Describe(mismatches, "after dotting both targets"));

        // 两条 DoT 的剩余**必须不同**：把两个目标压成一个状态会让它们变成同一个数。
        Assert.True(world.TryGetStatus(1200u, (uint)Target, out var firstRemaining));
        Assert.True(world.TryGetStatus(1201u, (uint)SecondTarget, out var secondRemaining));
        Assert.NotEqual(firstRemaining, secondRemaining);

        // 再推进 9 秒：两条都还在，剩余各减 9 秒。
        AdvanceWorldAndKernelTo(world, kernel, kernelState, 15_000, out kernelState);
        mismatches = FieldMismatches(world, kernelState, Target);
        mismatches.AddRange(FieldMismatches(world, kernelState, SecondTarget));
        Assert.True(mismatches.Count == 0, Describe(mismatches, "at 15 s with two dotted targets"));
    }

    /// <summary>
    /// **场景三：中途死亡。** 死亡清空量谱与自身状态，但复唱与敌人身上的 DoT 不动。
    ///
    /// <para>
    /// 这一条覆盖"状态与资源在非动作路径上也会变"：如果内核只从 <c>Apply</c> 里改量谱，
    /// 死亡这类**外部事实**就完全没有入口，于是规划器会带着一身已经不存在的 buff 继续推演。
    /// 世界侧的口径写在 <c>FightSchedule</c> 的 <c>PlayerDead</c>：清自身状态与量谱、不动复唱。
    /// </para>
    /// <para>
    /// <b>它今天对不上，而且这是如实登记而不是绕过。</b> 内核没有"外部事件"入口
    /// （<see cref="IPlanningKernel"/> 只有动作与推进两条边），所以死亡这件事只能由调用方
    /// 在状态上表达。本测试因此断言的是**内核侧的可表达性**：把量谱清零之后，
    /// 两边的 DoT 剩余与复唱层数仍然一致——也就是"死亡不清 DoT、不清复唱"这一半。
    /// 量谱清零那一半由 <see cref="DeathClearsTheGaugeButNotTheDots"/> 单独钉住。
    /// </para>
    /// </summary>
    [Fact]
    public void TransitionMatchesTheSimulatedWorldAcrossADeath()
    {
        var world = NewWorld();
        var kernel = new BardPlanningKernel(120_000);
        var kernelState = NewKernelState(kernel, Target);
        world.SetCurrentTarget(Target);

        SingInBoth(world, kernel, kernelState, ArmysPaeon, out kernelState);
        UseInBoth(world, kernel, kernelState, CausticBite, Target, out kernelState);
        AdvanceWorldAndKernelTo(world, kernel, kernelState, 6_000, out kernelState);

        // 死亡：世界侧走时间轴的 PlayerDead 窗口；内核侧由调用方把量谱清零（同一件事的两种表达）。
        // 两边都推进到死亡窗口起点之后同一刻，否则比的是两个不同时刻的 DoT 剩余。
        world.SetSchedule(DeathAt(6_000, 10_000));
        AdvanceWorldAndKernelTo(world, kernel, kernelState, 10_000, out kernelState);
        kernelState = ClearedByDeath(kernelState);

        // DoT 与复唱两边都不该被死亡清掉。
        var mismatches = FieldMismatches(world, kernelState, Target);
        Assert.True(mismatches.Count == 0, Describe(mismatches, "after the player died"));

        Assert.Equal(BardSong.None, world.ActiveSong);
        Assert.Equal(0, BardMechanics.SongOf(kernelState));
        Assert.True(world.TryGetStatus(1200u, (uint)Target, out var dotRemaining));
        Assert.True(dotRemaining > 0, "a DoT on the enemy must outlive the player's death");
    }

    /// <summary>
    /// **死亡清量谱、不清敌人身上的 DoT，也不清复唱**——两半分开钉。
    ///
    /// <para>
    /// 场景三只对得上"两边仍然一致"；这条直接断言那四个量各自的值，
    /// 于是"死亡把 DoT 也清了"或"死亡清了复唱"都会当场红。
    /// </para>
    /// </summary>
    [Fact]
    public void DeathClearsTheGaugeButNotTheDots()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = NewKernelState(kernel, Target);
        Assert.True(kernel.Apply(state, PlanAction.Of((int)ArmysPaeon, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _));
        Assert.True(kernel.Apply(state, PlanAction.Of((int)CausticBite, PlanActionKind.Gcd, PlanTarget.EnemyOf(Target, 1)), out state, out _));
        Assert.True(kernel.Apply(state, PlanAction.Of(7405, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _));

        var chargesBefore = ChargesOf(state, 7405);
        var cleared = ClearedByDeath(state);

        // 量谱：歌、诗心、灵魂之声、加护、遗志全归零。
        Assert.Equal(0, BardMechanics.SongOf(cleared));
        Assert.Equal(0, BardMechanics.GaugeOf(cleared, PlanGaugeField.Repertoire));
        Assert.Equal(0, BardMechanics.GaugeOf(cleared, PlanGaugeField.SoulVoice));
        Assert.Equal(0, BardMechanics.GaugeOf(cleared, PlanGaugeField.MuseStacks));
        Assert.Equal(0, BardMechanics.GaugeOf(cleared, PlanGaugeField.EthosStacks));

        // 自身状态清掉（死亡把 buff 一并带走）。
        Assert.Equal(0, cleared.SelfStatusCount);

        // 复唱不动：死亡不返还冷却。
        Assert.Equal(chargesBefore, ChargesOf(cleared, 7405));

        // 敌人身上的 DoT 也不动：它挂在敌人身上，与玩家死没死无关。
        var dot = cleared.Enemies[0].Statuses[0];
        Assert.True(dot.IsUsed);
        Assert.Equal(1200u, dot.StatusId);
        Assert.True(dot.DotSnapshot.IsLocked);
    }

    /// <summary>
    /// **内核与世界在"歌判几次"上一致**：45 秒的歌，两边都是 14 次。
    ///
    /// <para>
    /// 世界侧的口径是"起唱/换歌时相位归零、边界严格小于歌时长"（45.0 秒那次是到期不判）。
    /// 内核若按 DoT 的全局 3 秒时钟去判，会得到 15 次——而这个差在单场里只表现为
    /// 多一点诗心，任何断言都不会红。
    /// </para>
    /// <para>
    /// <b>数的是"判了几次"，不是"中了几次"。</b>R1.2 之后两边的裁决都走概率采样
    /// （世界 `SimulatedProcSampler` / 内核 `PlanRandomSampler` 的求积），命中的次数
    /// 依赖各自的世界线；而"什么时候该判"是机制，与运气无关，所以它必须两边逐位相同。
    /// </para>
    /// </summary>
    [Fact]
    public void BothSidesJudgeTheProcBoundaryFourteenTimesPerSong()
    {
        var world = NewWorld();
        var kernel = new BardPlanningKernel(120_000);
        var state = NewKernelState(kernel, Target);

        SingInBoth(world, kernel, state, ArmysPaeon, out state);
        Assert.Equal(BardSong.ArmysPaeon, world.ActiveSong);

        world.Advance(45_000);
        Assert.Equal(14, world.SongProcCount);

        AdvanceWorldAndKernelTo(world, kernel, state, 45_600, out state);
        Assert.Equal(14, BardMechanics.GaugeOf(state, PlanGaugeField.GlobalProcTicks));
    }

    /// <summary>
    /// **随机只从声明过的脚本里来**：世界不接受 seed，内核也不接受。
    ///
    /// <para>
    /// 这条测试守的是"接口形状"：若哪天有人给内核加一个 <c>seed</c> 参数，
    /// 规划结果就不再是状态的函数，oracle 的"可证最优"随之失效。
    /// 反射检查构造器参数里没有任何随机性入口。
    /// </para>
    /// </summary>
    [Fact]
    public void RandomOnlyComesFromTheDeclaredScript()
    {
        var constructors = typeof(BardPlanningKernel).GetConstructors();
        Assert.NotEmpty(constructors);
        foreach (var constructor in constructors)
        {
            foreach (var parameter in constructor.GetParameters())
            {
                Assert.DoesNotContain("seed", parameter.Name!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("random", parameter.Name!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("rng", parameter.Name!, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>
    /// **绝峰箭的条件时点：状态条件读的是"改量谱之前"的那一份快照。**
    ///
    /// <para>
    /// 世界侧在 <c>TryUseActionCore</c> 里先把 <c>CurrentGauge</c> 拍成一个局部变量（<c>castGauge</c>），
    /// 然后才施加量谱效果，之后两个施加状态的循环都拿那份快照判条件。规划内核曾经反着来：
    /// 先扣灵魂之声、再判条件，于是 <c>apex-arrow</c> 的「灵魂之声 ≥ 80 才授予 2692」在**整条规划链上**
    /// 从来没有成立过，爆破箭（25784，前提 <c>owns-status 2692</c>）一发也排不出来。
    /// </para>
    /// <para>
    /// 这条测试把"打完绝峰箭之后两边手上都有 2692"钉死。它同时覆盖两个方向：≥ 80 时两边都给，
    /// 20 ~ 79 时两边都不给——只测前一半的话，"无条件授予 2692"这种错法照样能过。
    /// </para>
    /// </summary>
    [Fact]
    public void BothSidesGrantBlastReadyOnlyAboveEightySoulVoice()
    {
        Assert.True(GrantsBlastReady(100), "the world and the kernel must both grant 2692 at soul voice 100");
        Assert.False(GrantsBlastReady(70), "neither side may grant 2692 below the soul voice 80 threshold");
    }

    // 打完一发绝峰箭，返回"两边手上是否都有爆破箭预备"。两侧答案还必须彼此一致。
    private static bool GrantsBlastReady(byte soulVoice)
    {
        var world = NewWorld();
        var kernel = new BardPlanningKernel(120_000);
        var state = NewKernelState(kernel, Target);
        world.SetCurrentTarget(Target);
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1,
            new BardGauge(BardSong.None, 0, 0, soulVoice, BardCoda.None, BardCoda.None, BardCoda.None)));
        state.SetGauge(PlanGaugeField.SoulVoice, soulVoice, PlannerClock.UnknownMs, PlanFactStamp.Applied);

        // 绝峰箭**不指向敌人**：它的声明里没有 `side=target` 的状态，两边都把它当成自身动作。
        // 用 `UseInBoth` 会先撞在"这个动作不接受敌对目标"上，那是目标形状门，不是本测试要测的东西。
        SettleBoth(world, kernel, state, out var next);
        var used = world.TryUseAction(ApexArrow, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(world.Player.ObjectId));
        Assert.True(used.Succeeded, $"the world rejected {ApexArrow}: {used}");

        var apex = PlanAction.Of((int)ApexArrow, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(kernel.IsLegal(next, apex, out var why), $"the kernel rejected {ApexArrow} at {next.NowMs} ms: {why}");
        Assert.True(kernel.Apply(next, apex, out var applied, out _));
        next = applied;

        var worldHasIt = world.TryGetStatus(BlastReady, (uint)world.Player.ObjectId, out _);
        var kernelHasIt = BardMechanics.IndexOfSelfStatus(next, BlastReady) >= 0;
        Assert.Equal(worldHasIt, kernelHasIt);

        // 灵魂之声必须真的被扣掉了：这条挡住"条件改对了但量谱效果没跑"的半修。
        Assert.Equal(0, world.SoulVoice);
        Assert.Equal(0, BardMechanics.GaugeOf(next, PlanGaugeField.SoulVoice));
        return worldHasIt;
    }

    // ── 逐字段比较 ───────────────────────────────────────────────────

    /// <summary>
    /// 一次比完全部可比字段，返回不匹配的描述。**空列表才通过。**
    ///
    /// <para>
    /// 这里的字段集合就是"世界读得到、内核也有格子"的那一批：活动歌、歌剩余、诗心、灵魂之声、
    /// Muse 层数与剩余、Ethos 层数与剩余、三尾声、以及每个敌人身上的状态剩余。
    /// 逐项比对而不是"断言两边相等一次"，因为失败时要能直接看出是**哪一项**分叉。
    /// </para>
    /// </summary>
    private static List<string> FieldMismatches(SimulatedCombatWorld world, in PlannerState state, int targetObjectId)
    {
        var mismatches = new List<string>();

        void Compare(string name, long worldValue, long kernelValue)
        {
            if (worldValue != kernelValue)
                mismatches.Add($"{name}: world={worldValue} kernel={kernelValue}");
        }

        Compare("ActiveSong", (int)world.ActiveSong, BardMechanics.SongOf(state));
        Compare("SongRemainingMs", SongRemainingOfWorld(world), BardMechanics.GaugeOf(state, PlanGaugeField.SongRemainingMs));
        Compare("Repertoire", world.Repertoire, BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire));
        Compare("SoulVoice", world.SoulVoice, BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice));
        Compare("MuseStacks", world.MuseStacks, BardMechanics.GaugeOf(state, PlanGaugeField.MuseStacks));
        Compare("MuseRemainingMs", world.MuseRemainingMs, BardMechanics.GaugeOf(state, PlanGaugeField.MuseRemainingMs));
        Compare("EthosStacks", world.EthosStacks, BardMechanics.GaugeOf(state, PlanGaugeField.EthosStacks));
        Compare("EthosRemainingMs", world.EthosRemainingMs, BardMechanics.GaugeOf(state, PlanGaugeField.EthosRemainingMs));

        // GCD 的两个读数：世界按"GCD 复唱组自己的读数"报，内核也按复唱组报。
        // 这一对是动作速度唯一的可观测面——只比 `GcdDurationMs` 不够：真正决定
        // "下一发什么时候能按"的是复唱组，而速度曾经只写进前者、被后者原样盖掉。
        Compare("GcdDurationMs", (long)world.GetGCDDurationMs(), state.GcdDurationMs);
        Compare("GcdRemainingMs", (long)world.GetRemainingGCDMs(), state.GcdRemainingMs);

        // 复唱组 57（GCD 档）的单次复唱必须跟着速度走：军神 4 层诗心时是 2 100 而不是 2 500。
        var gcdGroup = state.IndexOfRecastGroup(BardActionTable.GcdRecastGroup);
        if (gcdGroup >= 0)
            Compare("GcdRecastGroupPerChargeMs", (long)world.GetGCDDurationMs(), state.RecastGroups[gcdGroup].PerChargeMs);

        // 三尾声：**逐种持有位**比，不是只比种类数。种类数相同的两种持有形态在 `coda-count` 上
        // 完全一样，但"下一次光明神的最终乐章给几层返场余音"取决于具体是哪几种。
        if (world.TryReadGauge(out var worldGauge) && worldGauge.Bard is { } worldBard)
        {
            Compare("CodaMage", HoldsCoda(worldBard, BardCoda.Mage), BardMechanics.GaugeOf(state, PlanGaugeField.CodaMage) != 0 ? 1 : 0);
            Compare("CodaArmy", HoldsCoda(worldBard, BardCoda.Army), BardMechanics.GaugeOf(state, PlanGaugeField.CodaArmy) != 0 ? 1 : 0);
            Compare("CodaWanderer", HoldsCoda(worldBard, BardCoda.Wanderer), BardMechanics.GaugeOf(state, PlanGaugeField.CodaWanderer) != 0 ? 1 : 0);
        }
        else
        {
            mismatches.Add("the world reported no bard gauge, so the codas could not be compared");
        }

        // 敌人身上的状态：世界按 (目标, 状态 id) 查，内核按敌人槽位查。
        //
        // **必须双向比。** 只遍历内核的槽位能发现"内核有、世界没有"，但发现不了
        // "世界有、内核没有"——而后者正是"状态从不写进内核"（B1）的形状。
        // 一个单向的比较会让整条通道看起来在跑而实际只盖住一半。
        var worldStatusIds = new List<uint>();
        var worldStatuses = new StatusSnapshot[256];
        if (world.TryCopyStatuses(worldStatuses, out var worldStatusCount))
        {
            for (var index = 0; index < worldStatusCount; index++)
            {
                if (worldStatuses[index].TargetObjectId == (uint)targetObjectId)
                    worldStatusIds.Add(worldStatuses[index].StatusId);
            }
        }
        else
        {
            mismatches.Add("the world could not enumerate its statuses, so the comparison would be one-directional");
        }

        var enemyIndex = state.IndexOfEnemy(PlanTargetId.For((ulong)targetObjectId, 1));
        if (enemyIndex >= 0)
        {
            for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
            {
                var slot = state.Enemies[enemyIndex].Statuses[index];
                if (!slot.IsUsed)
                    continue;

                worldStatusIds.Remove(slot.StatusId);

                var worldKnows = world.TryGetStatus(slot.StatusId, (uint)targetObjectId, out var worldRemaining);
                if (!worldKnows)
                {
                    mismatches.Add($"status {slot.StatusId} on target {targetObjectId}: kernel has it, the world does not");
                    continue;
                }

                Compare($"status {slot.StatusId} remaining on target {targetObjectId}", worldRemaining, slot.RemainingAtMs(state.NowMs));

                // DoT 快照必须真的锁过，且锁定时刻就是施加时刻（不早、不晚）。
                // 未锁定的快照会让每跳收益读成 NaN，而"挂着一条 DoT"这件事在两边都成立，看起来毫无问题；
                // 锁在**生效时刻**则是世界的口径（`RuntimeFor` 在 `ApplyStatus` 里当下就拍）。
                if (slot.DotSnapshot.IsLocked)
                {
                    var appliedAt = slot.ExpiresAtMs - slot.DotSnapshot.LockedAtMs;
                    if (appliedAt <= 0)
                        mismatches.Add($"status {slot.StatusId} snapshot was locked after its own expiry");
                    if (slot.DotSnapshot.DamageMultiplierMilli == PlanDotSnapshot.UnknownMilli)
                        mismatches.Add($"status {slot.StatusId} snapshot has no readable damage multiplier");
                }
                else
                {
                    mismatches.Add($"status {slot.StatusId} has no locked DoT snapshot");
                }
            }
        }

        // 世界有、内核没有的那一半。
        foreach (var statusId in worldStatusIds)
            mismatches.Add($"status {statusId} on target {targetObjectId}: the world has it, the kernel does not");

        return mismatches;
    }

    // 世界侧把尾声存在三个槽里、不分种类；这里回答"这三个槽里有没有这一种"。
    private static long HoldsCoda(in BardGauge gauge, BardCoda coda) =>
        gauge.Coda1 == coda || gauge.Coda2 == coda || gauge.Coda3 == coda ? 1 : 0;

    private static string Describe(List<string> mismatches, string at) =>
        mismatches.Count == 0
            ? string.Empty
            : $"kernel and world diverged {at}:{Environment.NewLine}  "
              + string.Join(Environment.NewLine + "  ", mismatches);

    // 世界侧的"歌剩余"没有直接读数口（它是载荷字段，只在 TryReadGauge 里），
    // 这里读载荷而不是另加一个转发属性——那会让世界多认识一个诗人的概念。
    private static long SongRemainingOfWorld(SimulatedCombatWorld world) =>
        world.TryReadGauge(out var gauge) && gauge.Bard is { } bard ? bard.SongRemainingMs : 0;

    // 内核侧的"某个动作还有几层"。
    private static int ChargesOf(in PlannerState state, int actionId)
    {
        var spec = BardActionTable.Find(actionId);
        if (spec is null)
            return -1;
        var index = state.IndexOfRecastGroup(BardActionTable.GroupKeyOf(spec));
        return index < 0 ? -1 : state.RecastGroups[index].Charges;
    }

    // ── 两边的动作与推进 ──────────────────────────────────────────────

    // 同一个动作：世界用 TryUseAction，内核用 IsLegal + Apply。任一侧拒绝都当场失败。
    //
    // **先让两边都走出动画锁**：世界把每一发（GCD 也一样）的 600 ms 记在 `_animationLockMs` 上，
    // 它挡住的是"接下来还能不能马上再按"；内核的 `AnimationLockRemainingMs` 是同一件事。
    // 直接连打会撞在这条上，而那不是机制分叉。推进的落点固定成 600 ms 的整数倍，
    // 于是两边的时钟在每一个动作之前都是同一个数。
    private static void UseInBoth(
        SimulatedCombatWorld world,
        BardPlanningKernel kernel,
        PlannerState state,
        uint actionId,
        int targetObjectId,
        out PlannerState next)
    {
        SettleBoth(world, kernel, state, out next);

        var used = world.TryUseAction(actionId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId((ulong)targetObjectId));
        Assert.True(used.Succeeded, $"the world rejected {actionId} on {targetObjectId}: {used}");

        var spec = BardActionTable.Find((int)actionId);
        Assert.NotNull(spec);
        var action = PlanAction.Of((int)actionId, spec!.Kind, PlanTarget.EnemyOf((ulong)targetObjectId, 1));
        Assert.True(kernel.IsLegal(next, action, out var why), $"the kernel rejected {actionId} at {next.NowMs} ms: {why}");
        Assert.True(kernel.Apply(next, action, out var applied, out _), $"the kernel failed to apply {actionId}");
        next = applied;
    }

    private static void SingInBoth(
        SimulatedCombatWorld world,
        BardPlanningKernel kernel,
        PlannerState state,
        uint songActionId,
        out PlannerState next)
    {
        SettleBoth(world, kernel, state, out next);

        var used = world.TryUseAction(songActionId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(world.Player.ObjectId));
        Assert.True(used.Succeeded, $"the world rejected the song {songActionId}: {used}");

        var action = PlanAction.Of((int)songActionId, PlanActionKind.Ogcd, PlanTarget.Self);
        Assert.True(kernel.IsLegal(next, action, out var why), $"the kernel rejected the song {songActionId}: {why}");
        Assert.True(kernel.Apply(next, action, out var applied, out _));
        next = applied;
    }

    // 把两边都推到"动画锁结束、GCD 就绪"的同一个时刻。
    private static void SettleBoth(
        SimulatedCombatWorld world,
        BardPlanningKernel kernel,
        PlannerState state,
        out PlannerState next)
    {
        var current = state;
        while (current.AnimationLockRemainingMs > 0)
        {
            var step = current.AnimationLockRemainingMs;
            world.Advance(step);
            BardMechanics.AdvanceTo(ref current, current.NowMs + step);
        }

        // 世界侧可能还卡在 GCD 复唱里（动画锁之外的那一段）；对齐到 GCD 就绪。
        var worldRemaining = (long)world.GetRemainingGCDMs();
        if (worldRemaining > 0)
        {
            world.Advance(worldRemaining);
            BardMechanics.AdvanceTo(ref current, current.NowMs + worldRemaining);
        }

        next = current;
    }

    // 把两边各自推进到某个绝对时刻。
    //
    // **按内核的事件边界逐步推进世界**，不是一次性 Advance 到底：世界在"一步跨过歌到期"时
    // 会先减 Muse/Ethos、再判到期，于是新存下来的 Ethos 在那一步的余量里不会被减（
    // `BardGaugeModel.AdvanceTime` 的顺序）。那是世界侧的步长伪影，不是机制口径——
    // 让两边看到**同一串事件时刻**才是同源对账要证明的东西。
    private static void AdvanceWorldAndKernelTo(
        SimulatedCombatWorld world,
        BardPlanningKernel kernel,
        PlannerState state,
        long toMs,
        out PlannerState next)
    {
        var current = state;
        while (current.NowMs < toMs &&
               kernel.AdvanceToNextEvent(current, toMs, out var advanced, out var at) &&
               at.DueAtMs <= toMs)
        {
            var delta = advanced.NowMs - world.CombatElapsedMs;
            if (delta > 0)
                world.Advance(delta);
            current = advanced;
        }

        var remaining = toMs - current.NowMs;
        if (remaining > 0)
        {
            world.Advance(remaining);
            BardMechanics.AdvanceTo(ref current, toMs);
        }

        next = current;
    }

    // ── 世界与状态夹具 ───────────────────────────────────────────────

    /// <summary>
    /// 造一个**与内核起点同构**的世界：空量谱（无歌、0 诗心、0 灵魂之声），一到两个假人。
    /// </summary>
    private static SimulatedCombatWorld NewWorld(params int[] targets)
    {
        var world = new SimulatedCombatWorld();
        world.Reset();
        world.SetPlayerLevel(100);
        world.SetCombatStats(SimulatedCombatStats.Level100Base);
        world.DeclareRange([.. SimulatedActionSpecs.BardDefaults]);
        world.DeclareGaugeRules([.. SimulatedActionSpecs.BardGaugeRules]);
        world.DeclareDamageModifiers([.. SimulatedActionSpecs.BardDamageModifiers]);
        world.DeclareRateModifiers([.. SimulatedActionSpecs.BardRateModifiers]);
        world.DeclarePotencyScalings([.. SimulatedActionSpecs.BardPotencyScalings]);
        world.DeclareLinearPotencyScalings([.. SimulatedActionSpecs.BardLinearPotencyScalings]);
        world.DeclareHitScalings([.. SimulatedActionSpecs.BardHitScalings]);
        // 机制对账必须给两边同一条 outcome 轨迹，不能比较世界采样与规划求积的运气。
        // 此夹具复现内核当前 floor(n * .8) 的单歌结果；不证明它等于随机策略的期望。
        world.DeclareProcScript(new SimulatedProcScript(repertoirePerSong:
            [[false, true, true, true, true, false, true, true, true, true, false, true, true, true]]));

        var entities = targets.Length == 0 ? [Target] : targets;
        var span = new SimEntity[entities.Length];
        for (var index = 0; index < entities.Length; index++)
            span[index] = Dummy((ulong)entities[index]);
        world.SetEntities(span);

        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1,
            new BardGauge(BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None)));
        return world;
    }

    // 内核起点 + 同一批敌人。距离写成 0（贴脸）：射程判定于是不参与，本组测的是机制而不是走位。
    private static PlannerState NewKernelState(BardPlanningKernel kernel, params int[] targets)
    {
        var state = kernel.CreateStart();
        var count = targets.Length == 0 ? 1 : targets.Length;
        for (var index = 0; index < count; index++)
        {
            var objectId = (ulong)(targets.Length == 0 ? Target : targets[index]);
            state.Enemies[index] = new PlanEnemySlot
            {
                Identity = PlanTargetId.For(objectId, 1),
                Hp = 1_000_000,
                MaxHp = 1_000_000,
                HasKnownHp = true,
                IsTargetable = true,
                DistanceMilliYalms = 0,
                Stamp = PlanFactStamp.Observed
            };
        }

        state.EnemyCount = count;
        return state;
    }

    // 死亡在内核这一侧的表达：清量谱与自身状态，**不动复唱与敌人身上的状态**。
    // 世界那一侧是 `FightSchedule` 的 `PlayerDead` 标志（见 `SetSchedule`）。
    //
    // 尾声也必须清：世界里 `ResetToEmpty` 把三尾声一起归零（死亡换新量谱），
    // 只清歌与灵魂之声会让"死亡之后还攥着一枚军神的尾声"这种状态在推演里存在——
    // 而它会让光明神的最终乐章在复活的第一发就算错层数。
    private static PlannerState ClearedByDeath(PlannerState state)
    {
        var cleared = state.Clone();
        BardMechanics.ExpireSong(ref cleared, cleared.NowMs);
        cleared.SetGauge(PlanGaugeField.SoulVoice, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        cleared.SetGauge(PlanGaugeField.MuseStacks, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        cleared.SetGauge(PlanGaugeField.MuseRemainingMs, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        cleared.SetGauge(PlanGaugeField.EthosStacks, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        cleared.SetGauge(PlanGaugeField.EthosRemainingMs, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        cleared.SetGauge(PlanGaugeField.CodaMage, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        cleared.SetGauge(PlanGaugeField.CodaArmy, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        cleared.SetGauge(PlanGaugeField.CodaWanderer, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        for (var index = 0; index < cleared.SelfStatusCount; index++)
            cleared.SelfStatuses[index].Expire();
        cleared.SelfStatusCount = 0;
        return cleared;
    }

    // 死亡窗口：`PlayerDead` 与 `ActionLocked` 同时声明（死亡时按不出技能，世界也要走到那条非就绪路径上）。
    private static FightSchedule DeathAt(long startMs, long endMs) =>
        new([new FightSegment(startMs, endMs, FightWindow.PlayerDead | FightWindow.ActionLocked)]);

    private static SimEntity Dummy(ulong objectId) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, 1_000_000, 1_000_000, null, null, null), "Training Dummy");
}
