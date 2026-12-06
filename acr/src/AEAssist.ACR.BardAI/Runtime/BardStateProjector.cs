using AEAssist.ACR.BardAI.Bard;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// **把当帧观测投影成规划起点状态**。投影只回答「这一帧世界长什么样」，规划侧负责「拿到这个世界之后怎么规划」。
/// 生命周期发号器、缺口清单、容量溢出计数都是跨帧累积的投影副作用，归这里；规划侧只读它们的出口。
/// 它不认识缓存与估值——没有字段或参数与方案有关。
/// </summary>
public sealed class BardStateProjector
{
    // 把帧上的 ObjectId 折成规划器的生命周期身份。**它必须是跨帧的**：
    // 序号的意义就是"这一次出现"与"上一次出现"不同，单帧内发号发不出这个区别。
    private readonly PlannerTargetLifecycles _targets = new();

    // 容量溢出计数（只读读数，不进状态）。
    private long _droppedSelfStatuses;
    private long _droppedInFlight;
    private long _droppedEnemyStatuses;

    // 每帧投影时收集的"这一帧没读到"的字段名；投影结束后交给 ProjectionGaps。
    private readonly List<string> _gaps = [];

    /// <summary>
    /// 被丢掉的目标状态条数中，因「不是自己施加的」而丢的那部分。与 <see cref="DroppedEnemyStatuses"/> 分开报：
    /// 后者是**容量**读数，这一条是**归属**读数；混在一起时双诗人队里「我的 DoT 被别人的挤掉」会表现成容量不足。
    /// </summary>
    private long _foreignEnemyStatuses;

    /// <summary>
    /// 累计因为容量已满而没有进投影的目标数。单独暴露而不是让 AddTarget 抛：一帧最多三个目标，正常路径走不到，
    /// 但「走不到」不等于「不许有读数」——加第四个目标时这里先涨，而不是在帧循环里抛。
    /// </summary>
    public long DroppedTargets { get; private set; }

    /// <summary>累计因为容量已满而**没有**进投影的自身状态条数（容量 <see cref="PlanCapacity.SelfStatuses"/>）。</summary>
    public long DroppedSelfStatuses => _droppedSelfStatuses;

    /// <summary>累计因为容量已满而**没有**进投影的在途动作条数（容量 <see cref="PlanCapacity.InFlight"/>）。</summary>
    public long DroppedInFlight => _droppedInFlight;

    /// <summary>累计因为容量已满而没有进投影的敌人状态条数（容量 <see cref="PlanCapacity.EnemyStatusesPerEnemy"/>）。</summary>
    public long DroppedEnemyStatuses => _droppedEnemyStatuses;

    /// <summary>
    /// 累计因为不是自己施加的而没有进投影的敌人状态条数（双诗人队里最常见的就是另一个诗人的 DoT）。
    /// 与容量的 <see cref="DroppedEnemyStatuses"/> 分开：这个数长期非零说明队里真有别的诗人在铺 DoT。
    /// </summary>
    public long ForeignEnemyStatuses => _foreignEnemyStatuses;

    /// <summary>
    /// 最近一帧投影这一帧没读到的字段名（不是「结构上没有」——那类由 <see cref="BardProjectionMatrix"/> 的
    /// `Absent` 标注）。这里的缺口下一帧可能补上，结构性的缺口只能靠补帧契约消失。
    /// **空数组不等于「全知道」**：它只覆盖这一帧问过的字段。
    /// </summary>
    public IReadOnlyList<string> ProjectionGaps { get; private set; } = [];

    /// <summary>本帧时间轴投影的读数：写了几条、丢了几条、下一个里程碑在哪。</summary>
    public BardTimelineProjection.Result TimelineProjection { get; private set; }

    /// <summary>
    /// 这一场（不是这一次搜索）每个动作被确认提交过几次。`PlannerState.ActionUseCounts` 是规划器自己的转移
    /// ledger，每帧从 `EmptyUnknown` 重建，投影回来永远是空的——需要跨帧历史的规则（「三首歌里补唱最少的那首」）
    /// 靠这份表。表满时多出来的动作不记也不抛：这是读数，投影层抛异常会把整帧决策打断。
    /// </summary>
    private readonly PlanActionUseCounter[] _actionUses = new PlanActionUseCounter[PlanCapacity.ActionUseCounters];

    private int _actionUseCount;

    /// <summary>
    /// 记一次「解析器把这一发交给了调度器」。数据源是解析器的交付点而不是 `ExecutionHistory`：
    /// 训练器那条路不写执行 ledger，从历史里数会在 KPI 里恒得 0。记的是**决策**不是命中——
    /// 调度器可能因为预算或方案变更丢掉这一发。
    /// </summary>
    public void NoteActionUse(int actionId)
    {
        if (actionId <= 0)
            return;

        CountActionUse(actionId);
    }

    /// <summary>新一场：生命周期序号作废、累计读数归零。</summary>
    public void Reset()
    {
        _targets.Reset();
        _gaps.Clear();
        ProjectionGaps = [];
        TimelineProjection = default;
        DroppedTargets = 0;
        _droppedSelfStatuses = 0;
        _droppedInFlight = 0;
        _droppedEnemyStatuses = 0;
        _foreignEnemyStatuses = 0;
        Array.Clear(_actionUses);
        _actionUseCount = 0;
    }

    // 把这一场的次数表写进投影状态；表本身由 `NoteActionUse` 维护。
    private void ProjectActionUses(ref PlannerState state)
    {
        for (var index = 0; index < _actionUseCount; index++)
            state.ActionUseCounts[index] = _actionUses[index];
        state.ActionUseCount = _actionUseCount;
    }

