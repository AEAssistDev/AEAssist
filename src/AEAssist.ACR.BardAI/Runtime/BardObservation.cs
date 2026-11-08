using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 把一帧翻译成策略要的事实。**只读帧、不保留帧引用**：回调返回后帧即失效，所以这里把需要的东西全部摊成
/// 值（<see cref="BardState"/> + 每个动作的 <see cref="BardActionView"/>）。同一帧会被两条 resolver 各问
/// 一次，按帧头时刻缓存，第二次直接复用——不是为了省扫描，而是避免"同一时刻两次求值看到两份事实"。
/// </summary>
public sealed class BardObservation
{
    /// <summary>
    /// 观察层 schema 版本。字段含义变更才加它；**加字段不改语义时不加**——消费者按版本判断
    /// "这一帧的事实是什么意思"，而不是按程序集版本猜。
    /// </summary>
    public const int ObservationSchemaVersion = 1;

    /// <summary>
    /// 队友支援窗口的周期（毫秒）。**包看不到世界**，这里按 `ElapsedMs` 自己重算相位，数字与
    /// `SimulatedPartySpec.Default` 重复一份；两边相等由 `BardPartyBuffFeatureTests` 逐位钉住。
    /// </summary>
    public const long PartyBuffCycleMs = 120_000;

    /// <summary>支援窗口在周期内的起点（毫秒）：每 120 秒的第 5 秒进窗口。</summary>
    public const long PartyBuffStartMs = 5_000;

    /// <summary>支援窗口的长度（毫秒）：`[5s, 25s)`。</summary>
    public const long PartyBuffDurationMs = 20_000;

    /// <summary>
    /// "距下一个窗口还有多久"特征的归一化尺度（毫秒）：离窗口 ≥30 秒记 0，窗口已开记 1，中间线性。
    /// </summary>
    public const long PartyBuffLookaheadMs = 30_000;

    // 每个动作的时变事实。数组在构造时开一次、之后按帧覆写：热路径零分配。
    private readonly BardActionView[] _views = new BardActionView[BardActions.Count];

    // 时间轴目标最多两个焦点；HP 观测表留四个槽，够“两个焦点 + 当前目标的短暂残留”。
    private readonly TargetHpSample[] _targetHpSamples = new TargetHpSample[4];
    private BardTimeline _timeline = BardTimeline.Empty;

    private long _firstSeenMs = long.MinValue;
    // 进战斗那一刻的帧时刻；没有 `CombatElapsedMs` 时用它算时间轴时基（t=0 = 战斗开始，不是倒计时开始）。
    private long _combatFirstSeenMs = long.MinValue;
    private long _cachedAtMs = long.MinValue;
    private bool _wasInCombat;
    private bool _wasInCountdown;
    private long? _lastCombatElapsedMs;
    private BardState _state;

    public BardState State => _state;

    /// <summary>
    /// 本帧的目标表来源。**必须在对 <see cref="Refresh"/> 之前设置**：观测层要用它绑定 live actor、
    /// 读 DoT 黑名单与时间轴 `despawnMs`。默认 <see cref="BardTimeline.Empty"/>，即只看当前目标。
    /// 它与 <see cref="BardPolicy.Timeline"/> 是同一个对象，由策略每帧投影进来。
    /// </summary>
    public BardTimeline Timeline
    {
        get => _timeline;
        set => _timeline = value ?? BardTimeline.Empty;
    }

    /// <summary>
    /// 本策略使用的估值口径：<see cref="BardPolicy"/> 构造时算出一份传进来。默认
    /// <see cref="BardValuation.Prior"/>——离线直接 `new BardObservation()` 时用这份先验。
    /// </summary>
    public BardValuation Valuation { get; set; } = BardValuation.Prior;

    /// <summary>本帧执行历史里仍处于 `Submitted` 的条数（在途）。只在 `Refresh` 后有效。</summary>
    public int PendingActions { get; private set; }

    /// <summary>
    /// 执行历史被截断（`CutoffMs &gt; 0`）时为真：<see cref="PendingActions"/> 只是**下界**，读不到全量时
    /// 不许把"0 条在途"当成事实。
    /// </summary>
    public bool PendingUnknown { get; private set; }

    /// <summary>
    /// 距上一次观测的帧时间间隔毫秒。0 = 第一帧或同一时刻重复求值。它不是墙钟——这是"这一帧比上一帧晚
    /// 多久"的唯一读数；帧停摆时它会变大。
    /// </summary>
    public long FreshnessMs { get; private set; }

    public ref readonly BardActionView View(BardAction action) => ref _views[(int)action];

    /// <summary>清掉首次观测时刻（换目标/重开一场时由 rotation 的 OnEnter 调）。</summary>
    public void Reset()
    {
        _firstSeenMs = long.MinValue;
        _combatFirstSeenMs = long.MinValue;
        _cachedAtMs = long.MinValue;
        _wasInCombat = false;
        _wasInCountdown = false;
        _lastCombatElapsedMs = null;
        _state = default;
        PendingActions = 0;
        PendingUnknown = false;
        FreshnessMs = 0;
        Array.Clear(_views);
        Array.Clear(_targetHpSamples);
    }

