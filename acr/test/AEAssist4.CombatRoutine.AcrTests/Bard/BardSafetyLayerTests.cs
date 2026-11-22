using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 决策面的验收网：把约束集、死亡恢复的爆发保持、织入预算与伶牙俐齿安全冗余
/// 钉在 <see cref="BardResolver"/> 上。
///
/// <para>
/// 每条都成对：织入预算"满了不出手"必须同时"没满就出手"，安全层"该补时必须补"必须同时
/// "关掉这条强制就不补"。只测前一半的话，一个永远不出手的实现能让整组测试通过。
/// </para>
/// </summary>
public sealed class BardSafetyLayerTests
{
    // ── 织入预算 ────────────────────────────────────────────────────────────

    /// <summary>
    /// 一格 GCD 里宿主报剩余织入容量为 0 时，oGCD 车道不出手。
    ///
    /// <para>
    /// 内核只判"这一帧还有没有槽"（`WeaveSlotsAvailable`），它不随本格已交出的发数递减，
    /// 所以这条预算必须由 resolver 自己按宿主的 `RemainingWeaveCapacity` 与 GCD 周期计数箍住。
    /// </para>
    /// </summary>
    [Fact]
    public void TheWeaveBudgetStopsASubmissionWhenTheHostReportsNoCapacity()
    {
        var spent = NewResolver();
        var blocked = Resolve(spent, Frame(remainingWeaveCapacity: 0), PlanActionKind.Ogcd);
        Assert.Equal(ResolverOutcome.NoDecision, blocked.Outcome);
        Assert.False(spent.HasOgcd);
        Assert.True(spent.WeaveBudgetRejections > 0, "the rejection must be counted");

        // 反向对照：同一帧但容量回来了就必须出手（否则"永远不出手"也能让上一句通过）。
        var open = NewResolver();
        Assert.Equal(
            ResolverOutcome.Execute,
            Resolve(open, Frame(), PlanActionKind.Ogcd).Outcome);
        Assert.True(open.HasOgcd);
    }

    // ── 伶牙俐齿安全冗余 ────────────────────────────────────────────────────

    /// <summary>
    /// 军神期间两条 DoT 快断时，安全层把这一格改判成伶牙俐齿，并记一次改判。
    ///
    /// <para>
    /// 判据在 `BardSafetyPolicy.TryGetForcedRefresh`：不是"伶牙俐齿收益高"，
    /// 而是"再晚就补不到原来那份"。所以这里钉的是改判本身——关掉冗余（0）时改判计数必须为 0，
    /// 否则一个"永远优先伶牙俐齿"的实现也能让前一句通过。
    /// </para>
    /// </summary>
    [Fact]
    public void TheIronJawsSafetyLayerOverridesTheGreedyChoice()
    {
        var forced = NewResolver();
        Assert.Equal(
            ResolverOutcome.Execute,
            Resolve(forced, DotsAboutToLapse(), PlanActionKind.Gcd, ironJawsSafetyMs: 2_000).Outcome);
        Assert.Equal(BardAction.IronJaws, forced.LastGcd);
        Assert.Equal(1, forced.IronJawsOverrides);

        var off = NewResolver();
        Resolve(off, DotsAboutToLapse(), PlanActionKind.Gcd, ironJawsSafetyMs: 0);
        Assert.Equal(0, off.IronJawsOverrides);
    }