    // 记一次提交；表满时**不记也不抛**（这是读数，不是不变量——见字段注释）。
    private void CountActionUse(int actionId)
    {
        for (var index = 0; index < _actionUseCount; index++)
        {
            if (_actionUses[index].ActionId != actionId)
                continue;
            _actionUses[index].Count++;
            return;
        }

        if (_actionUseCount >= _actionUses.Length)
            return;

        _actionUses[_actionUseCount++] = new PlanActionUseCounter { ActionId = actionId, Count = 1 };
    }
    /// <summary>
    /// 把当帧观测投影成规划起点状态。**只投影观测层真的有的量**，给不出的留未知、不编默认值；
    /// 唯一例外是宿主**声明**的时间轴（按 `PlanFactStamp.Estimated` 标注，见 `BardTimelineProjection`）。
    /// 投影放在包内而不是共享内核：内核只依赖纯值与职业事实，写 `BardObservation` 会反转依赖。
    /// </summary>
    public PlannerState Project(BardPlanningKernel kernel, BardObservation observation, ICombatFrame frame)
    {
        var state = default(PlannerState);
        Project(kernel, observation, frame, ref state);
        return state;
    }

    /// <summary>
    /// 就地把当帧观测投影写入 <paramref name="state"/>，消除按值返回 7 KB <see cref="PlannerState"/> 拷贝。
    /// </summary>
    public void Project(BardPlanningKernel kernel, BardObservation observation, ICombatFrame frame, ref PlannerState state)
    {
        // 起点是 `EmptyUnknown`，不是 `CreateStart`：后者是训练夹具的起点（满层复唱、满资源、11 个「已知的 0」），
        // 那些假设对生产帧是编造——玩家可能正在冷却、正在读条、量谱可能根本读不到。
        _gaps.Clear();
        kernel.InitEmptyUnknown(ref state);
        var facts = observation.State;

        state.NowMs = facts.NowMs;

        // `NowMs` 是帧采样时刻（真机 = 游戏进程单调时钟），`PhaseNowMs` 是本场从 0 起算的经过时间；
        // 后者只作为投影事实保留，决策层不再用它落相位。
        state.PhaseNowMs = facts.ElapsedMs;

        // `CombatEndMs` 只由时间轴的终点声明填，其余保持 `UnknownMs`。它不是视界：把 `h` 写进来会让
        // `TerminalValue` 在视界处返回 0，「叶子价值没估」就从读数上整个消失。
        ProjectHealth(ref state, in facts);
        ProjectDurations(frame, ref state);
        ProjectCountdown(frame, ref state);
        ProjectSelf(frame, ref state, in facts);
        ProjectGauge(ref state, frame);
        ProjectRecastGroups(frame, ref state);
        ProjectInFlight(frame, ref state);
        ProjectGaps(frame);
        ProjectActionUses(ref state);
        ProjectTargets(frame, ref state, in facts);
        // 开关层：只认时间轴声明（`BurstAllowanceAt` 的 `Allowed`/`Forbidden`）。没有声明 ⇒ 不约束：
        // `InBurstWindow` 为真、`BurstWindowKnown` 为假。不再有「固定 120 秒默认轴」这类回退判据。
        var timelineNow = facts.TimelineElapsedMs ?? state.NowMs;
        var declaredBurst = observation.Timeline.BurstAllowanceAt(timelineNow);
        state.InBurstWindow = declaredBurst ?? true;
        state.BurstWindowKnown = declaredBurst is not null;
        // 窗距离与上面同一时刻、同一份窗口表：窗内 0；窗外距最近一个未来 `Allowed` 起点；没声明 -1。
        state.NextBurstInMs = declaredBurst switch
        {
            null => -1L,
            true => 0L,
            _ => NextAllowedBurstStartInMs(observation.Timeline.BurstWindows, timelineNow),
        };

        // **终局爆发**：主目标快死时开闸，攒着的资源尽快花；判据在 `BardFinalBurst`。
        state.InFinalBurst = facts.InFinalBurst;

        // 歌轴周期：时间轴声明了 `Allowed` 时段时取「最近一次爆发起点 → 下一次爆发起点」；没声明留 0，
        // `BardSongCycle` 退回 120 秒复唱周期（木桩/离线路径逐位不变）。
        state.BurstCycleMs =
            BardSongCycle.TryCycleFromBurstWindows(observation.Timeline.BurstWindows, timelineNow, out var burstCycle)
                ? burstCycle
                : 0;
        // 时间轴进状态放最后：前面的投影都会往 `_gaps` 写缺口，时间轴投影自己也要报截断计数。
        // `observation.Timeline` 是宿主发布的**声明**，不随帧变化。
        TimelineProjection = BardTimelineProjection.Project(ref state, observation.Timeline, in facts);
        if (TimelineProjection.Dropped > 0)
            _gaps.Add(BardProjectionMatrix.TimelineEvents + ":truncated");

        ProjectionGaps = _gaps.Count == 0 ? Array.Empty<string>() : _gaps.ToArray();
    }

    /// <summary>
    /// 血量与死亡：观测层只给**百分比**，按 100 缩放成自洽的相对量，不能当真实 HP 用于伤害计算。
    /// 读不到时留 0 且不假装满血：`Hp = 0` 在机制判据里是「一个打就死」，写 100 会让判据永远说不会。
    /// </summary>
    private void ProjectHealth(ref PlannerState state, in BardState facts)
    {
        state.MaxHp = 100;
        state.Hp = facts.IsDead ? 0u : (uint)Math.Clamp(facts.PlayerHpPercent, 0, 100);
        state.IsDead = facts.IsDead;
    }

