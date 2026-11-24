using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 把一条 FFLogs 参考序列当成 rotation 回调面：按记录时刻重放，而不是让策略决策。
/// 参考序列是 cast-only 行、不含 `damage` 事件，top-20 的总威力只能靠把他们的施法序列放进同一个模拟世界重放得到。
/// 重放不追求逐发对齐，每个动作只有四种命运且全部显式计数：`submitted`（到点且就绪，提交）、
/// `delayed`（到点但没就绪，等；同一发只记一次）、`dropped`（落后记录时刻超过阈值还没打出去）、
/// `skipped`（`item` / `unknown` / `mapped=false`，没有可重放的语义）。
/// 两条 lane 各有一个只读光标：调度器只在窗口开放时调用对应 lane，整条序列共用一个光标会让 oGCD 队头与
/// GCD 复唱互相永久等待。确定性：没有时钟、没有随机数，行为是 `(sequence, now)` 的纯函数，就绪与否由
/// 调用方的 <c>isReady</c> 回答。
/// </summary>
public sealed class SequenceRotationHost : IRotationCallbackHost
{
    /// <summary>GCD lane 的诊断键（格式 `Lane:Name`）。</summary>
    public const string GcdKey = "Gcd:sequence";

    /// <summary>oGCD lane 的诊断键（格式 `Lane:Name`）。</summary>
    public const string OgcdKey = "Ogcd:sequence";

    /// <summary>
    /// 记录时刻之后还等多久。6 秒 ≈ 两个 GCD 周期：真机复唱与模拟器差 2~3% 时落后只会缓慢累积，
    /// 超过一整格说明"这一发在这个世界里打不出来"，继续等只会把后面的动作越拖越远。
    /// </summary>
    public const long DropThresholdMs = 6_000;

    /// <summary>
    /// GCD 队头的等待上限（约一个 GCD 周期）。GCD 行是最贵的一格：它卡住时整条武器技能流都在空转，
    /// 而方案里的 GCD 若依赖一个世界里不会出现的 proc，等满 6 秒等于白扔两格。等不到就跳过，让填充顶上。
    /// </summary>
    public const long GcdHoldThresholdMs = 2_600;

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly List<QueuedAction> _gcdQueue = [];
    private readonly List<QueuedAction> _ogcdQueue = [];
    private readonly Func<uint, bool> _isReady;
    private readonly Func<string, ulong?>? _resolveTarget;
    private readonly bool _sequential;
    private readonly Func<bool>? _gcdWindow;
    private readonly Func<bool>? _weaveWindow;
    private readonly uint? _gcdFillIn;
    private QueuedAction? _pendingFillIn;
    private int _gcdIndex;
    private int _ogcdIndex;
    private bool _gcdDelayedCounted;
    private bool _ogcdDelayedCounted;
    private long _gcdHeldSince = -1;
    private long _ogcdHeldSince = -1;

    /// <summary>
    /// 序列按记录顺序（`t` 升序）使用；不可重放的条目在这里一次数清。
    /// <paramref name="resolveTarget"/> 把记录里的 `boss` / `boss2` 解析成世界里的 object id（不在场返回 null）；
    /// 不给 = 全部打当前目标。
    /// </summary>
    public SequenceRotationHost(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        Func<uint, bool> isReady,
        Func<string, ulong?>? resolveTarget = null,
        bool sequential = false,
        Func<bool>? gcdWindow = null,
        Func<bool>? weaveWindow = null,
        uint? gcdFillIn = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(isReady);
        _isReady = isReady;
        _resolveTarget = resolveTarget;
        _sequential = sequential;
        _gcdWindow = gcdWindow;
        _weaveWindow = weaveWindow;
        _gcdFillIn = gcdFillIn;
        TotalActions = actions.Count;
        foreach (var row in actions)
        {
            if (!TryMap(row, out var action, out var lane))
            {
                Skipped++;
                continue;
            }

            var queued = new QueuedAction(row.T, action, (uint)row.Id, row.Target);
            if (lane == ResolverLane.Gcd)
            {
                _gcdQueue.Add(queued);
                GcdTotal++;
            }
            else
            {
                _ogcdQueue.Add(queued);
                OgcdTotal++;
            }
        }
    }