    /// <summary>
    /// 两条 DoT 只差一个 GCD 时，安全层把这一格改判成伶牙俐齿**合并**，而不是只补快掉的那条。
    ///
    /// <para>
    /// 判据是"另一条也在这一个 GCD 内到期"（`BardSafetyPolicy.MergeAlignMs`）：两条在起手上就差
    /// 一个 GCD，之后相位差一直保持，严格按 3 秒判就永远只能单补、永远交不出伶牙俐齿，两条的相位
    /// 也永远错开（KPI `burst-window-actions` 每窗都欠一发）。合并顶掉的只是安全线之外的那 ≤2.5 秒。
    /// </para>
    /// <para>
    /// 反向对照是下面那半：另一条还有 8 秒（远超一个 GCD）时不许动它——否则就是"一条快断就把
    /// 40 秒的存量整段顶掉"的老毛病，`dot-clip-per-min` 会从 9.3 顶回 14 以上。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSafetyLayerMergesTwoDotsThatAreOneGcdApart()
    {
        // 1 秒 + 5 秒：相差 4 秒（一个 GCD 多一点），合并。
        var merged = NewResolver();
        Resolve(
            merged,
            BuildFrame(nowMs: 3_000, song: BardSong.None, causticMs: 1_000, stormMs: 5_000, remainingWeaveCapacity: 2),
            PlanActionKind.Gcd,
            ironJawsSafetyMs: 2_000);
        Assert.Equal(BardAction.IronJaws, merged.LastGcd);

        // 1 秒 + 8 秒：不许合并，只补要掉的那条。
        var single = NewResolver();
        Resolve(
            single,
            BuildFrame(nowMs: 3_000, song: BardSong.None, causticMs: 1_000, stormMs: 8_000, remainingWeaveCapacity: 2),
            PlanActionKind.Gcd,
            ironJawsSafetyMs: 2_000);
        Assert.Equal(BardAction.CausticBite, single.LastGcd);
    }

    /// <summary>
    /// 增伤窗**末尾**的那一格，安全层**无条件整对重铺**一次，把 DoT 周期钉成"从窗尾起算的 45 秒"。
    ///
    /// <para>
    /// 窗开时刷新只是把增伤覆盖在本来就有增伤的时间上（覆盖完就到期）；放在窗尾，一次刷新买到的
    /// 45 秒里有一段落在增伤结束之后。判据是"三条增伤里最短的那条只剩一个 GCD 槽"。
    /// 开场窗（60 秒之前）不钉：那时两条 DoT 才挂上几秒，重铺等于白丢 40 秒。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSafetyLayerPinsTheDotPhaseAtTheWindowTail()
    {
        // 125 秒：三条增伤还都挂着，但只剩 1.5 秒到关窗（`PinWindowAgeMs` = 2 秒），于是钉住续期相位。
        var pinned = NewResolver();
        Resolve(
            pinned,
            BuildFrame(nowMs: 125_000, song: BardSong.None, causticMs: 20_000, stormMs: 21_000, remainingWeaveCapacity: 2, windowBuffs: true, windowBuffsMs: 1_500),
            PlanActionKind.Gcd,
            ironJawsSafetyMs: 2_000);
        Assert.Equal(BardAction.IronJaws, pinned.LastGcd);

        // 同一时刻、同样的 DoT，但三条增伤一条都没挂：相位说"窗开了"，实际还没开——不许钉。
        // （KPI 的窗就是由这三条状态定义的；按标称相位钉会让伶牙俐齿落在窗外。）
        var notYetUp = NewResolver();
        Resolve(
            notYetUp,
            BuildFrame(nowMs: 125_000, song: BardSong.None, causticMs: 40_000, stormMs: 41_000, remainingWeaveCapacity: 2),
            PlanActionKind.Gcd,
            ironJawsSafetyMs: 2_000);
        Assert.NotEqual(BardAction.IronJaws, notYetUp.LastGcd);

        // 20 秒：同样在窗里（相位 15 000）、三条增伤也有，但还没过 60 秒的起手区，不许钉。
        var opener = NewResolver();
        Resolve(
            opener,
            BuildFrame(nowMs: 20_000, song: BardSong.None, causticMs: 40_000, stormMs: 41_000, remainingWeaveCapacity: 2, windowBuffs: true),
            PlanActionKind.Gcd,
            ironJawsSafetyMs: 2_000);
        Assert.NotEqual(BardAction.IronJaws, opener.LastGcd);
    }

    // ── 死亡恢复的爆发保持 ──────────────────────────────────────────────────

