using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 把一条 FFLogs 参考序列当成 rotation 回调面：按记录时刻重放，而不是让策略决策。
///
/// 这是 objective v2 §6 的"北极星"读数的执行端：国服 FFLogs v1 没有 `damage` 事件，top-20 的
/// 总威力只能靠把他们的施法序列放进同一个模拟世界里重放得到。重放不追求逐发对齐：
/// 世界自己的复唱、动画锁、proc 前提与真实战斗有差，所以每个动作有三种命运，全部显式计数——
///  * <c>submitted</c>：到点时世界说就绪，提交出去；
///  * <c>delayed</c>：队头到点了但世界说没就绪，等（同一发只记一次，不刷屏）；
///  * <c>dropped</c>：队头落后记录时刻超过 <see cref="DropThresholdMs"/> 还没打出去，丢掉；
///  * <c>skipped</c>：`item` / `unknown` / `mapped=false`——这类动作没有可重放的语义，永远不静默丢，
///   报告必须能说清"这条 parse 为什么少了几发"。
///
/// 两条 lane 各有一个只读光标，而不是整条序列一个光标。理由是实现时实测到的死锁：调度器只在
/// 窗口开放时调用对应 lane（GCD 只在能交 GCD 时、oGCD 只在还有插槽时）。一个 oGCD 队头挡在
/// GCD lane 前面时，GCD 出不去；而 oGCD 的 lane 又要等 GCD 复唱起来才开放——两边永久互相等待。
/// 真实记录本来就是两条流（武器技能流 / 能力技流），各自按记录时刻重放；跨 lane 的先后由记录时刻约束。
///
/// 确定性：没有时钟、没有随机数；行为是 `(sequence, now)` 的纯函数。就绪与否由调用方给的
/// <c>isReady</c> 回答（世界才知道），host 自己不猜。
/// </summary>
public sealed class SequenceRotationHost : IRotationCallbackHost
{
    /// <summary>GCD lane 的诊断键（格式 `Lane:Name`）。</summary>
    public const string GcdKey = "Gcd:sequence";

    /// <summary>oGCD lane 的诊断键（格式 `Lane:Name`）。</summary>
    public const string OgcdKey = "Ogcd:sequence";

    /// <summary>
    /// 记录时刻之后还等多久。3 秒 ≈ 一个 GCD 周期多一点：真机复唱与模拟器差 2~3% 时，
    /// 落后只会缓慢累积；超过一整格有意义地说明"这一发在这个世界里打不出来"，
    /// 继续等只会把后面的动作越拖越远（那样提交率反映的是等待，不是可重放性）。
    /// </summary>
    public const long DropThresholdMs = 6_000;

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly List<QueuedAction> _gcdQueue = [];
    private readonly List<QueuedAction> _ogcdQueue = [];
    private readonly Func<uint, bool> _isReady;
    private readonly Func<string, ulong?>? _resolveTarget;
    private int _gcdIndex;
    private int _ogcdIndex;
    private bool _gcdDelayedCounted;
    private bool _ogcdDelayedCounted;