    /// <summary>序列里的动作总数（含 item/unknown；提交率的分母）。</summary>
    public int TotalActions { get; }

    /// <summary>真正交出去的 resolver 决策数（宿主仍可能在提交门做最后校验）。</summary>
    public int Submitted { get; private set; }

    /// <summary>GCD lane 里可重放的记录条目数（提交率的分母；不含 item/unknown/oGCD）。</summary>
    public int GcdTotal { get; private set; }

    /// <summary>oGCD lane 里可重放的记录条目数（提交率的分母；不含 item/unknown/GCD）。</summary>
    public int OgcdTotal { get; private set; }

    /// <summary>GCD lane 交出去的决策数。oGCD 有队头阻塞，两个通道必须分开看。</summary>
    public int GcdSubmitted { get; private set; }

    /// <summary>oGCD lane 交出去的决策数。</summary>
    public int OgcdSubmitted { get; private set; }

    /// <summary>至少有一次"队头到点但没就绪"的动作数（每发最多记一次，不是每帧）。</summary>
    public int Delayed { get; private set; }

    /// <summary>落后记录时刻超过 <see cref="DropThresholdMs"/>、被跳过的动作数。</summary>
    public int Dropped { get; private set; }

    /// <summary>方案行打不出来时顶上来的纯填充数（不计入 <see cref="Submitted"/> 与对账分母）。</summary>
    public int FilledIn { get; private set; }

    /// <summary>不可重放的动作数（`item` / `unknown` / `mapped=false`）。</summary>
    public int Skipped { get; private set; }

    /// <summary>提交率 = <see cref="Submitted"/> / <see cref="TotalActions"/>。</summary>
    public double SubmissionRate => TotalActions == 0 ? 0d : (double)Submitted / TotalActions;

    /// <summary>
    /// 战斗结束时还排在队里、一次都没轮到的动作数。没有这一档账目是漏的：它们的记录时刻落在战斗结束之后，
    /// 或一直被更早的队头挡着。账因此闭合成 `total = submitted + dropped + skipped + pending`。
    /// 与 <see cref="Delayed"/> 不重叠：迟到过但最终交出去的发记在 `submitted` 里。
    /// </summary>
    public int Pending => (_gcdQueue.Count - _gcdIndex) + (_ogcdQueue.Count - _ogcdIndex);

    /// <summary>
    /// 账目是否闭合：<c>total = submitted + dropped + skipped + pending</c>。它为假时提交率不再是可以比大小的数
    /// ——分母里有一部分既没交出去也没记成丢弃。
    /// </summary>
    public bool Reconciles => Submitted + Dropped + Skipped + Pending == TotalActions;

    /// <inheritdoc />
    public string Name => "AI Bard (fflogs replay)";

    /// <inheritdoc />
    public string Author => "AEAssist4";

    /// <inheritdoc />
    public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

    /// <inheritdoc />
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

    /// <inheritdoc />
    public ActionCatalog ActionCatalog => BardActions.Catalog;

    /// <inheritdoc />
    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
    {
        var now = frame.Header.SampledAtMs;
        // 没有插槽就不交：这一帧交上去只会被宿主拒掉，而 host 看不到拒绝，游标却照样前移，那一发就永久丢了。
        var window = frame.ExecutionWindow;
        // 手搭的帧（测试）带的是全零窗口 = "没有窗口信息"，不能当成"窗口关着"，否则这道保险变成静默的哑巴。
        var windowKnown = window.CanSubmitGcd || window.AllowedWeaves > 0;
        return resolverKey switch
        {
            GcdKey => !windowKnown || window.CanSubmitGcd
                ? ResolveLane(_gcdQueue, ref _gcdIndex, ref _gcdDelayedCounted, ref _gcdHeldSince, ResolverLane.Gcd, now)
                : ResolverResult.NoDecision,
            OgcdKey => !windowKnown
                || window.ConfirmedWeaveCount + window.SubmittedWeaveReservations < window.AllowedWeaves
                ? ResolveLane(_ogcdQueue, ref _ogcdIndex, ref _ogcdDelayedCounted, ref _ogcdHeldSince, ResolverLane.Ogcd, now)
                : ResolverResult.NoDecision,
            _ => ResolverResult.NoDecision,
        };
    }