    /// <summary>
    /// 刚开完爆发就死、复活时**这一窗只剩尾巴**：三个爆发开关不许立刻补开（等到下一个 120 秒周期）。
    ///
    /// <para>
    /// 这条判据在单层里是 `BardResolver.TryResolveFirstIntent` 的 `burst-switch-held` 拒绝；
    /// 决策面只有一个决策者，所以改成把这三个开关从候选域里剔掉（`ApplySafetyLayer`）。
    /// 这里同时钉住反向对照：同一套帧、只是死前没有爆发 buff 时，开关必须回到候选域
    /// ——否则一个"永远不交爆发"的实现也能让前一句通过。
    /// </para>
    /// <para>
    /// 时序：窗头约 5 秒，死在 16 秒、复活在 20 秒 ⇒ 窗只剩 5 秒、已经漂掉 15 秒，
    /// 补交盖不回来（判据见 <see cref="BardRecoveryBurstHold"/>），所以保持。
    /// </para>
    /// </summary>
    [Fact]
    public void ADiedDuringBurstHoldsTheSwitchesUntilTheNextCycle()
    {
        // 死前刚开完爆发（猛者还在身上）、复活的时窗已经快过完 → 保持。
        var held = AfterDying(raging: true, deadAtMs: 16_000, resurrectAtMs: 20_000);
        Assert.True(held.Recovery.BurstSwitchesHeld, "a window that is nearly over must arm the hold");
        Resolve(held.Resolver, Frame(nowMs: 20_500), PlanActionKind.Ogcd);
        Assert.False(
            held.Resolver.HasOgcd && IsBurstSwitch(held.Resolver.LastOgcd),
            $"a held burst switch must not be submitted after resurrection (got {held.Resolver.LastOgcd})");
        Assert.True(held.Resolver.RecoveryVetoes > 0, "the veto must be counted");

        // 反向对照：死前没开过爆发 → 同样的复活帧必须交得出开关。
        var open = AfterDying(raging: false, deadAtMs: 16_000, resurrectAtMs: 20_000);
        Assert.False(open.Recovery.BurstSwitchesHeld);
        // 不再断言"交出来的是猛者"：位策略的 Fire 优先级已删除，开关之间只按 Gain 与目录序号比较。
        Assert.Equal(ResolverOutcome.Execute, Resolve(open.Resolver, Frame(nowMs: 20_500), PlanActionKind.Ogcd).Outcome);
    }

    /// <summary>
    /// 复活时这一窗**才刚开**（还剩 16 秒、只漂掉 4 秒）：立刻补交，不再空等 120 秒。
    ///
    /// <para>
    /// 这是直接砍掉旧行为的一条：旧判据只看"死前爆发开着没开"，于是剩下多少都保持，
    /// 补上去能盖住 16 秒团辅的那次机会被白白丢掉。
    /// </para>
    /// </summary>
    [Fact]
    public void ResurrectedWhileTheWindowStillHasMostOfItsLengthReleasesTheSwitches()
    {
        var released = AfterDying(raging: true);
        Assert.False(
            released.Recovery.BurstSwitchesHeld,
            "a window with more ahead than behind must not hold the switches");

        // 下一帧重建的 ledger 里不再有恢复保持：开关重新回到候选域。
        // （复活那一帧的 `RecoveryVetoes` 还是复活前收集的，读它只会读到上一帧的结论。）
        var next = Resolve(released.Resolver, Frame(nowMs: 9_500), PlanActionKind.Ogcd);
        Assert.Equal(0, released.Resolver.RecoveryVetoes);
        Assert.Equal(ResolverOutcome.Execute, next.Outcome);
    }