    /// <summary>
    /// 倒计时：**把「还有多久开怪」投影成状态里的一等事实**。玩家或当前目标进入战斗就一定不在倒计时里
    /// （抢开走这条路：目标 `InCombat` 先翻真而 `CountdownRemainingMs` 可能残留一帧），否则读
    /// `CountdownRemainingMs`，为负或缺失就是没有倒计时。
    /// `InCountdown` 与数值分开写：`long` 的默认 0 读作「刚好归零」，那是最危险的一档。
    /// </summary>
    private static void ProjectCountdown(ICombatFrame frame, ref PlannerState state)
    {
        var encounter = frame.Encounter;
        if (encounter.InCombat == true
            || FrameQuery.IsCurrentTargetInCombat(frame)
            || encounter.CountdownRemainingMs is not { } remaining
            || remaining < 0)
        {
            state.InCountdown = false;
            state.CountdownRemainingMs = PlannerClock.UnknownMs;
            return;
        }

        state.InCountdown = true;
        state.CountdownRemainingMs = remaining;
    }

    /// <summary>
    /// GCD 剩余、动画锁、读条：**读得到就照搬，读不到留 `UnknownMs`**。最关键的一条是「读不到 ≠ 0」：
    /// `UnknownMs` 会让 GCD lane 拒绝起手，0 会让它立刻放行（等于观测缺失时连打两个 GCD）。
    /// 所以本方法直接读帧，不读 `BardState` 里已经折平的数。
    /// </summary>
    private static void ProjectDurations(ICombatFrame frame, ref PlannerState state)
    {
        var window = frame.ExecutionWindow;
        // 读不到时同时写哨兵与未知位：只写哨兵不够（`IsGcdReady` 是 `<= 0`，哨兵会让「读不到」被读成「已就绪」）。
        if (window.GcdRemainingMs is { } gcdRemaining)
        {
            state.GcdRemainingMs = Math.Max(0, gcdRemaining);
            state.GcdRemainingUnknown = false;
        }
        else
        {
            state.GcdRemainingMs = PlannerClock.UnknownMs;
            state.GcdRemainingUnknown = true;
        }

        if (window.AnimationLockRemainingMs is { } animationLock)
        {
            state.AnimationLockRemainingMs = Math.Max(0, animationLock);
            state.AnimationLockUnknown = false;
        }
        else
        {
            state.AnimationLockRemainingMs = PlannerClock.UnknownMs;
            state.AnimationLockUnknown = true;
        }

        // 织入容量：宿主报了才写，没报保持未知。极性刻意与上面两项相反——默认必须等于「不拦」，
        // 否则不填它的调用点会以为一格都织不进去。判据用 `GcdQueueOpenMs` 而不是 `WeavesThatFit`：
        // 后者是无符号 int，「算出来是 0」与「没人算过」同形。
        if (window.GcdQueueOpenMs is not null)
        {
            state.WeaveSlotsAvailable = Math.Max(0, window.WeavesThatFit);
            state.WeaveCapacityKnown = true;
        }
        else
        {
            state.WeaveSlotsAvailable = 0;
            state.WeaveCapacityKnown = false;
        }

        // GCD 单槽时长：帧报了就用帧的（技能速度会改它），没报保留模型常数——那是**有意的保守近似**，
        // 不是把缺失读成 0，所以它没有未知位，矩阵里标 `Derived`。
        if (window.GcdDurationMs is { } gcdDuration && gcdDuration > 0)
            state.GcdDurationMs = gcdDuration;

        // 读条：两个字段都可读才填，否则按「没在读条」填 0。这里 0 是**正确的**已知值：
        // `CastRemainingMs = 0` 在 `IsLegal` 里就是「没有读条挡着」。
        var casting = frame.Player.IsCasting == true;
        state.CastActionId = casting ? (int)(frame.Player.CastActionId ?? 0u) : 0;
        state.CastRemainingMs = casting ? Math.Max(0, frame.Player.CastRemainingMs ?? 0) : 0;
        state.CastInterruptible = false;
    }

    /// <summary>
    /// 自身状态表：帧里挂在玩家身上的每一条都进 `SelfStatuses`。一条都不填，`BardMechanics` 的所有 proc 前提
    /// 在推演里恒为「没有」，那些动作在候选域里结构上不可达。
    /// 到期未知的状态不填而不是填 0：`IsActiveAt` 对未知到期本就返回 false，填进去只占槽位。
    /// </summary>
    private void ProjectSelf(ICombatFrame frame, ref PlannerState state, in BardState facts)
    {
        var playerId = frame.Player.ObjectId;
        if (playerId == 0)
            return;

        foreach (var status in frame.Statuses.Span)
        {
            if (status.TargetObjectId != playerId || status.StatusId == 0)
                continue;
            if (state.SelfStatusCount >= PlanCapacity.SelfStatuses)
            {
                _droppedSelfStatuses++;
                continue;
            }

            state.SelfStatuses[state.SelfStatusCount++] = new PlanStatusSlot
            {
                StatusId = status.StatusId,
                ExpiresAtMs = status.RemainingMs is { } remaining
                    ? facts.NowMs + Math.Max(0, remaining)
                    : PlannerClock.UnknownMs,
                Stacks = status.Stacks ?? 0,
                SourceObjectId = status.SourceObjectId ?? 0,
                CanDispel = status.CanDispel == true,
                Stamp = PlanFactStamp.Observed,
                // 自身状态上没有「跳伤倍率」这回事（那是敌人 DoT 的面板读数），保持未锁定。
                DotSnapshot = PlanDotSnapshot.Unlocked
            };
        }
    }