    /// <inheritdoc />
    public void Dispose() { }

    // 一条 lane 的队头重放：光标只在本 lane 内前移；丢弃 stale 之后可以同一帧继续看下一发。
    private ResolverResult ResolveLane(
        List<QueuedAction> queue,
        ref int index,
        ref bool delayedCounted,
        ref long heldSince,
        ResolverLane lane,
        long now)
    {
        while (index < queue.Count)
        {
            var entry = queue[index];
            // 确认式驱动：只有世界的车道真的能接这一发时才出手。没有这道闸时宿主把"动作本身不在复唱"
            // 当成"可以交"，调度器却以"GCD 还没转好 / 没有编织位"静默拒掉，游标已前移，那一发永久丢了。
            // 它必须放在"读队头"之前：放到就绪判定之后会让排队中的队头把整条通道一直顶在"等一下"的状态。
            if (lane == ResolverLane.Gcd)
            {
                if (_gcdWindow is { } gcdWindow && !gcdWindow())
                    return ResolverResult.NoDecision;
            }
            else if (_weaveWindow is { } weaveWindow && !weaveWindow())
            {
                return ResolverResult.NoDecision;
            }

            // 填充槽优先：方案里那一发打不出来（缺 proc）时用一个纯填充顶掉这一格，而不是让整格空转
            // ——否则读数变成"方案 + 世界的不配合"。
            if (_pendingFillIn is { } fillIn)
            {
                if (!_isReady(fillIn.ActionId))
                    return ResolverResult.NoDecision;

                _pendingFillIn = null;
                FilledIn++;
                GcdSubmitted++;
                ref readonly var fillDefinition = ref BardActions.Of(fillIn.Action);
                var fillTarget = fillDefinition.Target == ActionTargetCompatibility.Hostile
                    ? HostileTarget(fillIn.TargetLabel)
                    : ActionTarget.Self;
                return lane == ResolverLane.Gcd
                    ? IntentBuild.Gcd(fillDefinition.Key, fillTarget)
                    : IntentBuild.Ogcd(fillDefinition.Key, WeaveTiming.Asap, fillTarget);
            }
            // 还没到记录时刻：这一帧不出手。`sequential` 只关心"序列能不能按序落地"，不关心记录时刻
            //（时刻由世界自己决定）。
            if (!_sequential && entry.T > now)
                return ResolverResult.NoDecision;

            // 丢弃先于就绪：落后超过阈值的一发即使此刻"就绪"也不再补打——补打会把整条序列
            // 越拖越远，读数变成"追帧能力"而不是"这条记录能不能在这个世界里重放"。
            if (!_sequential && now - entry.T > DropThresholdMs)
            {
                // 报告的"丢弃归因"用这一行复现（默认关闭）：readyNow 区分"世界本来就打不出来"与
                // "就绪了但没等到 lane 窗口"。
                if (Environment.GetEnvironmentVariable("BARD_TRAINER_TRACE_REPLAY") is not null)
                    Console.Error.WriteLine($"[drop] {lane} t={entry.T} late={now - entry.T} id={entry.ActionId} action={entry.Action} readyNow={_isReady(entry.ActionId)}");
                Dropped++;
                index++;
                delayedCounted = false;
                QueueFillIn(lane, now);
                continue;
            }

            if (!_isReady(entry.ActionId))
            {
                if (Environment.GetEnvironmentVariable("BARD_TRAINER_TRACE_REPLAY") is not null && !delayedCounted)
                    Console.Error.WriteLine($"[hold] {lane} t={entry.T} now={now} id={entry.ActionId} action={entry.Action}");
                if (!delayedCounted)
                {
                    Delayed++;
                    delayedCounted = true;
                }

                // 就绪分两种：等一会儿会好（GCD 还在转、充能差半秒），与永远不会好（要求一个世界里没发生的 proc）。
                // 后者在 `sequential` 下没有记录时刻兜底，会永久堵住整条 lane，所以两种模式都保留"等太久就跳过"。
                if (heldSince < 0)
                {
                    heldSince = now;
                }
                else if (now - heldSince > (lane == ResolverLane.Gcd ? GcdHoldThresholdMs : DropThresholdMs))
                {
                    Dropped++;
                    index++;
                    delayedCounted = false;
                    heldSince = -1;
                    QueueFillIn(lane, now);
                    continue;
                }

                return ResolverResult.NoDecision;
            }

            heldSince = -1;

            Submitted++;
            if (lane == ResolverLane.Gcd)
                GcdSubmitted++;
            else
                OgcdSubmitted++;
            ref readonly var definition = ref BardActions.Of(entry.Action);
            // 目标口径与 `BardPolicy` 相同：只有 Hostile 指向当前目标，其余（自身 buff/歌/防御）指向自己。
            // 双目标场景下 `boss` / `boss2` 的单体动作落回对应的那个 boss，否则两个 boss 的上限窗口与 AoE 覆盖
            // 都与原 parse 对不上；`party` 与 AoE 哨兵沿用当前目标。
            var target = definition.Target == ActionTargetCompatibility.Hostile
                ? HostileTarget(entry.TargetLabel)
                : ActionTarget.Self;
            var result = lane == ResolverLane.Gcd
                ? IntentBuild.Gcd(definition.Key, target)
                : IntentBuild.Ogcd(definition.Key, WeaveTiming.Asap, target);
            index++;
            delayedCounted = false;
            return result;
        }

        return ResolverResult.NoDecision;
    }