    /// <summary>
    /// 复活后"已经选定先唱哪首、但那首还没生效"期间，还要等的那几首必须从候选域里剔掉。
    ///
    /// <para>
    /// 这条守的是 T1 的**执行面**：判据（先唱哪首、何时起唱）在 `BardRecoverySongGrid`，
    /// 但只有落进裁剪 ledger 才真的改变候选域；判据对、ledger 空，等于没做。
    /// </para>
    /// <para>
    /// 两档：摆位要求第一首晚起唱（`StartDelayMs > 0`）时三首全都要等，所以三首全剔；
    /// 不需要推迟时只剔"不选的那两首"，选定那一首留在域里等它自己被选中。
    /// </para>
    /// </summary>
    [Fact]
    public void RecoverySongGridRemovesTheSongsThatMustWaitFromTheCandidateDomain()
    {
        var held = AfterDying(raging: false);
        Assert.NotEqual(BardSong.None, held.Recovery.RecoverySongPlan.FirstSong);

        var ledger = new BardConstraintLedger();
        BardPruneRules.Collect(
            held.Recovery,
            scheduler: null,
            song: BardSong.None,
            ragingRemainingMs: 0,
            ragingCooldownMs: 0,
            ledger,
            safetyForced: null,
            out var exempted);

        var delayed = held.Recovery.RecoverySongPlan.StartDelayMs > 0;
        var expected = delayed ? 3 : 2;
        Assert.Equal(expected, ledger.CountOf(BardConstraintTag.RecoverySongHold));
        Assert.Equal(0, exempted);
        // 这一格没有 scheduler，另一族只可能是终章判据按住的 RF（按几层算由那条判据自己钉）。
        Assert.Equal(expected + ledger.CountOf(BardConstraintTag.RecoveryCodaHold), ledger.Count);
    }

    /// <summary>
    /// 终章门"按住 RF"的影子必须随下一窗打开一起消失。
    ///
    /// <para>
    /// 这一族写的是**无终点**软禁令：它只该活到 hold 解除那一刻。约束源若不认领这个来源，
    /// `ContributeMerged` 会把它当成"别人写的"留下来，复活后按住的 RF 于是被降权到 episode 结束。
    /// 这条走真 <see cref="BardResolver"/> 三帧（活 → 死 → 复活）外加放开那一刻：
    /// 复活瞬间尾声 0 层、声明窗 [5s,25s) 还开着、下一窗在 125s，判据按住；到 125s 必须放开。
    /// </para>
    /// </summary>
    [Fact]
    public void TheCodaHoldShadowIsLiftedWhenTheNextWindowOpens()
    {
        var constraints = new PlanConstraintSet();
        var recovery = new BardRecoveryController();
        var resolver = new BardResolver(
            new BardObservation(),
            new BardControl(),
            new BardSessionMemory(),
            recovery,
            new BardDiagnostics(),
            constraints);
        var timeline = new BardTimeline(
            [],
            burstWindows: [new TimelineBurstWindow(5_000, 25_000, TimelineBurstMode.Allowed)]);

        Resolve(resolver, BuildFrame(3_000, BardSong.None, causticMs: 0, stormMs: 0, remainingWeaveCapacity: 2), PlanActionKind.Gcd, timeline: timeline);
        Resolve(resolver, BuildFrame(5_000, BardSong.None, causticMs: 0, stormMs: 0, remainingWeaveCapacity: 2, dead: true), PlanActionKind.Gcd, timeline: timeline);
        Resolve(resolver, BuildFrame(9_000, BardSong.None, causticMs: 0, stormMs: 0, remainingWeaveCapacity: 2), PlanActionKind.Gcd, timeline: timeline);

        Assert.True(recovery.CodaHeldAtRf, "the fixture must actually hold Radiant Finale");

        // 约束镜像晚一帧：`ObservePrune` 在 `UpdateDeathState` 之前跑，ledger 用的是上一帧的裁定。
        Resolve(resolver, BuildFrame(9_500, BardSong.None, causticMs: 0, stormMs: 0, remainingWeaveCapacity: 2), PlanActionKind.Gcd, timeline: timeline);
        Assert.Equal(1, CountOfSource(constraints, BardConstraintRoleMap.RecoveryCodaHoldSource));

        // 下一窗的窗头：hold 在这一帧解除；影子最多留到这一帧的镜像（同上，晚一帧）。
        Resolve(resolver, BuildFrame(125_000, BardSong.None, causticMs: 0, stormMs: 0, remainingWeaveCapacity: 2), PlanActionKind.Gcd, timeline: timeline);
        Resolve(resolver, BuildFrame(126_000, BardSong.None, causticMs: 0, stormMs: 0, remainingWeaveCapacity: 2), PlanActionKind.Gcd, timeline: timeline);

        // 解除之后必须整条消失（不是变旧、不是换个来源）：没修之前它会一直留到 episode 结束。
        Assert.Equal(0, CountOfSource(constraints, BardConstraintRoleMap.RecoveryCodaHoldSource));
    }