    /// <summary>
    /// 量谱：只在帧真的给了量谱时填，读不到时一个字段都不进表。写 0 = 「我知道它是 0」，不进表 = 「我不知道」。
    /// 帧契约的 `BardGauge` 没有 Muse/Ethos 与 GlobalProcTicks，那两行在 <see cref="BardProjectionMatrix"/>
    /// 里标 `Absent`——不是这一帧没读到，是结构上没有。
    /// </summary>
    private void ProjectGauge(ref PlannerState state, ICombatFrame frame)
    {
        if (frame.JobGauge?.Bard is not { } gauge)
        {
            _gaps.Add(BardProjectionMatrix.ActiveSong);
            return;
        }

        SetGauge(ref state, PlanGaugeField.ActiveSong, (int)gauge.ActiveSong);
        SetGauge(ref state, PlanGaugeField.SongRemainingMs, (int)Math.Max(0, gauge.SongRemainingMs));
        SetGauge(ref state, PlanGaugeField.Repertoire, gauge.Repertoire);
        SetGauge(ref state, PlanGaugeField.SoulVoice, gauge.SoulVoice);

        // 尾声按**种类**填，不按槽位顺序：内核是三种尾声各一位，帧的 `Coda1/2/3` 是三个槽（谁先拿到谁占前面），
        // 按位置写会把 `Coda2 == Mage` 那个整个丢掉，后果是尾声计数少一（`RadiantFinale` 层数与 `Apex Arrow`
        // 的门跟着错，只表现为那两发偶尔不合法）。
        var hasMage = gauge.Coda1 == BardCoda.Mage || gauge.Coda2 == BardCoda.Mage || gauge.Coda3 == BardCoda.Mage;
        var hasArmy = gauge.Coda1 == BardCoda.Army || gauge.Coda2 == BardCoda.Army || gauge.Coda3 == BardCoda.Army;
        var hasWanderer = gauge.Coda1 == BardCoda.Wanderer
            || gauge.Coda2 == BardCoda.Wanderer
            || gauge.Coda3 == BardCoda.Wanderer;
        SetGauge(ref state, PlanGaugeField.CodaMage, hasMage ? 1 : 0);
        SetGauge(ref state, PlanGaugeField.CodaArmy, hasArmy ? 1 : 0);
        SetGauge(ref state, PlanGaugeField.CodaWanderer, hasWanderer ? 1 : 0);
    }

    /// <summary>
    /// 复唱组层数：按帧的动作状态表逐组填真实充能。`EmptyUnknown` 给所有组 0 层，而 0 层会让所有带复唱的
    /// 动作用不了（候选域只剩等待），所以必须逐组问一遍；读不到就保持 0 层 + `Unknown` 戳——不知道有没有层
    /// 就别按。同一组有多条动作条目时取**最大层数**（失血箭一族共享组 9，取最大是为了不因表序丢信息）。
    /// </summary>
    private void ProjectRecastGroups(ICombatFrame frame, ref PlannerState state)
    {
        var states = frame.ActionStates.Span;
        if (states.IsEmpty)
            return;

        foreach (var action in states)
        {
            if (action.CurrentCharges is not { } current)
                continue;
            if (GroupKeyOf(in action) is not { } groupKey)
                continue;

            for (var slot = 0; slot < state.RecastGroupCount; slot++)
            {
                ref var group = ref state.RecastGroups[slot];
                if (group.GroupKey != groupKey)
                    continue;

                // **判据不能只写 `current > group.Charges`**：起点把每组置成 0 层 + `Unknown` 戳，而「0 层正在转」
                // 观测到的层数也是 0，于是那个组一次都不会被写——层数永远 0、`NextChargeAtMs` 永远未知，
                // `IsLegal` 认为那条 oGCD 永远不合法。判据是「本帧还没观测过」或「层数更高」。
                if (current > group.Charges || group.Stamp != PlanFactStamp.Observed)
                {
                    var perCharge = action.CooldownDurationMs is > 0 and var duration
                        ? Math.Max(group.PerChargeMs, duration)
                        : group.PerChargeMs;
                    group.Charges = current;
                    group.NextChargeAtMs = action.NextChargeRemainingMs is { } next && next > 0
                        ? state.NowMs + next
                        : current >= group.MaxCharges
                            ? PlannerClock.UnknownMs
                            : state.NowMs + perCharge;
                    group.Stamp = PlanFactStamp.Observed;
                }

                break;
            }
        }
    }

    /// <summary>
    /// 把帧里的一个动作状态归到内核的复唱组键。**必须按动作 id 查事实表**，不能拿帧里的 `RecastGroup` 直接比：
    /// 那是游戏的冷却组下标，而内核的组键是 <see cref="BardKernelActionTable.GroupKeyOf"/> 派生的（独占动作是
    /// `100 + 动作 id`，游戏侧报 -1/0），直接比会让所有独占组永远填不上，只表现为那些动作从来不合法。
    /// </summary>
    private static int? GroupKeyOf(in ActionStateSnapshot action)
    {
        if (action.CanonicalId == 0)
            return null;
        return BardKernelActionTable.Find((int)action.CanonicalId) is { } spec
            ? BardKernelActionTable.GroupKeyOf(spec)
            : null;
    }