    /// <summary>
    /// 构造。序列按记录顺序（`t` 升序）使用；不可重放的条目在这里一次数清。
    /// <paramref name="resolveTarget"/>：把记录里的 `boss` / `boss2` 解析成世界里的 object id（此刻不在场或不可选中返回 null）；
    /// 不给 = 全部打当前目标（单目标场景，行为与引入这个参数之前逐位相同）。
    /// </summary>
    public SequenceRotationHost(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        Func<uint, bool> isReady,
        Func<string, ulong?>? resolveTarget = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(isReady);
        _isReady = isReady;
        _resolveTarget = resolveTarget;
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

    /// <summary>不可重放的动作数（`item` / `unknown` / `mapped=false`）。</summary>
    public int Skipped { get; private set; }

    /// <summary>提交率 = <see cref="Submitted"/> / <see cref="TotalActions"/>。</summary>
    public double SubmissionRate => TotalActions == 0 ? 0d : (double)Submitted / TotalActions;

    /// <summary>
    /// 战斗结束时还排在队里、一次都没轮到的动作数（两条 lane 各自光标之后的部分）。
    ///
    /// <para>
    /// 没有这一档时账目是漏的：<c>total − submitted − dropped − skipped</c>
    /// 在实测里每场都剩 38–46 发无处可去（lindwurm 46 / m1s 43 / m2s 38）。剩下的那些不是"丢了"，
    /// 是来不及——它们的记录时刻落在战斗结束之后，或者一直被更早的队头挡着。
    /// 把它单列出来，账才闭得上：<c>total = submitted + dropped + skipped + pending</c>。
    /// </para>
    /// <para>
    /// 它与 <see cref="Delayed"/> 不重叠：迟到过但最终交出去的发记在 <c>submitted</c> 里。
    /// </para>
    /// </summary>
    public int Pending => (_gcdQueue.Count - _gcdIndex) + (_ogcdQueue.Count - _ogcdIndex);

    /// <summary>
    /// 账目是否闭合：<c>total = submitted + dropped + skipped + pending</c>。
    ///
    /// <para>
    /// 这是"重放侧对账"的判据本体。它为假时，报告里的提交率不再是一个可以拿去比大小的数——
    /// 因为分母里的钱有一部分既没交出去也没记成丢弃，读者无从知道它去哪了。
    /// </para>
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
        // 没有插槽就不交：这一帧交上去只会被宿主拒掉，而 host 看不到拒绝，于是游标照样前移
        // → 那一发就永久丢了（S5 那 839 次 `readyNow=true` 的丢弃就是这么来的）。
        // 先问执行窗口有没有位置；没位置这一帧就不出手，让队头等到下一个能插的帧。
        var window = frame.ExecutionWindow;
        // 手搭的帧（测试）带的是全零窗口 —— 那等于"没有窗口信息"，不能当成"窗口关着"，
        // 否则这道保险会变成一个静默的哑巴（什么都不交、也不报错）。
        var windowKnown = window.CanSubmitGcd || window.AllowedWeaves > 0;
        return resolverKey switch
        {
            GcdKey => !windowKnown || window.CanSubmitGcd
                ? ResolveLane(_gcdQueue, ref _gcdIndex, ref _gcdDelayedCounted, ResolverLane.Gcd, now)
                : ResolverResult.NoDecision,
            OgcdKey => !windowKnown
                || window.ConfirmedWeaveCount + window.SubmittedWeaveReservations < window.AllowedWeaves
                ? ResolveLane(_ogcdQueue, ref _ogcdIndex, ref _ogcdDelayedCounted, ResolverLane.Ogcd, now)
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
        ResolverLane lane,
        long now)
    {
        while (index < queue.Count)
        {
            var entry = queue[index];
            // 还没到记录时刻：这一帧不出手。
            if (entry.T > now)
                return ResolverResult.NoDecision;

            // 丢弃先于就绪：落后超过阈值的一发即使此刻"就绪"也不再补打——补打会把整条序列
            // 越拖越远，读数变成"追帧能力"而不是"这条记录能不能在这个世界里重放"。
            if (now - entry.T > DropThresholdMs)
            {
                // 报告的"丢弃归因"用这一行复现（默认关闭）：readyNow 区分"世界本来就打不出来"与
                // "就绪了但一直没等到 lane 窗口"。
                if (Environment.GetEnvironmentVariable("BARD_TRAINER_TRACE_REPLAY") is not null)
                    Console.Error.WriteLine($"[drop] {lane} t={entry.T} late={now - entry.T} id={entry.ActionId} action={entry.Action} readyNow={_isReady(entry.ActionId)}");
                Dropped++;
                index++;
                delayedCounted = false;
                continue;
            }

            if (!_isReady(entry.ActionId))
            {
                if (!delayedCounted)
                {
                    Delayed++;
                    delayedCounted = true;
                }

                return ResolverResult.NoDecision;
            }

            Submitted++;
            if (lane == ResolverLane.Gcd)
                GcdSubmitted++;
            else
                OgcdSubmitted++;
            ref readonly var definition = ref BardActions.Of(entry.Action);
            // 目标口径与 `BardPolicy` 完全相同：只有 Hostile 指向当前目标，其余（自身 buff/歌/防御）
            // 指向自己。记录里的 target 分类只描述原 parse，不改变这个包的 catalog 声明。
            // 双目标场景：日志里 `boss` / `boss2` 的单体动作落回对应的那个 boss（重放不能把第二个 boss 的伤害全打在
            // 当前目标上，否则两个 boss 的上限窗口与 AoE 覆盖都和原 parse 对不上）；`party` 与 AoE 哨兵沿用当前目标。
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
    private readonly record struct QueuedAction(long T, BardAction Action, uint ActionId, string TargetLabel);
}