    private static int CountOfSource(PlanConstraintSet set, string source)
    {
        var count = 0;
        foreach (var constraint in set.Constraints)
        {
            if (string.Equals(constraint.Source, source, StringComparison.Ordinal))
                count++;
        }

        return count;
    }

    // ── 窗头扣留 × 安全层 ──────────────────────────────────────────────────

    /// <summary>
    /// 窗头扣留中、两条 DoT 同处合并窗、安全层要伶牙俐齿：最终交出的**仍是伶牙俐齿**，且带 forced 标记。
    ///
    /// <para>
    /// 这是 B1 的组合条件：扣留（窗头未交齐）与安全层（两条 DoT 都进了合并窗）对同一发给出相反结论。
    /// 修好之前，扣留在候选门上把伶牙俐齿剔掉，安全层在剔完的域里找不到它就静默退回收益排序——
    /// DoT 断掉、`IronJawsOverrides` 不涨、审计里没有任何一行能指出是谁弄丢的。
    /// </para>
    /// <para>
    /// 反向对照把安全冗余关掉（0）：同样的两帧里扣留必须重新生效（那一发不在域里，改判计数为 0），
    /// 否则"扣留根本没扣"也能让前一句通过。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBurstHeadHoldCannotSwallowTheSafetyRefresh()
    {
        var audit = new BardDecisionAudit();
        var resolver = NewResolver(audit: audit, schedule: SchedulePlan.Default);
        var timeline = BurstWindowTimeline();

        // ① 窗刚开：排班在这一帧落窗头锚点（扣留从下一帧起才有条件），两条 DoT 都还早。
        Resolve(resolver, BuildFrame(3_000, BardSong.None, 30_000, 31_000, 2), PlanActionKind.Gcd, timeline: timeline);
        Assert.Equal(0, resolver.SafetyHoldExemptions);

        // ② 窗头未交齐 + 两条 DoT 落到合并窗（1 秒 / 5 秒）+ 安全层要伶牙俐齿。
        Assert.Equal(
            ResolverOutcome.Execute,
            Resolve(resolver, BuildFrame(5_500, BardSong.None, 1_000, 5_000, 2), PlanActionKind.Gcd, timeline: timeline).Outcome);
        Assert.Equal(BardAction.IronJaws, resolver.LastGcd);
        Assert.Equal(1, resolver.IronJawsOverrides);
        Assert.Equal(1, resolver.SafetyHoldExemptions);
        Assert.Equal(1, audit.Forced(BardAction.IronJaws));

        Assert.Equal(0, audit.RejectedByTag(BardAction.IronJaws, BardConstraintTag.ScheduledBurstHeadHold));

        // 反向对照：同一组合、只把安全冗余关掉——扣留重新生效（那一发被"窗头扣留"拒出域），
        // 改判无从发生。这一条同时钉住"扣留本身没被这次修改取消"。
        var offAudit = new BardDecisionAudit();
        var off = NewResolver(audit: offAudit, schedule: SchedulePlan.Default);

        // 冗余只在首帧取配置快照（之后跟随设置项），所以两帧都要传 0，否则第二帧仍是默认的 2 秒。
        Resolve(off, BuildFrame(3_000, BardSong.None, 30_000, 31_000, 2), PlanActionKind.Gcd, ironJawsSafetyMs: 0, timeline: timeline);
        Resolve(off, BuildFrame(5_500, BardSong.None, 1_000, 5_000, 2), PlanActionKind.Gcd, ironJawsSafetyMs: 0, timeline: timeline);
        Assert.Equal(0, off.IronJawsOverrides);
        Assert.Equal(0, off.SafetyHoldExemptions);
        Assert.True(
            offAudit.RejectedByTag(BardAction.IronJaws, BardConstraintTag.ScheduledBurstHeadHold) > 0,
            "without the safety verdict the hold must reject IronJaws from the domain");
    }