    /// <summary>
    /// 在途动作：从执行历史里取还没定论的那些，按 `AttemptId` 折叠成一条。历史是追加式的（同一个 attempt
    /// 后面还会追加 `Confirmed`/`Rejected`，先前那条 `Submitted` 并不消失），所以有终态的就不算在途。
    /// 没有 id 的条目归不了，只能逐条看待——宁可多条也不许把两条不同的提交合并成一条。
    /// </summary>
    private void ProjectInFlight(ICombatFrame frame, ref PlannerState state)
    {
        var history = frame.ExecutionHistory;
        var entries = history.Entries.Span;
        if (entries.IsEmpty)
            return;

        // `CutoffMs > 0` = 历史被截断过：「没有在途」不等于「真的没有」，这个缺口由 `ProjectionGaps` 记。
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (entry.State != ExecutionHistoryState.Submitted)
                continue;

            // 同一个 attempt 的后续条目会覆盖前面的：后出现的更接近终态。
            var settled = false;
            for (var later = index + 1; later < entries.Length; later++)
            {
                var next = entries[later];
                if (next.AttemptId != entry.AttemptId)
                    continue;
                if (next.State is ExecutionHistoryState.Confirmed
                    or ExecutionHistoryState.Rejected
                    or ExecutionHistoryState.Cancelled
                    or ExecutionHistoryState.TimedOut)
                {
                    settled = true;
                    break;
                }
            }

            if (settled)
                continue;

            if (state.InFlightCount >= PlanCapacity.InFlight)
            {
                _droppedInFlight++;
                break;
            }

            state.InFlight[state.InFlightCount++] = new PlanInFlightEntry
            {
                Action = PlanAction.Wait(entry.EffectiveAtMs),
                AttemptId = entry.AttemptId.Sequence,
                SubmittedAtMs = entry.OccurredAtMs,
                EffectiveAtMs = entry.EffectiveAtMs,
                // 在途项上恒未知：有确认记录 ⇒ 已结算 ⇒ 不在这张表里。
                ObservedConfirmedAtMs = PlannerClock.UnknownMs,
                State = PlanInFlightState.Submitted
            };
        }
    }

    /// <summary>
    /// 把这一帧的「没读到」记成缺口。只记**会因为缺它而改变决策**的那几项：把可空字段都记一遍会让清单
    /// 永远非空、于是没人再看它，而一份总是报警的清单与没有清单等价。
    /// </summary>
    private void ProjectGaps(ICombatFrame frame)
    {
        var window = frame.ExecutionWindow;
        if (window.GcdRemainingMs is null)
            _gaps.Add(BardProjectionMatrix.GcdRemainingMs);
        if (window.AnimationLockRemainingMs is null)
            _gaps.Add(BardProjectionMatrix.AnimationLockRemainingMs);

        // 执行历史被截断：表里"没有在途"不等于"真的没有"。
        if (frame.ExecutionHistory.CutoffMs > 0)
            _gaps.Add(BardProjectionMatrix.HistoryCutoffMs);

        // 事件源丢过事件：与上一项同理，但成因不同（宿主丢批 vs 本地剪枝），分开记。
        if (frame.Events.Loss.Kind != EventLossKind.Complete)
            _gaps.Add(BardProjectionMatrix.HistoryCutoffMs + ":event-loss");

        // 帧头没有会话号 ⇒ 无法证明"同一个 ObjectId 是同一场里的那个"。
        if (frame.Header.RuntimeSessionId == 0)
            _gaps.Add(BardProjectionMatrix.SessionEpoch);
    }

    private void ProjectTargets(ICombatFrame frame, ref PlannerState state, in BardState facts)
    {
        // 属性/字段不能直接按 `in` 传给方法（CS8156），先落地成局部变量；`BardTarget` 本身很小。
        var current = facts.CurrentTarget;
        var focusA = facts.FocusTargetA;
        var focusB = facts.FocusTargetB;

        _targets.BeginFrame();

        // 先投当前目标与两个焦点，再按最大血量补满：前三个位置有语义（0 = 当前目标、1/2 = 时间轴声明的焦点），
        // 3 起是「这一帧能看到的其他敌对单位」。不能简单按血量排序取前 8——那会把当前目标挤到随机位置。
        AddTarget(frame, ref state, in current, facts.NowMs);
        AddTarget(frame, ref state, in focusA, facts.NowMs);
        AddTarget(frame, ref state, in focusB, facts.NowMs);

        // 有空位时，用帧上其余敌对单位按**最大血量降序**补满。
        if (state.EnemyCount < PlanCapacity.Enemies)
            AddRemainingTargets(frame, ref state, facts.NowMs);

        _targets.EndFrame();
    }

    /// <summary>
    /// 把帧上其余**被目标准入放行**的敌对实体按最大血量降序补进空闲槽位。排序键是
    /// `(MaxHp 降序, ObjectId 升序)`——第二个键不能省：`frame.Entities` 的顺序不保证跨帧稳定，
    /// 只按血量排会让同血量的两个单位在两帧之间交换槽位，而特征行按位置取值。
    /// 过滤走宿主法则（`TargetSelection.Admit`）、排序是职业策略：两边各写一份会出现「包想打、宿主每帧拒」。
    /// </summary>
    private void AddRemainingTargets(ICombatFrame frame, ref PlannerState state, long nowMs)
    {
        var free = PlanCapacity.Enemies - state.EnemyCount;
        if (free <= 0)
            return;

        var entities = frame.Entities.Span;

        // 候选下标放栈上：一屏敌对单位最多几十个，固定 64 足够，溢出部分本来也会被 8 槽截掉。
        var capacity = Math.Min(entities.Length, MaxRemainingCandidates);
        Span<int> candidates = stackalloc int[capacity];
        var count = 0;
        for (var index = 0; index < entities.Length && count < capacity; index++)
        {
            var entity = entities[index];
            if (TargetSelection.Admit(frame, entity.ObjectId) != TargetAdmission.Admitted)
                continue;
            if (AlreadyProjected(ref state, entity.ObjectId))
                continue;
            candidates[count++] = index;
        }

        if (count == 0)
            return;

        // 插入排序（候选很少，且**必须稳定**：同血量同 ObjectId 只可能来自重复条目）。
        for (var index = 1; index < count; index++)
        {
            var pending = candidates[index];
            var probe = index - 1;
            while (probe >= 0 && RanksBefore(in entities[candidates[probe]], in entities[pending]))
            {
                candidates[probe + 1] = candidates[probe];
                probe--;
            }

            candidates[probe + 1] = pending;
        }

        for (var index = 0; index < count && state.EnemyCount < PlanCapacity.Enemies; index++)
            ProjectEntityAsEnemy(frame, ref state, in entities[candidates[index]], nowMs);
    }

    /// <summary>参与"按最大血量补槽"的候选上限。超出的不参与排序，直接当作被截掉。</summary>
    private const int MaxRemainingCandidates = 64;

    /// <summary>这个 ObjectId 是否已经占了槽位（当前目标 / 焦点 / 本帧已补的）。</summary>
    private static bool AlreadyProjected(ref PlannerState state, ulong objectId)
    {
        for (var index = 0; index < state.EnemyCount; index++)
        {
            if (state.Enemies[index].Identity.ObjectId == objectId)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 把一个非当前目标、非焦点的实体作为敌人投进槽位。与 <see cref="AddTarget"/> 的差别：没有 `BardTarget`
    /// 那一层（拿不到寿命与 DoT 黑名单，寿命按未知 -1 写），HP 取自实体的绝对值再换算成百分比
    /// （`PlanEnemySlot.Hp/MaxHp` 的口径是 0..100 的相对量）。
    /// </summary>
    private void ProjectEntityAsEnemy(
        ICombatFrame frame, ref PlannerState state, in EntitySnapshot entity, long nowMs)
    {
        BardPlanningKernel.AddTarget(ref state, _targets.Observe(entity.ObjectId));

        var slot = state.Enemies[state.EnemyCount - 1];
        slot.IsTargetable = entity.IsTargetable == true;

        if (FrameQuery.HpPercent(entity) is { } percent)
        {
            slot.Hp = (uint)Math.Clamp(percent, 0, 100);
            slot.MaxHp = 100;
            slot.HasKnownHp = true;
        }
        else
        {
            slot.Hp = 0;
            slot.MaxHp = 0;
            slot.HasKnownHp = false;
        }

        slot.DistanceMilliYalms = FrameQuery.HitboxDistanceYalms(frame.Player, entity) is { } distance
            ? (int)Math.Round(distance * 1000f, MidpointRounding.AwayFromZero)
            : -1;
        slot.HitboxRadiusMilliYalms = entity.HitboxRadiusYalms is { } radius
            ? (int)Math.Round(radius * 1000f, MidpointRounding.AwayFromZero)
            : -1;

        // 以这个实体为 AoE 中心的覆盖数（见 `GreedyCoverage`）。
        slot.AoeCoverage = (byte)Math.Min(GreedyCoverage(frame, in entity), byte.MaxValue);

        // 没有时间轴身份 ⇒ 剩余寿命按未知写 -1，不按「无穷」：后者会让估值给马上要消失的临时小怪铺满一条 45 秒 DoT。
        slot.EstimatedRemainingLifeMs = PlanEnemySlot.UnknownRemainingLifeMs;

        ProjectEnemyStatuses(frame, ref state, ref slot, entity.ObjectId, nowMs, default);

        state.Enemies[state.EnemyCount - 1] = slot;
    }

    /// <summary>按 ObjectId 从实体表取坐标再算覆盖数；取不到返回 0（= 没算过）。</summary>
    private byte TryCoverageAt(ICombatFrame frame, ulong objectId)
    {
        foreach (var entity in frame.Entities.Span)
        {
            if (entity.ObjectId == objectId)
                return (byte)Math.Min(GreedyCoverage(frame, in entity), byte.MaxValue);
        }

        return 0;
    }

    /// <summary>
    /// 贪心 AoE 覆盖数：以 <paramref name="center"/> 为圆心、半径 <see cref="_aoeCoverageRadiusYalms"/>，
    /// 数一发群体技能能打到几个敌对单位（含中心自己）。判定复用 `FrameQuery.CountHostileHits` 与 `AoeCircle`：
    /// 那里已经把「可攻击 + 敌对 + 存活 + hitbox 相交」写在一处，两处不能对「算不算命中」给出不同答案。
    /// 形状口径是圆形 5 雅尔姆（影噬箭 16494 / 百首龙牙箭 25783 都是「目标周围」的圆形 AoE），不做逐动作
    /// 精确形状——那要读 `FacingRadians`，复杂度远大于收益。
    /// 读数只在特征行里当一位用，不参与合法性判定。
    /// </summary>
    private int GreedyCoverage(ICombatFrame frame, in EntitySnapshot center)
    {
        if (center.PositionYalms is not { } origin)
            return 0;

        return FrameQuery.CountHostileHits(frame, new AoeCircle(origin, _aoeCoverageRadiusYalms));
    }

    // 覆盖圆半径：生产恒为默认值 5；评测的单目标视图把它设为 0（见 BardPolicyOptions.AoeCoverageRadiusYalms）。
    private readonly float _aoeCoverageRadiusYalms = DefaultAoeCoverageRadiusYalms;

    /// <summary>构造投影器；半径省略 = 生产口径（<see cref="DefaultAoeCoverageRadiusYalms"/>）。</summary>
    public BardStateProjector(float aoeCoverageRadiusYalms = DefaultAoeCoverageRadiusYalms)
    {
        _aoeCoverageRadiusYalms = aoeCoverageRadiusYalms;
    }

    /// <summary>群体技能的覆盖半径（雅尔姆）；诗人 AoE 的公共口径，见 <see cref="GreedyCoverage"/>。</summary>
    public const float DefaultAoeCoverageRadiusYalms = 5f;

    /// <summary>血量大的排前面；同血量按 ObjectId 升序（见 <see cref="AddRemainingTargets"/> 的注释）。</summary>
    private static bool RanksBefore(in EntitySnapshot first, in EntitySnapshot second)
    {
        var firstHp = first.MaxHp ?? 0u;
        var secondHp = second.MaxHp ?? 0u;
        if (firstHp != secondHp)
            return firstHp > secondHp;
        return first.ObjectId < second.ObjectId;
    }

    private void AddTarget(ICombatFrame frame, ref PlannerState state, in BardTarget target, long nowMs)
    {
        if (!target.IsValid)
            return;

        // 当前目标与焦点目标可以是同一个；同一个 ObjectId 只占一个槽位。
        for (var index = 0; index < state.EnemyCount; index++)
        {
            if (state.Enemies[index].Identity.ObjectId == target.ObjectId)
                return;
        }

        if (state.EnemyCount >= PlanCapacity.Enemies)
        {
            DroppedTargets++;
            return;
        }

        // `AddTarget` 会填「观测到的满血」默认值，下面随即用真实观测覆盖；复用它是为了把身份发号、
        // 容量检查与 Stamp 留在**一处**。
        BardPlanningKernel.AddTarget(ref state, _targets.Observe(target.ObjectId));

        var slot = state.Enemies[state.EnemyCount - 1];
        slot.IsTargetable = target.IsTargetable;

        if (target.HpPercent is { } percent)
        {
            // 与自身 HP 同一口径：0..100 的相对量。不能当真实 HP 去算伤害——那是伤害模型的活。
            slot.Hp = (uint)Math.Clamp(percent, 0, 100);
            slot.MaxHp = 100;
            slot.HasKnownHp = true;
        }
        else
        {
            // 读不到血量：留未知，不留 `AddTarget` 的「满血」默认值（那会让「读不到」看起来像「满血」）。
            slot.Hp = 0;
            slot.MaxHp = 0;
            slot.HasKnownHp = false;
        }

        // 距离未知时显式写 -1，不留给结构体默认值 0：0 不是「未知」而是「贴着玩家」这个肯定性事实。
        // `IsLegal` 今天对 0 与 -1 行为相同，但状态里记着的事实会是错的。
        slot.DistanceMilliYalms = target.DistanceYalms is { } distance
            ? (int)Math.Round(distance * 1000f, MidpointRounding.AwayFromZero)
            : -1;

        // 碰撞箱半径观测层没有 ⇒ 显式 -1（填 0 等于声明这个目标没有碰撞箱）。
        slot.HitboxRadiusMilliYalms = -1;

        // 以这个目标为 AoE 中心的覆盖数；`BardTarget` 不带坐标，所以按 ObjectId 从实体表再取一次，
        // 取不到留 0 = 没算过。
        slot.AoeCoverage = TryCoverageAt(frame, target.ObjectId);

        // 剩余寿命：不填就等于把「还能活 3 秒」当成「活到无穷」，估值会给它铺满一条按 45 秒计价的 DoT。
        slot.EstimatedRemainingLifeMs = target.EstimatedRemainingLifeMs is { } lifeMs
            ? (int)Math.Min(lifeMs, int.MaxValue)
            : -1;

        ProjectEnemyStatuses(frame, ref state, ref slot, target.ObjectId, nowMs, in target);

        state.Enemies[state.EnemyCount - 1] = slot;
    }

    /// <summary>
    /// 敌人身上挂着的状态（两条 DoT 与别的 debuff）逐条进这个槽位的状态表。一张都填不出来，
    /// `BardMechanics` 的 `RefreshOnly` 前提在推演里恒为假，「刷 DoT」结构上不在候选域里，而决策仍然能交出
    /// 一份看起来完整的方案。
    /// 只收**玩家施加的**（`SourceObjectId == playerId`）：别人打的 DoT 不是诗人的资源；双诗人队里
    /// 「来源未知」最常见的成因正是另一个诗人的同 id DoT（1200/1201），收下它会以为自己的 DoT 还在而不刷新，
    /// 快照倍率与跳伤却都不是我的——那比「看不见」（有缺口可报）更糟。
    /// 到期读不到的状态不填：`IsActiveAt` 对未知到期本就返回 false，填进去只占槽位。
    /// </summary>
    private void ProjectEnemyStatuses(
        ICombatFrame frame,
        ref PlannerState state,
        ref PlanEnemySlot slot,
        ulong objectId,
        long nowMs,
        in BardTarget target)
    {
        var playerId = frame.Player.ObjectId;
        var count = 0;
        foreach (var status in frame.Statuses.Span)
        {
            if (status.TargetObjectId != objectId || status.StatusId == 0)
                continue;
            // 只收玩家自己施加的（可能有两个诗人同队）。来源未知时也收下的写法在单诗人队里只是保守，
            // 在双诗人队里是错的：另一个诗人的 DoT 与我的状态 id 相同，收下会让我以为不用刷新。
            if (status.SourceObjectId != playerId)
            {
                _foreignEnemyStatuses++;
                continue;
            }
            if (status.RemainingMs is not { } remaining)
                continue;
            if (count >= PlanCapacity.EnemyStatusesPerEnemy)
            {
                _droppedEnemyStatuses++;
                break;
            }

            slot.Statuses[count++] = new PlanStatusSlot
            {
                StatusId = status.StatusId,
                ExpiresAtMs = nowMs + Math.Max(0, remaining),
                Stacks = status.Stacks ?? 0,
                SourceObjectId = status.SourceObjectId ?? 0,
                CanDispel = status.CanDispel == true,
                Stamp = PlanFactStamp.Observed,
                // DoT 槽位必须带锁定快照。观测层每帧都给出两条快照倍率，所以「面板读不到」不成立；
                // 写成 `Unlocked` 的后果不是少一点精度，而是**搜索交不出方案**：`TryResolveTickWindow` 对未知倍率
                // 返回 false ⇒ 值函数一路 NaN ⇒ 每条含等待或推进的边都读不出分 ⇒ `HasPlan` 恒假。
                DotSnapshot = LockDotSnapshot(in state, status.StatusId, nowMs, in target)
            };
        }
    }

    /// <summary>
    /// 给一条敌人状态拍 DoT 快照：只认诗人那两条 DoT，其余状态保持 <see cref="PlanDotSnapshot.Unlocked"/>。
    /// 增伤倍率来自观测层（施加那一刻真值的拷贝）；暴击/直击发动率没有观测来源（`BardState` 只记猛者/
    /// 战斗之声/光明神三条，看不见 2216/2218），所以按**当帧状态**用 <see cref="BardRateModifiers.RatesAt"/>
    /// 算一份——那是「如果这一刻重新挂，世界会锁什么」。填 Unknown 会让 `DotSlotValueOver` 整条变 NaN，
    /// 于是每条带 DoT 的边都读不出分。这是近似：两条能改发动率的增益进不了 `BardState`，
    /// 但「当帧实算」是一个**可对账的数**，Unknown 是一个让整条规划链空转的洞。
    /// </summary>
    private static PlanDotSnapshot LockDotSnapshot(
        in PlannerState state, uint statusId, long nowMs, in BardTarget target)
    {
        if (statusId != BardStatusIds.CausticBite && statusId != BardStatusIds.Stormbite)
            return PlanDotSnapshot.Unlocked;

        var multiplier = statusId == BardStatusIds.CausticBite
            ? target.CausticSnapshotMultiplier
            : target.StormSnapshotMultiplier;

        // 倍率不是有限正数（NaN / 0 / 负数）⇒ 观测层这本就没读到，保持未锁定。
        if (!(multiplier > 0f) || float.IsInfinity(multiplier))
            return PlanDotSnapshot.Unlocked;

        BardRateModifiers.RatesAt(in state, nowMs, out var criticalRate, out var directRate);

        var snapshot = PlanDotSnapshot.Unlocked;
        snapshot.Lock(
            // 锁定时刻用**观测时刻**而不是施加时刻：搜索需要一个不晚于 `NowMs` 的已知时刻来给 tick 窗口定界。
            nowMs,
            (int)Math.Round(multiplier * 1_000f, MidpointRounding.AwayFromZero),
            ToMilli(criticalRate),
            ToMilli(BardRateModifiers.CriticalMultiplier),
            ToMilli(directRate),
            ToMilli(BardRateModifiers.DirectMultiplier),
            PlanFactStamp.Observed);
        return snapshot;
    }

    // 千分比：与 `BardMechanics.PlanStatusBonus` 的 `ToMilli` 同口径（四舍五入，1.15 截断会掉到 1149）。
    private static int ToMilli(float value) =>
        (int)MathF.Round(value * 1_000f, MidpointRounding.AwayFromZero);

    private static void SetGauge(ref PlannerState state, PlanGaugeField field, int value) =>
        state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Applied);

    // 距最近一个**未来** `Allowed` 窗起点还有多少毫秒；没有就是 -1。区间半开 `[StartMs, EndMs)`：
    // 起点那一刻已在窗里（由 `declaredBurst` 判成 0），所以只找 `StartMs > nowMs` 的窗；`Forbidden`
    // 不是爆发窗起点、不参与等待。internal：单测逐条钉住这两条口径，不值得为此跑整场模拟。
    internal static long NextAllowedBurstStartInMs(IReadOnlyList<TimelineBurstWindow> windows, long nowMs)
    {
        var best = -1L;
        for (var index = 0; index < windows.Count; index++)
        {
            var window = windows[index];
            if (window.Mode != TimelineBurstMode.Allowed)
                continue;
            if (window.StartMs <= nowMs)
                continue;

            var remaining = window.StartMs - nowMs;
            if (best < 0 || remaining < best)
                best = remaining;
        }

        return best;
    }
}