    // 方案行打不出来时的填充：只顶 GCD 车道，且不改变对账分母（填入记 FilledIn）。
    private void QueueFillIn(ResolverLane lane, long now)
    {
        if (lane != ResolverLane.Gcd || _gcdFillIn is not { } fillId)
            return;
        if (!BardActions.TryFindByCanonicalId(fillId, out var fillAction))
            return;

        _pendingFillIn = new QueuedAction(now, fillAction, fillId, "boss", true);
    }

    private ActionTarget HostileTarget(string label)
    {
        if (_resolveTarget is not null && (label == "boss" || label == "boss2")
            && _resolveTarget(label) is { } objectId and not 0)
            return ActionTarget.ForObjectId(objectId);
        return ActionTarget.CurrentTarget;
    }

    /// <summary>这一发能不能重放（表内 gcd/ogcd）。不能的计入 <see cref="Skipped"/>，绝不悄悄丢掉。</summary>
    private static bool TryMap(
        in FflogsReferenceSequence.ActionRow row,
        out BardAction action,
        out ResolverLane lane)
    {
        action = default;
        lane = default;
        if (!row.Mapped || (row.Kind != "gcd" && row.Kind != "ogcd"))
            return false;
        if (row.Id <= 0 || row.Id > uint.MaxValue)
            return false;
        if (!BardActions.TryFindByCanonicalId((uint)row.Id, out action))
            return false;
        ref readonly var definition = ref BardActions.Of(action);
        if (definition.Kind == ActionKind.Gcd)
        {
            lane = ResolverLane.Gcd;
            return true;
        }

        if (definition.Kind == ActionKind.Ogcd)
        {
            lane = ResolverLane.Ogcd;
            return true;
        }

        action = default;
        return false;
    }

    // 一条 lane 上的一发：记录时刻与表内动作。`ActionId` 保留原 id 给就绪查询（世界只认 id）。
    private readonly record struct QueuedAction(long T, BardAction Action, uint ActionId, string TargetLabel, bool IsSubstitute = false);
}