    // 声明了 Allowed 爆发时段的轴：窗头锚点由它的上升沿落下（`BardScheduler.Observe`），扣留因此有条件。
    private static BardTimeline BurstWindowTimeline() =>
        new([], burstWindows: [new TimelineBurstWindow(0, 60_000, TimelineBurstMode.Allowed)]);

    // ── 夹具 ────────────────────────────────────────────────────────────────

    private static bool IsBurstSwitch(BardAction action) =>
        action is BardAction.RagingStrikes or BardAction.BattleVoice or BardAction.RadiantFinale;

    private static BardResolver NewResolver(
        BardControl? control = null,
        BardRecoveryController? recovery = null,
        BardDecisionAudit? audit = null,
        SchedulePlan? schedule = null) =>
        new(
            new BardObservation(),
            control ?? new BardControl(),
            new BardSessionMemory(),
            recovery ?? new BardRecoveryController(),
            new BardDiagnostics(),
            new PlanConstraintSet(),
            schedule: schedule,
            audit: audit);

    private static ResolverResult Resolve(
        BardResolver resolver,
        ICombatFrame frame,
        PlanActionKind lane,
        long ironJawsSafetyMs = BardSafetyPolicy.DefaultIronJawsSafetyMs,
        BardTimeline? timeline = null)
    {
        var config = new BardResolverConfig
        {
            Timeline = timeline ?? BardTimeline.Empty,
            IronJawsSafetyMs = ironJawsSafetyMs,
        };
        return lane is PlanActionKind.Ogcd
            ? resolver.ResolveOgcd(frame, context: null, in config)
            : resolver.ResolveGcd(frame, context: null, in config);
    }

    /// <summary>一格刚转好、两个织入槽都在的帧（`remainingWeaveCapacity` 可压成 0）。</summary>
    private static ICombatFrame Frame(int remainingWeaveCapacity = 2, long nowMs = 3_000) =>
        BuildFrame(nowMs, BardSong.None, causticMs: 0, stormMs: 0, remainingWeaveCapacity);

    /// <summary>
    /// 插槽预算要按"一个 GCD 的时间"翻页，而不是只按 GCD 周期号。
    ///
    /// <para>
    /// 周期号只在真有一发 GCD 转起来时才翻页；目标不可选中的空档里它一直不动，于是"每周期两插"
    /// 会变成"整段空档两插"——歌这种自施动作也就跟着一起停了（m2s 有 53 秒这样的空档）。
    /// 这条成对钉住：同一时刻第三发必须被拒；时间前进一个 GCD 之后（周期号没变）又必须放行。
    /// </para>
    /// </summary>
    [Fact]
    public void TheWeaveBudgetReopensAfterOneGcdEvenIfTheCycleNumberStaysPut()
    {
        var resolver = NewResolver();

        Assert.Equal(ResolverOutcome.Execute, Resolve(resolver, Frame(nowMs: 3_000), PlanActionKind.Ogcd).Outcome);
        Assert.Equal(ResolverOutcome.Execute, Resolve(resolver, Frame(nowMs: 3_000), PlanActionKind.Ogcd).Outcome);
        Assert.Equal(ResolverOutcome.NoDecision, Resolve(resolver, Frame(nowMs: 3_000), PlanActionKind.Ogcd).Outcome);
        Assert.True(resolver.WeaveBudgetRejections > 0, "the third weave in one window must be counted as rejected");

        // 同一周期号、时间前进一个 GCD：空档里不再有 GCD 来翻页，所以这一页只能由时间翻。
        Assert.Equal(ResolverOutcome.Execute, Resolve(resolver, Frame(nowMs: 5_500), PlanActionKind.Ogcd).Outcome);
    }

