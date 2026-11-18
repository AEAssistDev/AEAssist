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
    /// 增伤窗刚开的那一格，安全层**无条件整对重铺**一次，把 DoT 周期钉成"从窗起算的 40 秒"。
    ///
    /// <para>
    /// 依据是 KPI 的逐窗表：DoT 周期 42.5 秒、窗周期 120 秒，两者不同相，14 个窗里有 9 个缺伶牙俐齿，
    /// 而 `burst-window-actions` 每个窗都期望一发。钉住之后每 120 秒的三次重铺必有一次正落在窗开。
    /// 开场窗（60 秒之前）不钉：那时两条 DoT 才挂上几秒，重铺等于白丢 40 秒。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSafetyLayerPinsTheDotPhaseWhenTheWindowJustOpened()
    {
        // 125 秒：三条增伤刚刚全部挂上（`windowBuffs` 给的是 15 秒剩余，即刚落地 5 秒——
        // 在 `PinWindowAgeMs` 的 2 秒判据之外），所以这里改给"落地 ≤2 秒"的剩余量。
        // 判据现在是"三条里最后落地那条挂上多久"，不是标称相位。
        var pinned = NewResolver();
        Resolve(
            pinned,
            BuildFrame(nowMs: 125_000, song: BardSong.None, causticMs: 20_000, stormMs: 21_000, remainingWeaveCapacity: 2, windowBuffs: true, windowBuffsMs: 19_000),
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
    /// 刚开完爆发就死、复活之后，三个爆发开关不许立刻补开（等到下一个 120 秒周期）。
    ///
    /// <para>
    /// 这条判据在单层里是 `BardResolver.TryResolveFirstIntent` 的 `burst-switch-held` 拒绝；
    /// 决策面只有一个决策者，所以改成把这三个开关从候选域里剔掉（`ApplySafetyLayer`）。
    /// 这里同时钉住反向对照：同一套帧、只是死前没有爆发 buff 时，开关必须回到候选域
    /// ——否则一个"永远不交爆发"的实现也能让前一句通过。
    /// </para>
    /// </summary>
    [Fact]
    public void ADiedDuringBurstHoldsTheSwitchesUntilTheNextCycle()
    {
        // 死前刚开完爆发（猛者还在身上）→ 复活后保持。
        var held = AfterDyingWithBurstOpen();
        Assert.True(held.Recovery.BurstSwitchesHeld, "dying right after opening burst must arm the hold");
        Resolve(held.Resolver, Frame(nowMs: 9_500), PlanActionKind.Ogcd);
        Assert.False(
            held.Resolver.HasOgcd && IsBurstSwitch(held.Resolver.LastOgcd),
            $"a held burst switch must not be submitted after resurrection (got {held.Resolver.LastOgcd})");
        Assert.True(held.Resolver.RecoveryVetoes > 0, "the veto must be counted");

        // 反向对照：死前没开过爆发 → 同样的复活帧必须交得出开关。
        var open = AfterDyingWithoutBurst();
        Assert.False(open.Recovery.BurstSwitchesHeld);
        // 不再断言"交出来的是猛者"：位策略的 Fire 优先级已删除，开关之间只按 Gain 与目录序号比较。
        Assert.Equal(ResolverOutcome.Execute, Resolve(open.Resolver, Frame(nowMs: 9_500), PlanActionKind.Ogcd).Outcome);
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

    /// <summary>军神期间两条 DoT 各剩 1 / 2 秒的帧：安全层判据的"快断"分支。</summary>
    private static ICombatFrame DotsAboutToLapse() =>
        BuildFrame(nowMs: 3_000, song: BardSong.ArmysPaeon, causticMs: 1_000, stormMs: 2_000, remainingWeaveCapacity: 2);

    // 死前开着爆发（猛者还在身上）→ 走死亡恢复的"刚开完爆发"那一档。
    private static (BardResolver Resolver, BardRecoveryController Recovery) AfterDyingWithBurstOpen() =>
        AfterDying(raging: true);

    // 死前没开过爆发 → 同一时刻复活时三件开关都该能交。
    private static (BardResolver Resolver, BardRecoveryController Recovery) AfterDyingWithoutBurst() =>
        AfterDying(raging: false);

    /// <summary>
    /// 走完"活 → 死 → 复活"三帧，返回复活后的 resolver。
    ///
    /// <para>
    /// 三帧必须各换一个时刻：`Refresh` 同一帧时刻只跑一次，用同一个 `nowMs` 喂三次等于只喂了第一次。
    /// 死亡判定读的是死前最后一帧的观测（`RecordLiveState`），所以第一帧必须是"活着且如实带着爆发"。
    /// </para>
    /// </summary>
    private static (BardResolver Resolver, BardRecoveryController Recovery) AfterDying(bool raging)
    {
        var recovery = new BardRecoveryController();
        var resolver = NewResolver(recovery: recovery);

        // ① 活着：爆发（或不爆发）的最后一帧。
        Resolve(resolver, BuildFrame(3_000, BardSong.None, 0, 0, 2, raging: raging), PlanActionKind.Gcd);

        // ② 死亡帧：玩家不可出手，状态机在这里记下死前相位。
        Resolve(resolver, BuildFrame(5_000, BardSong.None, 0, 0, 2, dead: true), PlanActionKind.Gcd);

        // ③ 复活帧：DoT 门已过（复活窗内的 DoT 由约束集挡，这里只关心爆发开关）。
        Resolve(resolver, BuildFrame(9_000, BardSong.None, 0, 0, 2), PlanActionKind.Gcd);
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
        long windowBuffsMs = 15_000)
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = nowMs;
        harness.Player = harness.Player!.Value with { IsDead = dead };
        harness.Gauge = new JobGaugePayload(JobGaugeKind.Bard, 1, new BardGauge(
            song,
            song is BardSong.None ? 0 : 30_000,
            0,
            0,
            BardCoda.None,
            BardCoda.None,
            BardCoda.None));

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
                    ConfirmedWeaveCount: 0,
                    SubmittedWeaveReservations: 0,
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