    /// <summary>
    /// 离线规划器在 `Fork()` 出来的世界上续跑时用：把首次观测时刻锚回去，让 `ElapsedMs` 等于<b>真实
    /// episode 的这个时刻</b>。同时把"已经在战斗中"置位，否则第一帧的 `inCombat` 边沿会再把时间归零一次。
    /// **生产路径不调**：真机只有一个世界，没有第二个起点。
    /// </summary>
    /// <param name="fightElapsedMs">续跑起点在真实 episode 里的战斗时刻。</param>
    /// <param name="nowMs">续跑第一帧的帧时刻。</param>
    public void ResumeAt(long fightElapsedMs, long nowMs)
    {
        if (fightElapsedMs < 0)
            throw new ArgumentOutOfRangeException(nameof(fightElapsedMs), fightElapsedMs, "Fight elapsed time cannot be negative.");
        _firstSeenMs = nowMs - fightElapsedMs;
        _combatFirstSeenMs = nowMs - fightElapsedMs;
        _cachedAtMs = long.MinValue;
        FreshnessMs = 0;
        _wasInCombat = true;
        _wasInCountdown = false;
        _lastCombatElapsedMs = null;
        Array.Clear(_targetHpSamples);
    }

    /// <summary>按帧重建事实；同一时刻重复调用是 no-op。</summary>
    public void Refresh(ICombatFrame frame)
    {
        var now = frame.Header.SampledAtMs;
        var previousFrameMs = _cachedAtMs;
        // 时间轴倒退 = 换了一场战斗（模拟器/训练器每场从 0 开始，`--ai-run` 还会连跑几场）。
        // 只重锚首次观测时刻：否则 `ElapsedMs` 会变成负数，时间特征整场贴在钳位边界上。
        if (now < _cachedAtMs)
        {
            _firstSeenMs = now;
            _combatFirstSeenMs = long.MinValue;
            _cachedAtMs = long.MinValue;
            // 新一场 episode 的边沿也要重来：否则上一场结束时留下的 `_wasInCombat` 会把
            // "这一场第一次进战斗"吞掉，`ElapsedMs` 又把开打前的时间算进去。
            _wasInCombat = false;
            _wasInCountdown = false;
            _lastCombatElapsedMs = null;
        }

        if (now == _cachedAtMs)
            return;
        FreshnessMs = previousFrameMs == long.MinValue || now < previousFrameMs ? 0 : now - previousFrameMs;
        _cachedAtMs = now;

        // 在途动作：**按 `AttemptId` 折叠终态**，再数还剩下谁。
        //
        // 历史是**追加式**的：同一次尝试先写一条 `Submitted`，后面确认/拒绝/超时时再追加一条终态，
        // 旧的那条 `Submitted` **不会**被删掉。于是"直接数 `Submitted` 条数"会把
        // 「提交 + 已确认」算成 1 个在途——永远减不下去。真机形态是 `PendingActions` 只涨不落，
        // 而依赖它的"还能不能再插一发"的判断跟着错，越打到后面越保守。
        //
        // 折叠规则：同一 `AttemptId` 只要出现过任何终态（`Confirmed`/`Rejected`/`TimedOut`/`Cancelled`），
        // 这次尝试就不在途；历史被截断时（`CutoffMs > 0`）保留未知，不假装数得清。
        //
        // **不用 `HashSet`**：这里每帧都跑，历史又有界（64 条），两层循环是零分配的，
        // 而两个 `HashSet` 每帧各分配一次会直接踩到每帧分配的发布门禁。
        var history = frame.ExecutionHistory;
        var entries = history.Entries.Span;
        var pending = 0;
        for (var index = 0; index < entries.Length; index++)
        {
            if (entries[index].State != ExecutionHistoryState.Submitted)
                continue;
            if (IsSettled(entries, index))
                continue;
            // 同一个 `AttemptId` 的多条 `Submitted` 只算一次。
            if (HasEarlierSubmitted(entries, index))
                continue;
            pending++;
        }

        PendingActions = pending;
        PendingUnknown = history.CutoffMs > 0;

        // `ElapsedMs` 是策略眼里的"这一把打了多久"，不是"rotation 被选中多久"。玩家通常在开打前
        // 就选中 ACR（甚至一直挂着），所以首次观测时刻不能直接当战斗起点：否则真机上开打时
        // `ElapsedMs` 已经是几分钟，第一层的"开场 20 秒"特征恒 0，整个起手相位都错位。
        // 三个能证明"新的一把开始"的边沿：倒计时开始、倒计时结束（归零）、进入战斗。
        var inCombat = frame.Encounter.InCombat ?? frame.Player.InCombat ?? false;
        var countdown = frame.Encounter.CountdownRemainingMs is >= 0;
        if (countdown && !_wasInCountdown)
            _firstSeenMs = now;
        if (!countdown && _wasInCountdown)
            _firstSeenMs = now;
        if (inCombat && !_wasInCombat)
        {
            _firstSeenMs = now;
            _combatFirstSeenMs = now;
        }
        _wasInCountdown = countdown;
        _wasInCombat = inCombat;
        // 第一帧就已经在战斗里（没有进战斗边沿）时，时间轴也从这里起算，而不是从 `long.MinValue`。
        if (inCombat && _combatFirstSeenMs == long.MinValue)
            _combatFirstSeenMs = now;
        // 有的环境给 `CombatElapsedMs`（真机）；它回退就是新一场。没有这个事实时上面的边沿才生效。
        if (frame.Encounter.CombatElapsedMs is { } combatElapsed)
        {
            if (_lastCombatElapsedMs is { } last && combatElapsed < last)
                _firstSeenMs = now;
            _lastCombatElapsedMs = combatElapsed;
        }
        if (_firstSeenMs == long.MinValue)
            _firstSeenMs = now;

        var player = frame.Player;
        var playerId = player.ObjectId;
        var targetId = frame.CurrentTarget.ObjectId ?? 0;

        // 队伍人数（含自己）：终局爆发的兜底血量阈值按人数缩放——同样"7 秒"，8 人队的 DPS 只要 2% 血、
        // 4 人队 6%、单人 15%（见 `BardFinalBurst.FallbackHpPercentFor`）。
        var partySize = 1 + frame.Party.Length;

        var gauge = frame.JobGauge?.Bard ?? default;
        var song = gauge.ActiveSong;
        var songRemaining = gauge.SongRemainingMs;
        var repertoire = (int)gauge.Repertoire;
        var soulVoice = (int)gauge.SoulVoice;
        var codaCount = FrameQuery.CodaCount(gauge);

        var caustic = targetId == 0 ? 0 : FrameQuery.OwnedStatusRemaining(frame, targetId, BardStatusIds.CausticBite) ?? 0;
        var storm = targetId == 0 ? 0 : FrameQuery.OwnedStatusRemaining(frame, targetId, BardStatusIds.Stormbite) ?? 0;
        var raging = FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.RagingStrikes) ?? 0;
        var voice = FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.BattleVoice) ?? 0;
        var finaleState = FrameQuery.Status(frame, playerId, BardStatusIds.RadiantFinale);
        var finale = finaleState?.RemainingMs ?? 0;
        var finaleStacks = finaleState?.Stacks ?? 0;
        var hawksEye = FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.HawksEye) is not null;
        var barrage = FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.Barrage) is not null;
        var blastReady = FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.BlastArrowReady) is not null;
        var resonantReady = FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.ResonantArrowReady) is not null;
        var encoreState = FrameQuery.Status(frame, playerId, BardStatusIds.RadiantEncoreReady);
        var encoreReady = encoreState is not null;
        var encoreStacks = encoreState?.Stacks ?? 0;
        // 爆发药：世界把状态 49 挂在玩家身上（`BardPotion` 的 `AppliedStatuses`）。读不到 = false，
        // 倍率就不乘那 1.10——这是"不猜"的唯一含义。
        var potionBuff = FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.Potion) is > 0;

        var window = frame.ExecutionWindow;
        var gcdRemaining = window.GcdRemainingMs ?? 0;
        var weaveCapacity = window.RemainingWeaveCapacity;

        var hostileCount = FrameQuery.CountNearTarget(frame, 6f);
        var threat = ComputeThreat(frame, out var partyMinHp);
        var playerHp = FrameQuery.HpPercent(player) ?? 100;
        // 队友支援窗口与策略的"这一把打了多久"用同一个时钟：世界把窗口锚在 `CombatElapsedMs`
        // （战斗开始），`ElapsedMs` 也在同样的三个边沿重锚，所以两边在真机/训练器上同相位。
        var elapsed = now - _firstSeenMs;
        // 时间轴时基：t=0 是战斗开始。真机给 `CombatElapsedMs` 就直接用它；模拟器/旧环境没有这条
        // 事实时用进战斗边沿重锚。它只被时间轴查询消费，`ElapsedMs` 仍服务起手/特征，两条时钟不混用。
        var timelineElapsed = frame.Encounter.CombatElapsedMs is { } timelineCombatElapsed
            ? Math.Max(0, timelineCombatElapsed)
            : inCombat && _combatFirstSeenMs != long.MinValue
                ? Math.Max(0, now - _combatFirstSeenMs)
                : 0;
        var partyBuff = PartyBuffPhase(elapsed);

        // 目标表：时间轴声明负责“有哪些、谁是焦点、什么时候消失”，帧负责“此刻的 object id/HP/DoT”。
        // 没有目标表时只建当前目标这一格；单目标逻辑读的仍是同一批字段。
        BuildTargetFacts(
            frame, targetId, timelineElapsed, caustic, storm,
            out var currentTarget, out var focusA, out var focusB, out var focusCount);

        _state = new BardState(
            now,
            elapsed,
            song,
            songRemaining,
            repertoire,
            soulVoice,
            codaCount,
            caustic,
            storm,
            raging,
            voice,
            finale,
            finaleStacks,
            hawksEye,
            barrage,
            blastReady,
            resonantReady,
            encoreReady,
            encoreStacks,
            hostileCount,
            threat,
            playerHp,
            partyMinHp,
            gcdRemaining,
            weaveCapacity,
            inCombat,
            partyBuff.Active,
            partyBuff.NextMs)
        {
            HasPotionBuff = potionBuff,
            IsDead = player.IsDead == true,
            TimelineElapsedMs = timelineElapsed,
            CurrentTarget = currentTarget,
            FocusTargetA = focusA,
            FocusTargetB = focusB,
            FocusTargetCount = focusCount,
            InFinalBurst = BardFinalBurst.ShouldEnter(in currentTarget, finalEncounter: null, partySize),
            PartySize = partySize,
        };

        var valuation = Valuation;
        for (var index = 0; index < _views.Length; index++)
            _views[index] = ReadAction(frame, (BardAction)index, in _state, in valuation);
    }

    // 目标表：按时间轴声明顺序绑定 live actor；两个焦点对称，顺序只用于稳定输出，不区分主/副。
    private void BuildTargetFacts(
        ICombatFrame frame,
        ulong currentTargetId,
        long timelineNow,
        long currentCausticMs,
        long currentStormMs,
        out BardTarget current,
        out BardTarget focusA,
        out BardTarget focusB,
        out int focusCount)
    {
        current = default;
        focusA = default;
        focusB = default;
        focusCount = 0;

        var specs = _timeline.Targets;
        var usedA = 0UL;
        var usedB = 0UL;
        for (var index = 0; index < specs.Count; index++)
        {
            var spec = specs[index];
            if (spec.Role != TimelineTargetRole.Focus || !TargetIsInWindow(spec, timelineNow))
                continue;
            if (!TryFindLiveEntity(frame, spec.DataId, usedA, usedB, out var entity))
                continue;

            var caustic = FrameQuery.OwnedStatusRemaining(frame, entity.ObjectId, BardStatusIds.CausticBite) ?? 0;
            var storm = FrameQuery.OwnedStatusRemaining(frame, entity.ObjectId, BardStatusIds.Stormbite) ?? 0;
            var target = CreateTarget(
                in entity, spec.Id, spec.Role, spec.SpawnMs, spec.DespawnMs, spec.Targetable,
                timelineNow, frame.Header.SampledAtMs, caustic, storm,
                FrameQuery.HitboxDistanceYalms(frame.Player, entity));

            if (focusCount == 0)
            {
                focusA = target;
                usedA = target.ObjectId;
            }
            else if (focusCount == 1)
            {
                focusB = target;
                usedB = target.ObjectId;
            }
            else
            {
                continue;
            }

            focusCount++;
        }

        if (currentTargetId == 0)
            return;
        if (focusA.IsValid && focusA.ObjectId == currentTargetId)
        {
            current = focusA with { CausticRemainingMs = currentCausticMs, StormRemainingMs = currentStormMs };
            return;
        }

        if (focusB.IsValid && focusB.ObjectId == currentTargetId)
        {
            current = focusB with { CausticRemainingMs = currentCausticMs, StormRemainingMs = currentStormMs };
            return;
        }

        if (!TryGetEntity(frame, currentTargetId, out var currentEntity))
            return;
        current = CreateTarget(
            in currentEntity, null, TimelineTargetRole.Aoe, 0, null, [],
            timelineNow, frame.Header.SampledAtMs, currentCausticMs, currentStormMs,
            FrameQuery.HitboxDistanceYalms(frame.Player, currentEntity));
    }

    private static bool TargetIsInWindow(TimelineTarget target, long nowMs) =>
        nowMs >= target.SpawnMs && (target.DespawnMs is not { } despawn || nowMs < despawn);

    // 同一个 `AttemptId` 在历史后面出现过任意终态 ⇒ 这次尝试已经结算完，不再算在途。
    // 追加式历史里旧的那条 `Submitted` 不会被删，所以只能这样往前看。
    // 这条判据与 `BardStateProjector.ProjectInFlight` 的折叠必须同口径：两边数的是同一件事。
    private static bool IsSettled(ReadOnlySpan<ExecutionHistoryEntry> entries, int index)
    {
        var id = entries[index].AttemptId;
        for (var other = index + 1; other < entries.Length; other++)
        {
            if (entries[other].AttemptId != id)
                continue;
            if (entries[other].State != ExecutionHistoryState.Submitted)
                return true;
        }

        return false;
    }

    // 同一个 `AttemptId` 前面还有一条 `Submitted` ⇒ 这条是重复追加，不能重复计数。
    private static bool HasEarlierSubmitted(ReadOnlySpan<ExecutionHistoryEntry> entries, int index)
    {
        var id = entries[index].AttemptId;
        for (var other = 0; other < index; other++)
        {
            if (entries[other].AttemptId == id && entries[other].State == ExecutionHistoryState.Submitted)
                return true;
        }

        return false;
    }

    // 绑定规则与模拟世界同一条：同 DataId、活着、未被另一个时间轴目标占用；同 DataId 多个时按实体顺序。
    private static bool TryFindLiveEntity(
        ICombatFrame frame,
        uint dataId,
        ulong usedA,
        ulong usedB,
        out EntitySnapshot entity)
    {
        foreach (var candidate in frame.Entities.Span)
        {
            if (candidate.DataId != dataId
                || candidate.Category != CombatEntityCategory.Hostile
                || candidate.IsDead == true
                || candidate.ObjectId == usedA
                || candidate.ObjectId == usedB)
                continue;
            entity = candidate;
            return true;
        }

        entity = default;
        return false;
    }

    private static bool TryGetEntity(ICombatFrame frame, ulong objectId, out EntitySnapshot entity)
    {
        foreach (var candidate in frame.Entities.Span)
        {
            if (candidate.ObjectId != objectId)
                continue;
            entity = candidate;
            return true;
        }

        entity = default;
        return false;
    }

    private BardTarget CreateTarget(
        in EntitySnapshot entity,
        string? id,
        TimelineTargetRole role,
        long spawnMs,
        long? despawnMs,
        IReadOnlyList<TimelineInterval> intervals,
        long nowMs,
        long frameNowMs,
        long causticMs,
        long stormMs,
        float? distanceYalms)
    {
        var hpPercent = FrameQuery.HpPercent(entity);
        var estimate = EstimateTargetLife(
            entity.ObjectId, entity.CurrentHp, entity.MaxHp, despawnMs, nowMs, frameNowMs);
        var targetable = TargetIsTargetable(entity, intervals, nowMs);
        return new BardTarget(
            id,
            entity.ObjectId,
            entity.DataId,
            role,
            spawnMs,
            despawnMs,
            hpPercent,
            true,
            targetable,
            _timeline.IsDotBlacklisted(entity.DataId),
            estimate.RemainingMs,
            TargetableRemainingMs(entity, intervals, despawnMs, nowMs),
            causticMs,
            stormMs,
            1f,
            1f)
        {
            DistanceYalms = distanceYalms,
        };
    }

    private static bool TargetIsTargetable(
        in EntitySnapshot entity,
        IReadOnlyList<TimelineInterval> intervals,
        long nowMs)
    {
        if (entity.IsTargetable != true)
            return false;
        if (intervals.Count == 0)
            return true;
        for (var index = 0; index < intervals.Count; index++)
        {
            var interval = intervals[index];
            if (nowMs >= interval.StartMs && nowMs < interval.EndMs)
                return true;
        }

        return false;
    }

    private static long? TargetableRemainingMs(
        in EntitySnapshot entity,
        IReadOnlyList<TimelineInterval> intervals,
        long? despawnMs,
        long nowMs)
    {
        var despawnRemaining = despawnMs is { } despawn ? Math.Max(0L, despawn - nowMs) : (long?)null;
        if (entity.IsTargetable != true)
            return 0;
        if (intervals.Count == 0)
            return despawnRemaining;

        for (var index = 0; index < intervals.Count; index++)
        {
            var interval = intervals[index];
            if (nowMs < interval.StartMs || nowMs >= interval.EndMs)
                continue;
            var remaining = interval.EndMs - nowMs;
            return despawnRemaining is { } untilDespawn
                ? Math.Min(remaining, untilDespawn)
                : remaining;
        }

        return 0;
    }

    // HP 观测：每个 object id 一条 1 秒采样的环形窗口（最近 10 秒）。**不是第二份世界状态**，
    // 只服务寿命外推。时间倒退（新一场）或回血时清空，避免上一场/上一段血线污染。
    private TargetLifeEstimate EstimateTargetLife(
        ulong objectId,
        uint? currentHp,
        uint? maxHp,
        long? despawnMs,
        long timelineNowMs,
        long frameNowMs)
    {
        var sample = GetHpSample(objectId);
        if (frameNowMs < sample.LastAtMs
            || (sample.LastHp is { } last && currentHp is { } hp && hp > last))
        {
            sample.Clear(objectId);
        }

        if (currentHp is { } sampledHp)
            sample.Add(frameNowMs, sampledHp);

        // 时间轴的 `despawnMs` 用战斗时基；HP 损失速率用帧的单调时基。两者在真机上同相，
        // 在“CombatElapsedMs 不随帧推进”的离线环境里也不会把观测窗口算成 0。
        sample.TryEarliest(frameNowMs - HpObservationWindowMs, out var earlierAt, out var earlierHp);
        var windowMs = sample.Count > 0 ? sample.LastAtMs - earlierAt : 0;

        // 近期速率（4 秒）：爆发期掉血比平稳期快，10 秒平均会把"还有 40 秒"算得过于乐观。
        // 两条都交给估计器，**它取更早的那个**——预测只许更保守。
        sample.TryEarliest(frameNowMs - TargetLifeEstimator.RecentHealthWindowMs, out var recentAt, out var recentHp);
        var recentWindowMs = sample.Count > 0 ? sample.LastAtMs - recentAt : 0;

        return TargetLifeEstimator.Estimate(
            timelineNowMs, despawnMs, currentHp, maxHp, earlierHp, windowMs, recentHp, recentWindowMs);
    }

    private TargetHpSample GetHpSample(ulong objectId)
    {
        for (var index = 0; index < _targetHpSamples.Length; index++)
        {
            if (_targetHpSamples[index] is { } existing && existing.ObjectId == objectId)
                return existing;
        }

        for (var index = 0; index < _targetHpSamples.Length; index++)
        {
            if (_targetHpSamples[index] is not null)
                continue;
            var created = new TargetHpSample(objectId);
            _targetHpSamples[index] = created;
            return created;
        }

        var replaced = new TargetHpSample(objectId);
        _targetHpSamples[0] = replaced;
        return replaced;
    }

    // HP 观测窗口：只保留最近 10 秒。窗口越长越平滑，但停手/免疫后的旧血线不能再拖住估计。
    private const long HpObservationWindowMs = 10_000;

    private sealed class TargetHpSample
    {
        private const int Capacity = 12;
        private const long SampleIntervalMs = 1_000;
        private readonly long[] _times = new long[Capacity];
        private readonly uint[] _hps = new uint[Capacity];
        private int _next;

        public TargetHpSample(ulong objectId) => ObjectId = objectId;

        public ulong ObjectId { get; private set; }

        public int Count { get; private set; }

        public long LastAtMs { get; private set; } = long.MinValue;

        public uint? LastHp { get; private set; }

        public void Clear(ulong objectId)
        {
            ObjectId = objectId;
            Count = 0;
            _next = 0;
            LastAtMs = long.MinValue;
            LastHp = null;
        }

        public void Add(long atMs, uint hp)
        {
            if (Count == 0 || atMs - LastAtMs >= SampleIntervalMs)
            {
                _times[_next] = atMs;
                _hps[_next] = hp;
                _next = (_next + 1) % Capacity;
                if (Count < Capacity)
                    Count++;
            }

            LastAtMs = atMs;
            LastHp = hp;
        }

        // 从最旧的样本里找仍在窗口内的那个：环形数组按时间递增，窗口右端是最后一个写入点。
        public void TryEarliest(long minAtMs, out long atMs, out uint? hp)
        {
            atMs = 0;
            hp = null;
            var found = false;
            for (var index = 0; index < Count; index++)
            {
                var time = _times[index];
                if (time < minAtMs)
                    continue;
                if (found && time >= atMs)
                    continue;
                atMs = time;
                hp = _hps[index];
                found = true;
            }

            if (!found)
            {
                atMs = LastAtMs;
                hp = LastHp;
            }
        }
    }

    /// <summary>
    /// 把策略跨帧记下的两条 DoT 快照倍率投影进本帧事实，并**只重算三条 DoT 的期望威力**（它们是唯一读
    /// 这两个字段的动作）。
    /// 为什么由策略写：快照倍率是**跨帧事实**（要在 DoT 施加/刷新那一刻记下来），而观测层按帧重建、不持有
    /// 跨帧状态。**必须在两条 lane 读 `View(...)` 之前调用**（`BardPolicy.Refresh` 的顺序就是契约）。
    /// </summary>
    public void SetDotSnapshotMultipliers(float caustic, float storm)
    {
        if (_state.CausticSnapshotMultiplier == caustic && _state.StormSnapshotMultiplier == storm)
            return;
        _state = _state with
        {
            CausticSnapshotMultiplier = caustic,
            StormSnapshotMultiplier = storm,
            CurrentTarget = _state.CurrentTarget with
            {
                CausticSnapshotMultiplier = caustic,
                StormSnapshotMultiplier = storm,
            },
        };
        var valuation = Valuation;
        Reprice(BardAction.IronJaws, in valuation);
        Reprice(BardAction.CausticBite, in valuation);
        Reprice(BardAction.Stormbite, in valuation);
    }

    // 只用状态+估值重算一条动作的期望威力，其余字段（可用性/复唱/充能）原样保留。
    private void Reprice(BardAction action, in BardValuation valuation) =>
        _views[(int)action] = _views[(int)action] with
        {
            Potency = ExpectedPotency(action, in _state, in valuation),
        };

    /// <summary>
    /// 队友支援窗口的相位。**包看不到世界**，所以周期/起止按本类的常量重算一份，由测试钉住与世界相等。
    /// `NextMs` 的语义是**"还有多久进窗口"**，不是"窗口还剩多久"：窗口内它恒为 0——策略要知道的是"现在
    /// 就在 15 % 里"以及"离下一次还有多远"。
    /// </summary>
    private static (bool Active, long NextMs) PartyBuffPhase(long elapsedMs)
    {
        // 负数也归一化到 [0, 周期)：世界从 0 开始，但 `ResumeAt` 与时间倒退的处理不该依赖这个前提。
        var phase = ((elapsedMs % PartyBuffCycleMs) + PartyBuffCycleMs) % PartyBuffCycleMs;
        var active = phase >= PartyBuffStartMs && phase < PartyBuffStartMs + PartyBuffDurationMs;
        // 窗口内记 0；`phase < Start` → `Start - phase`；`phase >= Start + Duration` → `Start - phase + Cycle`。
        var next = active ? 0 : (PartyBuffStartMs - phase + PartyBuffCycleMs) % PartyBuffCycleMs;
        return (active, next);
    }

    private static BardActionView ReadAction(
        ICombatFrame frame, BardAction action, in BardState state, in BardValuation valuation)
    {
        ref readonly var def = ref BardActions.Of(action);
        var actionState = FrameQuery.Action(frame, def.Key);
        var ready = actionState is
        {
            Availability: Availability.Available,
            IsUnlocked: true,
            IsUsable: true,
            ResolvedId: not null
        };
        var cooldown = actionState?.CooldownRemainingMs ?? long.MaxValue;
        // GCD 的复唱是共享组，动作条目上的剩余不一定可信；两个里取更保守的那个。
        if ((def.Tags & BardActionTag.Gcd) != 0 && state.GcdRemainingMs > cooldown)
            cooldown = state.GcdRemainingMs;
        var charges = actionState?.CurrentCharges ?? 0;
        var maxCharges = actionState?.MaximumCharges ?? def.MaxCharges;
        return new BardActionView(
            ready, ExpectedPotency(action, in state, in valuation), cooldown, charges, maxCharges,
            actionState?.RangeYalms);
    }

    // 期望威力：把 proc / DoT 剩余 / 资源折算成"这一发现在打出去值多少"。数字只用于排序，不追求与真实
    // 伤害公式逐位一致——真正的高低由训练后的权重决定。
    //
    // **这张表是唯一的战术判据**（`BardCandidateGate.AllowedByKnowledge` 只剩"能不能用 +
    // 玩家禁没禁"）。所以下面每一条都带着一句"这条动作靠什么价挡住"：没有 mask 门，退化循环
    // （伶牙俐齿连发、歌来回切、单目标 AoE）只能靠这里的估值挡住。**8 个估值常数来自
    // <see cref="BardValuation"/>**。
    //
    // **三条 DoT 动作按倍率快照口径定价**（见 `BardDotValuation`）：刷新即重拍，值不值只看当前倍率与身上
    // 那份快照倍率之比。
    private static float ExpectedPotency(
        BardAction action, in BardState state, in BardValuation valuation) => action switch
    {
        BardAction.BurstShot => 220f,
        BardAction.RefulgentArrow => state.HasBarrage ? 840f : 280f,
        BardAction.CausticBite => SnapshotCausticBitePotency(in state),
        BardAction.Stormbite => SnapshotStormbitePotency(in state),
        // 伶牙俐齿：本体 100 + 两条 DoT 各自的刷新增量（见 `BardDotValuation`）。两条都还有 30 秒、
        // 倍率恒 1 时增量为 0，它只剩 100 基础威力，自然排到补 DoT 之后；倍率比超过阈值时刷新才值钱。
        BardAction.IronJaws => SnapshotIronJawsPotency(in state),
        // 绝峰箭：**低灵魂之声是便宜，不是禁止**。原来的 mask 要求灵魂之声 ≥80 才进候选；v2 起按线性
        // 威力档（先验：20 灵魂之声 = 140、每点 +7、100 灵魂之声 = 700）定价，floor 保底——
        // 一张 140 的 GCD 打出去不会亏过空转，但会被 220 的填充压住，于是"攒满再放"由权重学。
        BardAction.ApexArrow => Math.Clamp(
            valuation.ApexFloor + (valuation.ApexSlope * (state.SoulVoice - 20)), valuation.ApexFloor, valuation.ApexCap),
        BardAction.BlastArrow => 700f,
        BardAction.ResonantArrow => 640f,
        BardAction.RadiantEncore => state.EncoreStacks >= 3 ? 1_100f : state.EncoreStacks == 2 ? 800f : 700f,
        // AoE：按**实际命中数**折算（单目标时 140 的 Ladonsbite 打不过 220 的填充、影噬箭 200 也打不过
        // 有 proc 的 840）。开关式的 `HostileCount >= 3` mask 门在这两个边界上判错，故按命中数折算。
        BardAction.Ladonsbite => 140f * Math.Max(1, state.HostileCount),
        BardAction.Shadowbite => (state.HasBarrage ? 300f : 200f) * Math.Max(1, state.HostileCount),
        // 四个爆发开关："有复唱就交"的估值（取代时间轴上“会被吞掉 ≥50% 就不交”的 mask 判据）：
        // buff 已经在身上时只值保住它的一点点，复唱转好时值一大笔——
        // 于是"什么时候交"由第一层相位（时间轴特征只喂第一层）与动作分共同决定，而不是被 mask 挡掉。
        // **`BurstSwitchScale` 只乘开关价**：120/80/100 那几档"窗内保底"不乘，否则爆发窗里反而怂。
        BardAction.RagingStrikes => state.RagingRemainingMs > 0 ? 120f : 750f * valuation.BurstSwitchScale,
        BardAction.BattleVoice => state.BattleVoiceRemainingMs > 0 ? 80f : 400f * valuation.BurstSwitchScale,
        // 光明神：按尾声种类数定价（1/2/3 种 = 250/500/750）。
        // 尾声 0 时它为 0，争不过任何别的 oGCD——"能不能开"由 `PreconditionsMet` 管（真机前提之一）。
        BardAction.RadiantFinale => 250f * Math.Max(1, state.CodaCount) * valuation.BurstSwitchScale,
        BardAction.Barrage => state.HasBarrage ? 100f : 560f * valuation.BurstSwitchScale,
        BardAction.EmpyrealArrow => 260f,
        BardAction.HeartbreakShot => 180f,
        // 死亡箭雨同样按命中数折算：单目标 100，打不过同组的失血箭（130）与碎心箭（180）。
        BardAction.RainOfDeath => 100f * Math.Max(1, state.HostileCount),
        BardAction.Sidewinder => 400f,
        // 完美音调：按诗心层数给的收益（1 层 100 / 2 层 220 / 3 层 360）。原来的 mask 门
        // （`Repertoire >= 3`）换成了这个——1 层也能打，只是分数低，3 层才压得过同插槽的别的 oGCD。
        BardAction.PitchPerfect => state.Repertoire >= 3 ? 360f : state.Repertoire == 2 ? 220f : 100f,
        // 歌：**换歌的收益 = 新歌价值 − 当前歌剩余时间的价值**（拍掉剩余的那部分是机会成本）。
        // 这就是挡住"歌来回切"的东西：当前歌还剩 30 秒时，
        // 新歌的 480/460 被扣掉 500×30/45 ≈ 333，分数掉到与普通填充同一档，权重不会去切。
        // 同歌保持 60：重唱同一首只是续上 45 秒，不值一个新歌的价值。
        BardAction.WanderersMinuet => SongValue(state, BardSong.WanderersMinuet, 500f, in valuation),
        BardAction.MagesBallad => SongValue(state, BardSong.MagesBallad, 480f, in valuation),
        BardAction.ArmysPaeon => SongValue(state, BardSong.ArmysPaeon, 460f, in valuation),
        // 防御动作在 dummy 上价值为 0：只有第一层判定"现在该防御"时，它们的 bias/特征才会把它们顶上来。
        _ => 0f,
    };

    // 当前歌的个人价值（与 `ExpectedPotency` 里三首歌的新歌价值同一张表）。
    private static float SongTableValue(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => 500f,
        BardSong.MagesBallad => 480f,
        BardSong.ArmysPaeon => 460f,
        _ => 0f,
    };

    // 换歌的估值：`max(0, 新歌价值 − 当前歌价值 × 剩余 / 歌时长)`。**同歌不按这个公式**：它只有"续一首
    // 已有的歌"的价值（`SameSongReprice`），不参与"拍掉剩余时长"的竞争。
    // 用 `max(0, …)` 而不是负数：负分会让"唱一首更便宜的歌"在空转时也永远排最后，而该由权重决定的是
    // "现在切值不值"，不是"切了要罚多少"。
    private static float SongValue(
        in BardState state, BardSong song, float value, in BardValuation valuation) =>
        state.Song == song
            ? valuation.SameSongReprice
            : Math.Max(0f, value - (SongTableValue(state.Song) * state.SongRemainingMs
                                    / (float)valuation.SongOpportunityDivisorMs));

    // 补一条不存在的 DoT 能拿到的全部剩余跳数价值（45 秒 / 3 秒一跳）。
    // `maxTicks` 是目标预计寿命能覆盖的跳数：快死目标不能按满 45 秒计价。
    private static float DotGain(long remainingMs, float potencyPerTick, int maxTicks) =>
        remainingMs > 0 ? 0f : Math.Clamp(maxTicks, 0, BardDotValuation.DotFullTicks) * potencyPerTick;

    // 当前目标预计还能吃到的 DoT 跳数；没有目标表/没有寿命证据时按满 15 跳。
    private static int TargetDotTicks(in BardState state) =>
        state.CurrentTarget.IsValid ? state.CurrentTarget.EstimatedDotTicks : BardDotValuation.DotFullTicks;

    // ── 三条 DoT 的刷新定价（快照口径）─────────────────────────────────────

    // 烈毒咬箭：不在 → 150 + 300 = 450（重新铺）；在 → 150 + 刷新增量。
    // 刷新增量只按烈毒咬箭自己那 20/跳算（狂风蚀箭不在里面），于是"补哪条 DoT"与"刷两条"是两笔分开的账。
    private static float SnapshotCausticBitePotency(in BardState state)
    {
        var maxTicks = TargetDotTicks(in state);
        if (state.CausticRemainingMs <= 0)
            return BardJobFacts.CausticBiteBasePotency
                   + DotGain(state.CausticRemainingMs, BardDotValuation.CausticTickPotency, maxTicks);
        return BardJobFacts.CausticBiteBasePotency + BardDotValuation.RefreshGainPotency(
            BardDotValuation.TicksLeft(state.CausticRemainingMs, maxTicks), 0,
            BardDamageModel.CurrentMultiplier(in state), state.CausticSnapshotMultiplier, 1f, maxTicks);
    }

    // 狂风蚀箭：不在 → 100 + 375 = 475（重新铺）；在 → 100 + 刷新增量（只按 25/跳算）。
    private static float SnapshotStormbitePotency(in BardState state)
    {
        var maxTicks = TargetDotTicks(in state);
        if (state.StormRemainingMs <= 0)
            return BardJobFacts.StormbiteBasePotency
                   + DotGain(state.StormRemainingMs, BardDotValuation.StormTickPotency, maxTicks);
        return BardJobFacts.StormbiteBasePotency + BardDotValuation.RefreshGainPotency(
            0, BardDotValuation.TicksLeft(state.StormRemainingMs, maxTicks),
            BardDamageModel.CurrentMultiplier(in state), 1f, state.StormSnapshotMultiplier, maxTicks);
    }

    // 伶牙俐齿：本体 100 + 两条 DoT 各自的刷新增量（不在的那条不计刷新收益）。
    private static float SnapshotIronJawsPotency(in BardState state)
    {
        var maxTicks = TargetDotTicks(in state);
        return BardDotValuation.RefreshEquivalentPotency(
            BardDotValuation.TicksLeft(state.CausticRemainingMs, maxTicks),
            BardDotValuation.TicksLeft(state.StormRemainingMs, maxTicks),
            BardDamageModel.CurrentMultiplier(in state),
            state.CausticSnapshotMultiplier,
            state.StormSnapshotMultiplier,
            maxTicks);
    }

    // 威胁强度：Boss 读条（读到 5 秒内）压过一切；队伍/自身低血是次一级信号。
    private static float ComputeThreat(ICombatFrame frame, out int partyMinHp)
    {
        var threat = 0f;
        foreach (var entity in frame.Entities.Span)
        {
            if (entity.IsHostile != true || entity.IsDead == true)
                continue;
            if (entity.IsCasting == true && entity.CastRemainingMs is >= 0 and <= 5_000)
            {
                threat = 1f;
                break;
            }
        }

        partyMinHp = 100;
        foreach (var member in frame.Party.Span)
        {
            if (member.IsDead == true)
                continue;
            if (FrameQuery.HpPercent(member) is { } percent && percent < partyMinHp)
                partyMinHp = percent;
        }

        var playerHp = FrameQuery.HpPercent(frame.Player) ?? 100;
        if (playerHp < 50)
            threat = Math.Max(threat, 0.7f);
        if (partyMinHp < 50)
            threat = Math.Max(threat, 0.4f);
        return threat;
    }
}