    /// <summary>
    /// 世界里有一发被拒时，预算不能把这一格剩下的时间一起吞掉：一发落地、一发被拒之后，
    /// 第三发仍必须能出手；而世界确认两发之后必须停——上限是**落地的发数**，不是本格提交的发数。
    ///
    /// <para>
    /// `ConfirmedWeaveCount` 与 `SubmittedWeaveReservations` 是宿主报的跨帧事实。只看本地计数，
    /// 被拒的那一发会永久占掉一个名额（旧行为，T1 小修前的样子）；只看宿主事实又会在宿主
    /// 晚一拍更新时超发。这条用例把两个方向钉在同一条时间线上。
    /// </para>
    /// </summary>
    [Fact]
    public void AWeaveRefusedByTheWorldDoesNotSpendTheBudgetForTheNextOne()
    {
        var resolver = NewResolver();

        // 本格前两发都出手，本地计数到 2。
        Assert.Equal(ResolverOutcome.Execute, Resolve(resolver, Frame(nowMs: 3_000), PlanActionKind.Ogcd).Outcome);
        Assert.Equal(ResolverOutcome.Execute, Resolve(resolver, Frame(nowMs: 3_000), PlanActionKind.Ogcd).Outcome);

        // 同一格后半拍：世界只确认了 1 发，另一发被拒（没留下预订）——第三发仍必须放行。
        Assert.Equal(
            ResolverOutcome.Execute,
            Resolve(
                resolver,
                BuildFrame(3_500, BardSong.None, causticMs: 0, stormMs: 0, remainingWeaveCapacity: 2, confirmedWeaveCount: 1),
                PlanActionKind.Ogcd).Outcome);

        // 世界确认两发之后必须停：落地总数不超过 2。
        Assert.Equal(
            ResolverOutcome.NoDecision,
            Resolve(
                resolver,
                BuildFrame(4_000, BardSong.None, causticMs: 0, stormMs: 0, remainingWeaveCapacity: 2, confirmedWeaveCount: 2),
                PlanActionKind.Ogcd).Outcome);
    }

    /// <summary>军神期间两条 DoT 各剩 1 / 2 秒的帧：安全层判据的"快断"分支。</summary>
    private static ICombatFrame DotsAboutToLapse() =>
        BuildFrame(nowMs: 3_000, song: BardSong.ArmysPaeon, causticMs: 1_000, stormMs: 2_000, remainingWeaveCapacity: 2);

    /// <summary>
    /// 走完"活 → 死 → 复活"三帧，返回复活后的 resolver。
    ///
    /// <para>
    /// 三帧必须各换一个时刻：`Refresh` 同一帧时刻只跑一次，用同一个 `nowMs` 喂三次等于只喂了第一次。
    /// 死亡判定读的是死前最后一帧的观测（`RecordLiveState`），所以第一帧必须是"活着且如实带着爆发"。
    /// </para>
    /// <para>
    /// `deadAtMs` 离第一帧越远，复活时"这一窗还剩多久"越短——补交判据（T4）比的就是
    /// 剩下的与已经漂掉的那两个量，所以两个方向都必须能摆出来。
    /// </para>
    /// </summary>
    private static (BardResolver Resolver, BardRecoveryController Recovery) AfterDying(
        bool raging,
        long deadAtMs = 5_000,
        long resurrectAtMs = 9_000)
    {
        var recovery = new BardRecoveryController();
        var resolver = NewResolver(recovery: recovery);

        // ① 活着：爆发（或不爆发）的最后一帧。
        Resolve(resolver, BuildFrame(3_000, BardSong.None, 0, 0, 2, raging: raging), PlanActionKind.Gcd);

        // ①' 窗已经开了一阵：让死亡时刻与窗头拉开距离。
        if (deadAtMs > 5_000)
            Resolve(resolver, BuildFrame(deadAtMs - 2_000, BardSong.None, 0, 0, 2, raging: raging), PlanActionKind.Gcd);

        // ② 死亡帧：玩家不可出手，状态机在这里记下死前相位。
        Resolve(resolver, BuildFrame(deadAtMs, BardSong.None, 0, 0, 2, dead: true), PlanActionKind.Gcd);

        // ③ 复活帧：DoT 门已过（复活窗内的 DoT 由约束集挡，这里只关心爆发开关）。
        Resolve(resolver, BuildFrame(resurrectAtMs, BardSong.None, 0, 0, 2), PlanActionKind.Gcd);
        Assert.False(recovery.IsDead, "the fixture must end alive");
        Assert.Equal(1, recovery.ResurrectionCount);

        return (resolver, recovery);
    }

