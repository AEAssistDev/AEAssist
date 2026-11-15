using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 投影不从满状态起手。
///
/// <para>
/// 判据是"不得从 `CreateStart` 带出满 CD、满资源、预设歌或完整状态时长"。
/// 这一组钉的就是那句话的每一半：起点必须是 <c>EmptyUnknown</c>、读不到的量不许被归一成
/// "0 秒已就绪"、帧里没有的量不许被编出来，而没读到的东西必须在 <see cref="BardStateProjector.ProjectionGaps"/>
/// 里点名。
/// </para>
/// <para>
/// 判据一律是否定式的：把投影写回 `CreateStart`、把 `?? 0` 放回剩余量、把未知当 0 层，
/// 都会让这里某一条红。它们不验"投影算得对不对"（那属于估值），只验"它有没有编造"。
/// </para>
/// </summary>
public sealed class BardProjectionTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(null, true)]
    public void AnEngagedCurrentTargetEndsTheCountdownProjectionBeforeThePlayerEntersCombat(
        bool? targetInCombat, bool expectedInCountdown)
    {
        var harness = new HeadlessCombatHarness();
        harness.Encounter = harness.Encounter with { InCombat = false, CombatElapsedMs = null, CountdownRemainingMs = 4_000 };
        harness.Player = harness.Player!.Value with { InCombat = false };
        harness.Entities[0] = harness.Entities[0] with { InCombat = targetInCombat };
        var observation = new BardObservation();
        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.Equal(expectedInCountdown, state.InCountdown);
        Assert.Equal(expectedInCountdown ? 4_000 : PlannerClock.UnknownMs, state.CountdownRemainingMs);
    }

    /// <summary>
    /// 起点是 `EmptyUnknown`：复唱组 0 层、量谱没有槽、战斗终点未知。
    ///
    /// <para>
    /// 夹具的帧不带动作状态表（没调 `ConfigureActions`），所以每一组的充能都是读不到的。
    /// 若从 `CreateStart` 起手，这些组会是满层——症状是"看起来随时能打"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProjectionStartsFromEmptyUnknownInsteadOfAFullStart()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        // 战斗终点未知：视界不是终点。
        Assert.Equal(PlannerClock.UnknownMs, state.CombatEndMs);

        // 复唱组：一个层都不许有，而且每一组都要标成未知来源。
        Assert.True(state.RecastGroupCount > 0, "the recast table must still be built");
        for (var index = 0; index < state.RecastGroupCount; index++)
        {
            var group = state.RecastGroups[index];
            Assert.Equal(0, group.Charges);
            Assert.False(group.Stamp.IsKnown, $"group {group.GroupKey} claims to know its charges");
        }

        // 量谱：帧说 `JobGauge` 不是 null 但那份量谱是全 0 的对象，所以这里会真的读到 0。
        // 关键判据是"它来自帧"，而不是"它等于某个常数"——下一轮的读数是帧说了算。
        Assert.True(state.TryGetGauge(PlanGaugeField.SoulVoice, out var soulVoice));
        Assert.Equal(0, soulVoice);
    }

    /// <summary>
    /// GCD 剩余未知 ≠ GCD 已就绪。
    ///
    /// <para>
    /// 这条守着 <see cref="PlannerState.IsGcdReady"/> 的哨兵陷阱：`UnknownMs` 是
    /// <c>long.MinValue</c>，裸比 `&lt;= 0` 为真，于是"读不到"会被读成"随时能按"。
    /// 判据分两侧：未知 ⇒ 不就绪且带未知位；真读到的 0 ⇒ 就绪且不带未知位。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnknownGcdRemainderIsNotReadAsReady()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        // 夹具帧的 `ExecutionWindow` 是 `default`，两个剩余量都是 null = 读不到。
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.True(state.GcdRemainingUnknown);
        Assert.False(state.IsGcdReady);
        Assert.Equal(PlannerClock.UnknownMs, state.GcdRemainingMs);
        Assert.Equal(PlannerClock.UnknownMs, state.NextGcdAtMs);

        Assert.True(state.AnimationLockUnknown);
    }

    /// <summary>
    /// 读到 0 才是真的"已就绪"。
    ///
    /// <para>
    /// 上一条证明未知不就绪，这一条证明已知的 0 仍然就绪——否则"未知"会被实现成
    /// "永远不就绪"，而那样整个搜索域会退化成只有等待，读数上却全绿。
    /// </para>
    /// </summary>
    [Fact]
    public void AReadGcdRemainderOfZeroIsStillReady()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            var withWindow = frame with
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
                    RemainingWeaveCapacity: 2,
                    CanSubmitGcd: true,
                    OgcdQueueOpen: true,
                    CanSubmitOgcd: true,
                    SecondHalfOpen: false,
                    ClosedForCycle: false)
            };

            observation.Refresh(withWindow);
            state = projector.Project(kernel, observation, withWindow);
        }));

        Assert.False(state.GcdRemainingUnknown);
        Assert.True(state.IsGcdReady);
        Assert.False(state.AnimationLockUnknown);
        Assert.Equal(0L, state.AnimationLockRemainingMs);

        // 窗口读到了，那么这两项就不该再进缺口清单。
        Assert.DoesNotContain(BardProjectionMatrix.GcdRemainingMs, projector.ProjectionGaps);
        Assert.DoesNotContain(BardProjectionMatrix.AnimationLockRemainingMs, projector.ProjectionGaps);
    }

    /// <summary>
    /// 一个在转的 GCD 不是"已就绪"。
    ///
    /// <para>
    /// 这条挡的是反方向的偷懒：把 `IsGcdReady` 直接写成常量 true（"反正未知也放行"）。
    /// 剩余 1 200 ms 时 GCD 动作必须被挡。
    /// </para>
    /// </summary>
    [Fact]
    public void ARunningGcdIsNotReady()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            var withWindow = frame with
            {
                ExecutionWindow = frame.ExecutionWindow with
                {
                    GcdDurationMs = 2_500,
                    GcdRemainingMs = 1_200,
                    AnimationLockRemainingMs = 0
                }
            };

            observation.Refresh(withWindow);
            state = projector.Project(kernel, observation, withWindow);
        }));

        Assert.False(state.GcdRemainingUnknown);
        Assert.False(state.IsGcdReady);
        Assert.Equal(1_200L, state.GcdRemainingMs);
        Assert.Equal(3_000L + 1_200L, state.NextGcdAtMs);
    }

    /// <summary>
    /// 量谱读不到时一个槽都不进表，而不是写一排"已知的 0"。
    ///
    /// <para>
    /// `TryGetGauge` 返回 false = "这个状态里没有这个字段"。填 0 会让"没在唱歌"
    /// 这个结论凭空成立，而所有依赖量谱的动作的合法性都跟着变。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnreadableGaugeIsAbsentInsteadOfZero()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.Gauge = null;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.False(state.TryGetGauge(PlanGaugeField.ActiveSong, out _));
        Assert.False(state.TryGetGauge(PlanGaugeField.SoulVoice, out _));

        // 读不到量谱必须被点名，否则"没读到"与"是 0"在下游无法区分。
        Assert.Contains(BardProjectionMatrix.ActiveSong, projector.ProjectionGaps);
    }

    /// <summary>
    /// 尾声按种类聚合，不按槽位顺序读。
    ///
    /// <para>
    /// 两侧分组维度不同：内核 `CodaMage/CodaArmy/CodaWanderer` 是三种尾声各一位，
    /// 帧 `Coda1/2/3` 是三个槽（谁先拿到谁占前面）。按位置映射（`CodaMage = Coda1 == Mage`）
    /// 会把中途进槽的尾声整个丢掉，而丢掉之后每个读数仍是"一个 0 或 1"，没有可见症状，
    /// 后果只是尾声计数少一：`RadiantFinale` 层数与 `Apex Arrow` 的门跟着错。
    /// 夹具把 Mage 放在第 2 格、Army 缺席，正确实现必须报 `CodaMage = 1` / `CodaArmy = 0`。
    /// </para>
    /// </summary>
    [Fact]
    public void CodaKindsAreAggregatedAcrossSlotsInsteadOfReadPositionally()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.Gauge = new JobGaugePayload(
            JobGaugeKind.Bard,
            1,
            new BardGauge(
                BardSong.WanderersMinuet,
                12_000,
                2,
                55,
                BardCoda.None,
                BardCoda.Mage,
                BardCoda.Wanderer));

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.True(state.TryGetGauge(PlanGaugeField.CodaMage, out var mage));
        Assert.Equal(1, mage);
        Assert.True(state.TryGetGauge(PlanGaugeField.CodaArmy, out var army));
        Assert.Equal(0, army);
        Assert.True(state.TryGetGauge(PlanGaugeField.CodaWanderer, out var wanderer));
        Assert.Equal(1, wanderer);

        Assert.True(state.TryGetGauge(PlanGaugeField.SoulVoice, out var soulVoice));
        Assert.Equal(55, soulVoice);
        Assert.True(state.TryGetGauge(PlanGaugeField.Repertoire, out var repertoire));
        Assert.Equal(2, repertoire);
    }

    /// <summary>
    /// 自身状态表只收挂在玩家身上的那些。
    ///
    /// <para>
    /// 旧投影一条都不填，于是 `BardMechanics` 的所有 proc 前提在推演里恒为"没有"，
    /// 那些动作在搜索域里结构上不可达。反方向的错是把敌人身上的 DoT 也收进自身表。
    /// 判据：玩家身上的两条进表、敌人身上的那条不进。
    /// </para>
    /// </summary>
    [Fact]
    public void SelfStatusesComeFromThePlayerOnly()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.Statuses.Add(new StatusSnapshot(1, BardStatusIds.HawksEye, 1, 20_000, 0));
        harness.Statuses.Add(new StatusSnapshot(1, BardStatusIds.Barrage, 1, null, 0));
        harness.Statuses.Add(new StatusSnapshot(7, BardStatusIds.CausticBite, 1, 15_000, 0));

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));
        Assert.Equal(2, state.SelfStatusCount);
        Assert.Equal(0L, projector.DroppedSelfStatuses);

        var hawksEye = FindStatus(state, BardStatusIds.HawksEye);
        // 绝对到期时刻 = 观测时刻 + 剩余；不是剩余量本身。
        Assert.Equal(3_000L + 20_000L, hawksEye.ExpiresAtMs);
        Assert.True(hawksEye.Stamp.IsKnown);
        Assert.Equal(PlanFactStamp.Observed, hawksEye.Stamp);

        // 到期读不到的那条保留在表里但到期未知：`IsActiveAt` 对未知到期返回 false，
        // 所以它不会让任何 proc 前提凭空成立。丢掉它会让"这个 buff 在不在"整个消失。
        var barrage = FindStatus(state, BardStatusIds.Barrage);
        Assert.False(barrage.HasKnownExpiry);
        Assert.False(barrage.IsActiveAt(3_000));

        // 敌人身上的 DoT 不许进自身表。
        Assert.Equal(0u, FindStatusOrZero(state, BardStatusIds.CausticBite));
    }

    /// <summary>
    /// 复唱层数按内核的组键填，不按帧里的冷却组下标。
    ///
    /// <para>
    /// 帧的 `ActionStateSnapshot.RecastGroup` 是游戏自己的组下标，内核的组键由
    /// `BardActionTable.GroupKeyOf` 派生（GCD=57、失血箭族=9、独占=100+动作 id）。
    /// 直接比会让所有独占组永远填不上充能，症状只是"那些 oGCD 从来不合法"。
    /// 这里给失血箭（组 9）报 2 层，断言内核那一组的层数真的是 2。
    /// </para>
    /// </summary>
    [Fact]
    public void RecastChargesAreFilledByKernelGroupKey()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            var withActions = frame with
            {
                ActionStates = new[]
                {
                    ChargeState(110u, currentCharges: 2, maximumCharges: 3, nextChargeRemainingMs: 8_000)
                }
            };

            observation.Refresh(withActions);
            state = projector.Project(kernel, observation, withActions);
        }));

        var group = FindGroup(state, BardActionTable.BloodletterRecastGroup);

        // 夹具恰好报 2 层（真实是 3 层上限）；读的是帧，不是事实表。
        Assert.Equal(2, group.Charges);
        Assert.Equal(BardActionTable.BloodletterRecastGroup, group.GroupKey);
        Assert.True(group.Stamp.IsKnown);
        Assert.Equal(3_000L + 8_000L, group.NextChargeAtMs);

        // GCD 组没被这条动作带偏：它仍然是 0 层 + 未知。
        var gcdGroup = FindGroup(state, BardActionTable.GcdRecastGroup);
        Assert.Equal(0, gcdGroup.Charges);
        Assert.False(gcdGroup.Stamp.IsKnown);
    }

    /// <summary>
    /// 在途动作按 `AttemptId` 折叠：已定论的不算在途。
    ///
    /// <para>
    /// `BardObservation` 直接数 `Submitted` 是追加式历史的误读——
    /// 同一个 attempt 后面还会追加 `Confirmed`，旧的那条 `Submitted` 并不会消失。
    /// 夹具里一个 attempt 有 Submit + Confirm 两条、另一个只有 Submit，
    /// 所以正确的在途数是 1，直接数 `Submitted` 会得到 2。
    /// </para>
    /// </summary>
    [Fact]
    public void InFlightEntriesAreCollapsedByAttemptId()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var settledAttempt = new AttemptId(1, 1);
        var openAttempt = new AttemptId(1, 2);

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            var withHistory = frame with
            {
                ExecutionHistory = new ExecutionHistory(new[]
                {
                    HistoryEntry(settledAttempt, ExecutionHistoryState.Submitted, 2_900),
                    HistoryEntry(settledAttempt, ExecutionHistoryState.Confirmed, 2_950),
                    HistoryEntry(openAttempt, ExecutionHistoryState.Submitted, 2_980)
                })
            };

            observation.Refresh(withHistory);
            state = projector.Project(kernel, observation, withHistory);
        }));

        Assert.Equal(1, state.InFlightCount);
        Assert.Equal(openAttempt.Sequence, state.InFlight[0].AttemptId);
        Assert.Equal(PlanInFlightState.Submitted, state.InFlight[0].State);
        Assert.Equal(0L, projector.DroppedInFlight);
    }

    /// <summary>
    /// 解析器交给调度器的那一发会进投影，且跨帧累加、`Reset()` 之后归零。
    ///
    /// <para>
    /// 这份表是"这一场唱过几次"的唯一来源：`PlannerState.ActionUseCounts` 每帧从 `EmptyUnknown`
    /// 重建，规划器自己的 `RecordActionUse` 也只在搜索路径里累加，投影回来永远是空的。
    /// 训练器那条路不写执行 ledger，所以数历史也数不到——必须由解析器的交付点补上，
    /// 否则需要历史的规则（三首歌轮转）在 KPI 里永远是惰性的。
    /// </para>
    /// </summary>
    [Fact]
    public void UsesComeFromTheResolverAndAccumulateAcrossFrames()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.Equal(0, state.ActionUseCountOf(97));

        projector.NoteActionUse(97);

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.Equal(1, state.ActionUseCountOf(97));
        Assert.Equal(1, state.ActionUseCount);

        harness.NowMs = 4_000;
        projector.NoteActionUse(97);
        projector.NoteActionUse(97);

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.Equal(3, state.ActionUseCountOf(97));

        projector.Reset();

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.Equal(0, state.ActionUseCountOf(97));
        Assert.Equal(0, state.ActionUseCount);
    }

    /// <summary>
    /// 截断过的历史被点名，而不是被当成"真的没有在途"。
    ///
    /// <para>
    /// `CutoffMs &gt; 0` 表示历史被裁剪过：表里没有在途不足以说没有在途。
    /// 所以历史缺口必须显式可见。
    /// </para>
    /// </summary>
    [Fact]
    public void ATruncatedHistoryIsNamedAsAGap()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            var truncated = frame with
            {
                ExecutionHistory = new ExecutionHistory(ReadOnlyMemory<ExecutionHistoryEntry>.Empty, 1_000)
            };

            observation.Refresh(truncated);
            state = projector.Project(kernel, observation, truncated);
        }));

        Assert.Contains(BardProjectionMatrix.HistoryCutoffMs, projector.ProjectionGaps);
    }

    /// <summary>
    /// 丢过事件也单独点名。
    ///
    /// <para>
    /// 与上一条成因不同（宿主丢批 vs 本地剪枝），所以不许合并成同一个键——
    /// 合并之后"这一场到底哪一环丢了"就再也查不出来。
    /// </para>
    /// </summary>
    [Fact]
    public void LostEventsAreNamedSeparatelyFromATruncatedHistory()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.EventLoss = new EventLoss(EventLossKind.Partial, "SequenceGap");

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.Contains(BardProjectionMatrix.HistoryCutoffMs + ":event-loss", projector.ProjectionGaps);
        Assert.DoesNotContain(BardProjectionMatrix.HistoryCutoffMs, projector.ProjectionGaps);
    }

    /// <summary>
    /// 没有会话号时不能在投影里假装"同一个 ObjectId 就是同一场里的那个"。
    ///
    /// <para>
    /// 会话号是"跨场作废"的唯一依据。读不到它必须进缺口清单，而不是按 0 处理——
    /// 按 0 处理会让换号后的目标生命周期序号沿用上一场。
    /// </para>
    /// </summary>
    [Fact]
    public void AMissingSessionIdIsNamedAsAGap()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.RuntimeSessionId = 0;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.Contains(BardProjectionMatrix.SessionEpoch, projector.ProjectionGaps);
    }

    /// <summary>
    /// 缺口清单不是"永远非空"的噪音。
    ///
    /// <para>
    /// 这一条与上面几条合起来才成立：一帧把该给的都给了，清单就必须是空的。
    /// 一份总是报警的清单与没有清单等价，而后者会让"读不到"重新变成默认。
    /// </para>
    /// </summary>
    [Fact]
    public void ACompleteFrameReportsNoGaps()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            var complete = frame with
            {
                ExecutionWindow = frame.ExecutionWindow with
                {
                    GcdDurationMs = 2_500,
                    GcdRemainingMs = 0,
                    AnimationLockRemainingMs = 0
                },
                ExecutionHistory = new ExecutionHistory(ReadOnlyMemory<ExecutionHistoryEntry>.Empty, 0)
            };

            observation.Refresh(complete);
            state = projector.Project(kernel, observation, complete);
        }));

        Assert.Empty(projector.ProjectionGaps);
    }

    /// <summary>
    /// 矩阵里 `Absent` 的那几项是"缺能力"，不是"这一帧没读到"。
    ///
    /// <para>
    /// 两者混在一张表里会让"帧契约缺字段"看起来像"某个采样器偶尔失败"，
    /// 于是永远没人去补字段。所以 `AbsentFields()` 必须能被单独取出来，
    /// 而且它不含本帧真的缺的那两项（GCD/动画锁剩余）。
    /// </para>
    /// </summary>
    [Fact]
    public void AbsentFieldsAreSeparatedFromThisFramesGaps()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        var absent = BardProjectionMatrix.AbsentFields();
        Assert.Contains(BardProjectionMatrix.MuseEthos, absent);
        Assert.Contains(BardProjectionMatrix.GlobalProcTicks, absent);
        Assert.Contains(BardProjectionMatrix.EnemyHitbox, absent);
        Assert.DoesNotContain(BardProjectionMatrix.GcdRemainingMs, absent);

        // 本帧的缺口确实含那两项：这一帧的窗口是 `default`，两个剩余量都读不到。
        Assert.Contains(BardProjectionMatrix.GcdRemainingMs, projector.ProjectionGaps);
        Assert.Contains(BardProjectionMatrix.AnimationLockRemainingMs, projector.ProjectionGaps);
    }

    /// <summary>
    /// 敌人身上的 DoT 进的是敌人槽位，不是自身表。
    ///
    /// <para>
    /// 这是 `EnemyDots` 那一行的落点。旧投影一张敌人状态表都不填，于是 `BardMechanics` 的
    /// `RefreshOnly` 前提（"目标身上已经有这条状态才刷新"）在推演里恒为假——
    /// "刷 DoT"那条路径结构上不在搜索域里，而搜索照样能交出一份看起来完整的方案。
    /// </para>
    /// <para>
    /// 到期时刻同样是绝对的（`NowMs + 剩余`），因为状态要能被纯值复制并随意推进时钟。
    /// </para>
    /// </summary>
    [Fact]
    public void EnemyDotsLandOnTheEnemySlotInsteadOfTheSelfTable()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.Statuses.Add(new StatusSnapshot(7, BardStatusIds.CausticBite, 1, 15_000, 0));
        harness.Statuses.Add(new StatusSnapshot(7, BardStatusIds.Stormbite, 1, 9_000, 0));

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));
        Assert.Equal(1, state.EnemyCount);
        Assert.Equal(0L, projector.DroppedEnemyStatuses);

        var caustic = FindEnemyStatus(state, BardStatusIds.CausticBite);
        Assert.Equal(3_000L + 15_000L, caustic.ExpiresAtMs);
        Assert.True(caustic.IsActiveAt(3_000));
        Assert.Equal(PlanFactStamp.Observed, caustic.Stamp);

        var storm = FindEnemyStatus(state, BardStatusIds.Stormbite);
        Assert.Equal(3_000L + 9_000L, storm.ExpiresAtMs);

        // 同一条 DoT 不许同时出现在自身表里：两侧的容量与语义都不同（自身 16 / 每敌 8）。
        Assert.Equal(0u, FindStatusOrZero(state, BardStatusIds.CausticBite));
    }

    /// <summary>
    /// 两条来路都不是玩家自己打的 DoT 都不算诗人的。
    ///
    /// <para>
    /// 一条来源是 42（另一个诗人），一条来源读不到（`null`）。双诗人同队时，
    /// 另一个诗人的 DoT 与我的状态 id 完全相同（1200/1201），只有 `SourceObjectId` 不同，
    /// 而"来源读不到"最常见的成因就是"这是另一个诗人挂的、观测没给来源"。
    /// 收下它的后果不是"重复施加"，而是以为自己的 DoT 还在、于是不刷新——
    /// 快照倍率与跳伤都不是我的，却按我的收益在算。
    /// </para>
    /// <para>
    /// 所以契约是正向判据：只有 `SourceObjectId == 玩家` 才进表，两种非自己的来路
    /// 都落进 <see cref="BardStateProjector.ForeignEnemyStatuses"/> 这个归属读数
    /// （与 <see cref="BardStateProjector.DroppedEnemyStatuses"/> 那个容量读数分开）。
    /// 代价是"观测读不到来源"时会把一条真是自己的 DoT 当不存在——那是退化成"看不见"，
    /// 有 `BardProjectionMatrix.EnemyDots` 可以报缺口；算错了没有任何地方能发现。
    /// </para>
    /// </summary>
    [Fact]
    public void ADotFromSomeoneElseIsNotCountedAsTheBardsOwn()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        // 施加者是 42（队友），不是玩家 1。
        harness.Statuses.Add(new StatusSnapshot(7, BardStatusIds.CausticBite, 42, 15_000, 0));
        // 来源未知的那条同样不收：双诗人队里它最常见就是"另一个诗人挂的"。
        harness.Statuses.Add(new StatusSnapshot(7, BardStatusIds.Stormbite, null, 15_000, 0));
        // 玩家自己挂的那条必须收下——否则这条用例会退化成"什么都收不到"也能过。
        harness.Statuses.Add(new StatusSnapshot(7, BardStatusIds.Stormbite, 1, 12_000, 0));

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));
        Assert.Equal(0u, FindEnemyStatusOrZero(state, BardStatusIds.CausticBite));

        // 自己那条在，且到期时刻按自己那条的剩余算（12 000 而不是别人的 15 000）。
        var storm = FindEnemyStatusOrZero(state, BardStatusIds.Stormbite);
        Assert.NotEqual(0u, storm);
        var slot = FindEnemyStatus(state, BardStatusIds.Stormbite);
        Assert.Equal(3_000L + 12_000L, slot.ExpiresAtMs);

        // 归属读数：两条非自己的（42 的烈毒咬箭、来源未知的狂风蚀箭）都被记下来。
        Assert.Equal(2L, projector.ForeignEnemyStatuses);
        Assert.Equal(0L, projector.DroppedEnemyStatuses);
    }

    /// <summary>
    /// 到期读不到的 DoT 不占槽位。
    ///
    /// <para>
    /// `PlanStatusSlot.IsActiveAt` 对未知到期返回 false，所以填一条进去不会让任何前提凭空成立，
    /// 只会占掉每敌 8 格里的一个并把真正已知的挤出去。这类"填了没用还有害"的值一律不进表。
    /// </para>
    /// </summary>
    [Fact]
    public void ADotWithAnUnreadableExpiryDoesNotTakeASlot()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.Statuses.Add(new StatusSnapshot(7, BardStatusIds.CausticBite, 1, null, 0));

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        Assert.Equal(0u, FindEnemyStatusOrZero(state, BardStatusIds.CausticBite));
    }

    private static PlanStatusSlot FindStatus(in PlannerState state, uint statusId)
    {
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            if (state.SelfStatuses[index].StatusId == statusId)
                return state.SelfStatuses[index];
        }

        throw new Xunit.Sdk.XunitException($"status {statusId} is not in the projected self table");
    }

    private static uint FindStatusOrZero(in PlannerState state, uint statusId)
    {
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            if (state.SelfStatuses[index].StatusId == statusId)
                return statusId;
        }

        return 0;
    }

    /// <summary>当前目标槽位上某个状态的一条读法；找不到时抛。</summary>
    private static PlanStatusSlot FindEnemyStatus(in PlannerState state, uint statusId)
    {
        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
            {
                var slot = state.Enemies[enemy].Statuses[index];
                if (slot.IsUsed && slot.StatusId == statusId)
                    return slot;
            }
        }

        throw new Xunit.Sdk.XunitException($"status {statusId} is not on any projected enemy");
    }

    /// <summary>同上，但找不到时返回 0（用于"这条不该在表里"的断言）。</summary>
    private static uint FindEnemyStatusOrZero(in PlannerState state, uint statusId)
    {
        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
            {
                var slot = state.Enemies[enemy].Statuses[index];
                if (slot.IsUsed && slot.StatusId == statusId)
                    return statusId;
            }
        }

        return 0;
    }

    /// <summary>
    /// 相位时钟与结算时钟分开：`PhaseNowMs` 取自"本场经过时间"，`NowMs` 取自帧采样时刻。
    ///
    /// <para>
    /// 真机上两者相差"进程启动到开怪"的时长。L2 的相位特征（队伍支援窗、特征 0）必须读前者，
    /// 否则 `%45s` / `%120s` 的相位落在任意位置——真机 199 秒 `battle-voice` / `radiant-finale`
    /// 一发没有就是这条。
    /// </para>
    /// </summary>
    [Fact]
    public void ThePhaseClockIsTheFightClockNotTheFrameClock()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 5_000;

        var projector = new BardStateProjector();
        var kernel = new BardPlanningKernel(long.MaxValue);
        var observation = new BardObservation();
        PlannerState state = default;

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            state = projector.Project(kernel, observation, frame);
        }));

        // 契约：相位就是观测层的本场经过时间，结算时钟就是帧时刻。
        Assert.Equal(observation.State.ElapsedMs, state.PhaseNowMs);
        Assert.Equal(harness.NowMs, state.NowMs);

        // 这条跑道上帧时刻（5 000）远大于本场经过时间（首帧 = 0）——两个时钟不相等才是常态。
        Assert.NotEqual(state.NowMs, state.PhaseNowMs);
    }

    private static PlanRecastSlot FindGroup(in PlannerState state, int groupKey)
    {
        for (var index = 0; index < state.RecastGroupCount; index++)
        {
            if (state.RecastGroups[index].GroupKey == groupKey)
                return state.RecastGroups[index];
        }

        throw new Xunit.Sdk.XunitException($"recast group {groupKey} is not in the projected table");
    }

    private static ActionStateSnapshot ChargeState(
        uint canonicalId,
        byte currentCharges,
        byte maximumCharges,
        long nextChargeRemainingMs) =>
        new(
            ActionKey: new ActionCatalogKey("bloodletter"),
            Availability: Availability.Available,
            CanonicalId: canonicalId,
            ResolvedId: canonicalId,
            IsUnlocked: true,
            IsUsable: true,
            CooldownDurationMs: 15_000,
            CooldownRemainingMs: 0,
            CurrentCharges: currentCharges,
            MaximumCharges: maximumCharges,
            NextChargeRemainingMs: nextChargeRemainingMs,
            CastTimeMs: 0,
            AnimationLockMs: 600,
            RecastGroup: 9,
            RangeYalms: 25,
            TargetCompatibility: ActionTargetCompatibility.Hostile);

    private static ExecutionHistoryEntry HistoryEntry(
        AttemptId attemptId,
        ExecutionHistoryState state,
        long atMs) =>
        new(
            Sequence: attemptId.Sequence,
            AttemptId: attemptId,
            RequestId: null,
            ActionKey: new ActionCatalogKey("heavy-shot"),
            ActualId: 97,
            ActorObjectId: 1,
            TargetObjectId: 7,
            TargetLocationYalms: null,
            OccurredAtMs: atMs,
            State: state,
            Evidence: ExecutionEvidenceKind.RequestAccepted)
        {
            EffectiveAtMs = atMs
        };
}