    private static ICombatFrame BuildFrame(
        long nowMs,
        BardSong song,
        long causticMs,
        long stormMs,
        int remainingWeaveCapacity,
        bool dead = false,
        bool raging = false,
        bool windowBuffs = false,
        long windowBuffsMs = 15_000,
        int confirmedWeaveCount = 0,
        int submittedWeaveReservations = 0,
        BardCoda coda1 = BardCoda.None,
        BardCoda coda2 = BardCoda.None,
        BardCoda coda3 = BardCoda.None)
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = nowMs;
        harness.Player = harness.Player!.Value with { IsDead = dead };
        harness.Gauge = new JobGaugePayload(JobGaugeKind.Bard, 1, new BardGauge(
            song,
            song is BardSong.None ? 0 : 30_000,
            0,
            0,
            coda1,
            coda2,
            coda3));

        // 动作状态表必须喂进去：投影层只从 `frame.ActionStates` 才知道复唱组有几层充能，
        // 空表会让所有动作以"no charge left"被拒。
        harness.ConfigureActions([.. BardActions.Catalog.Entries.Select(entry => new ActionSamplerEntry(
            entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution))]);

        // 目标要显式声明敌对且存活：`FrameQuery.HasAttackableTarget` 要求 `IsHostile == true`。
        harness.Entities.Clear();
        harness.Entities.Add(new EntitySnapshot(
            7, 1, CombatEntityCategory.Hostile, default, 1, 0, null, null, null, null,
            IsTargetable: true, IsHostile: true, IsDead: false, InCombat: true,
            CurrentHp: 1_000_000, MaxHp: 1_000_000, CurrentMp: 0, MaxMp: 0, CurrentTargetObjectId: null));

        // DoT 挂在目标身上、爆发挂在自己身上；施加者都是玩家自己（`OwnedStatusRemaining` 的判据）。
        harness.Statuses.Clear();
        if (causticMs > 0)
            harness.Statuses.Add(new StatusSnapshot(7, BardStatusIds.CausticBite, 1, causticMs, 1));
        if (stormMs > 0)
            harness.Statuses.Add(new StatusSnapshot(7, BardStatusIds.Stormbite, 1, stormMs, 1));
        if (raging)
            harness.Statuses.Add(new StatusSnapshot(1, BardStatusIds.RagingStrikes, 1, windowBuffsMs, 1));
        if (windowBuffs)
        {
            harness.Statuses.Add(new StatusSnapshot(1, BardStatusIds.BattleVoice, 1, windowBuffsMs, 1));
            harness.Statuses.Add(new StatusSnapshot(1, BardStatusIds.RadiantFinale, 1, windowBuffsMs, 1));
            if (!raging)
                harness.Statuses.Add(new StatusSnapshot(1, BardStatusIds.RagingStrikes, 1, windowBuffsMs, 1));
        }

        ICombatFrame captured = null!;
        Assert.True(harness.Publish(frame =>
        {
            captured = frame with
            {
                ExecutionWindow = new ExecutionWindow(
                    GcdCycle: 1,
                    GcdDurationMs: 2_500,
                    GcdRemainingMs: 0,
                    GcdQueueOpenMs: 0,
                    AnimationLockRemainingMs: 0,
                    EstimatedLatencyMs: 0,
                    SafetyMarginMs: 0,
                    WeaveLockBudgetMs: 600,
                    WeavesThatFit: 2,
                    AllowedWeaves: 2,
                    ConfirmedWeaveCount: confirmedWeaveCount,
                    SubmittedWeaveReservations: submittedWeaveReservations,
                    SubmittedReservations: 0,
                    RemainingWeaveCapacity: remainingWeaveCapacity,
                    CanSubmitGcd: true,
                    OgcdQueueOpen: true,
                    CanSubmitOgcd: true,
                    SecondHalfOpen: false,
                    ClosedForCycle: false),
            };
        }));
        return captured;
    }
}

