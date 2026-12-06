using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 动作队列：`SimulatedCombatWorld` 的这一部分。
//
// 真机有队列：游戏的 `ActionManager.UseAction` 在冷却还差一点（≤ 500 ms）时会接受
// 并按下去，等冷却归零那一刻真正放出来；`CombatScheduler.ActionQueueWindowMs` 就是宿主据此刻画的
// 那个窗口，真实的 `CanSubmitGcd` 因此允许"提前 500 ms 提交"。
//
// 没有队列时，世界的口径是"冷却没好就硬拒"（`IsReady` 要求 `ReadyInMs <= 0`）；
// 离线重放只能靠"把世界时钟往前推、再投一次"来模仿队列
// （`DirectWorldReplay` 的 500 ms 重投），而那种模仿有确定的副作用——重投成功的那一发必然落在
// 保真度对账 100 ms 配对窗之外，同时贡献一条 `unmatchedLog` 与一条 `unmatchedWorld`。
//
// 这里补上队列本身，让重放可以按日志原样投递，把"什么时候真正放出来"交回世界。
public sealed partial class SimulatedCombatWorld
{
    /// <summary>
    /// 排进队列等放出来的一发。
    /// </summary>
    private readonly record struct QueuedAction(
        uint ActionId,
        ActionKind Kind,
        ResolvedActionTarget Target,
        long FireAtMs,
        long RequestedAtMs,
        QueueBlocker Blocker);

    // 两条车道各一格，不是一个队列一格。 真机上这两个是彼此独立的门：GCD 可以提前排队，
    // 而 oGCD 照样能在 GCD 转好的过程中穿进去打——这正是"编织"这件事本身。
    // 早先把它做成一个队列时，一发排着的 GCD 会把随后记录的每一个 oGCD 都拒掉
    // （实测 m2s 的未匹配从 530 涨到 803、cast 召回从 93.02 % 掉到 89.42 %），
    // 那是把一个不存在的限制加进了世界。
    private QueuedAction _queuedGcd;
    private QueuedAction _queuedOgcd;
    private bool _hasQueuedGcd;
    private bool _hasQueuedOgcd;

    /// <summary>
    /// 排队窗口：与宿主同一个常量（<see cref="CombatScheduler.ActionQueueWindowMs"/>）。
    /// 不许在这里写 500 —— 两处各写一遍就是"同一个窗口两个答案"，窗口一改世界不会跟着改。
    /// </summary>
    /// <summary>
    /// 排队窗口：与宿主同一个常量（<see cref="CombatScheduler.ActionQueueWindowMs"/>）。
    ///
    /// <para>
    /// 不在这里再写一个 500：同一个窗口两处各写一遍，就是"同一个窗口两个答案"的来源。
    /// 公开也是同样的理由——对账要断言"世界排了多久队"，那个上界必须与这里同源。
    /// </para>
    /// </summary>
    public const long QueueWindowMs = (long)CombatScheduler.ActionQueueWindowMs;


    /// <summary>GCD 车道上有没有一发在等放出来。</summary>
    public bool HasQueuedGcd => _hasQueuedGcd;

    /// <summary>oGCD 车道上有没有一发在等放出来。</summary>
    public bool HasQueuedOgcd => _hasQueuedOgcd;

    /// <summary>任一条车道上有排队。等价于"下一次推进会把某一发放出来"。</summary>
    public bool HasQueuedAction => _hasQueuedGcd || _hasQueuedOgcd;

    /// <summary>GCD 车道上排着的动作 id；没有时为 0。</summary>
    public uint QueuedGcdActionId => _hasQueuedGcd ? _queuedGcd.ActionId : 0u;

    /// <summary>oGCD 车道上排着的动作 id；没有时为 0。</summary>
    public uint QueuedOgcdActionId => _hasQueuedOgcd ? _queuedOgcd.ActionId : 0u;

    /// <summary>
    /// 某条车道上有没有在等的一发。参数用"是不是 GCD 车道"而不是内部枚举，是为了让重放侧
    /// 只凭它自己已有的 `row.Kind` 就能问，不必依赖世界的内部类型。
    /// </summary>
    public bool HasQueuedOnLane(bool gcdLane) => gcdLane ? _hasQueuedGcd : _hasQueuedOgcd;

    /// <summary>某条车道上排着的动作 id；没有时为 0。</summary>
    public uint PeekQueuedActionIdOnLane(bool gcdLane) =>
        gcdLane ? QueuedGcdActionId : QueuedOgcdActionId;

    /// <summary>两条车道上最早那一发的预计放出时刻；都没有时为 0。</summary>
    public long QueuedActionFireAtMs
    {
        get
        {
            if (_hasQueuedGcd && _hasQueuedOgcd)
                return Math.Min(_queuedGcd.FireAtMs, _queuedOgcd.FireAtMs);
            if (_hasQueuedGcd)
                return _queuedGcd.FireAtMs;
            return _hasQueuedOgcd ? _queuedOgcd.FireAtMs : 0L;
        }
    }

    /// <summary>最近一次排队动作真正放出来的时刻；一次都没放过时为 0。</summary>
    public long LastQueuedFiredAtMs { get; private set; }

    /// <summary>最近一次排队动作放出来时是否成功。放出来前为 null。</summary>
    public bool? LastQueuedFireSucceeded { get; private set; }

    /// <summary>最近一次排队动作放出来失败的原因；成功或还没放过时为 null。</summary>
    public string? LastQueuedFireFailureReason { get; private set; }

    /// <summary>本场真正从队列里放出来的动作数（不是"排进去多少"）。</summary>
    public int QueuedActionsFired => _queuedActionsFired;

    /// <summary>
    /// 每一次真正放出来的记录，按放出顺序。重放靠它把"世界在哪一刻执行了这一发"写进对账表：
    /// 排进队列的那一发，提交时刻是「请求时刻」，而日志侧要的是「执行时刻」，两者最多差一个窗口。
    /// </summary>
    public IReadOnlyList<QueuedFire> QueuedFires => _queuedFires;

    private readonly List<QueuedFire> _queuedFires = [];
    private int _queuedActionsFired;

    /// <summary>
    /// 一次从队列里放出来的记录。<see cref="FireAtMs"/> 就是这一发真正生效的时刻——
    /// 世界的复唱、动画锁、状态、伤害都从这一刻起算，不是从请求那一刻起算。
    /// <para>
    /// <see cref="Blocker"/> 记的是"当时是哪一项挡着"：这是重放对账要的因果，缺了它只能看到
    /// "晚了 130 ms"却分不清是复唱没转好、动画锁没还完，还是读条没结束——三者的修法完全不同。
    /// </para>
    /// </summary>
    public readonly record struct QueuedFire(
        uint ActionId,
        long RequestedAtMs,
        long FireAtMs,
        bool Succeeded,
        string? FailureReason,
        QueueBlocker Blocker);

    /// <summary>排队时挡住这一发的那一项。复唱、动画锁、读条三者在同一时刻可能同时成立，取最大的那个。</summary>
    public enum QueueBlocker
    {
        /// <summary>没有挡着的东西（不该出现：没有挡就不会排队）。</summary>
        None = 0,

        /// <summary>这个动作自己的复唱还没转好。</summary>
        Recast = 1,

        /// <summary>前一个动作的动画锁还没还完。</summary>
        AnimationLock = 2,

        /// <summary>还在读条（<c>CastMs</c> 未结束时不能起下一个）。</summary>
        Cast = 3,
    }

    // 这个动作还要多久才可能放出来（毫秒）。取复唱、动画锁、读条三者最大——它们是三条彼此独立的门，
    // 任何一条没过都放不出来。等级/前提/资源已经先判过了，所以这里只剩时间。
    private long UsableInMs(in SimulatedActionSpec spec)
    {
        var wait = RecastReadyInMs(spec);
        var lockMs = (long)Math.Ceiling(Math.Max(0f, _animationLockMs));
        if (lockMs > wait)
            wait = lockMs;
        if (_castRemainingMs > wait)
            wait = _castRemainingMs;
        return wait;
    }

    // 排队时是哪一项在挡。取与 `UsableInMs` 完全相同的口径（复唱、动画锁、读条三者最大），
    // 否则读数与判定会各说一套：判定按 A 排队、读数说 B 挡着。
    private QueueBlocker BlockerOf(in SimulatedActionSpec spec)
    {
        var recast = RecastReadyInMs(spec);
        var lockMs = (long)Math.Ceiling(Math.Max(0f, _animationLockMs));
        var castMs = _castRemainingMs;
        if (recast > 0 && recast >= lockMs && recast >= castMs)
            return QueueBlocker.Recast;
        return lockMs >= castMs ? QueueBlocker.AnimationLock : QueueBlocker.Cast;
    }

    // DoT 黑名单拦的是"挂不上去的跳伤状态"。抽成一个函数是因为排队路径也要先过它：
    // 排进去再在放出来那一刻才失败，等于让宿主先收到"成功"再收到一个它没预期的失败。
    private uint BlockedDotStatusId(in SimulatedActionSpec spec, ulong statusTarget)
    {
        if (spec.AppliedStatuses is not { } candidates)
            return 0u;

        for (var index = 0; index < candidates.Count; index++)
        {
            var status = candidates[index];
            if (status.Side == SimulatedStatusSide.Self || status.Potency <= 0)
                continue;
            if (!IsDotBlacklisted(statusTarget))
                continue;
            return status.StatusId;
        }

        return 0u;
    }

    private void Enqueue(uint actionId, ActionKind kind, in SimulatedActionSpec spec,
        ResolvedActionTarget target, long waitMs)
    {
        var queued = new QueuedAction(actionId, kind, target, _clock.ElapsedMs + waitMs, _clock.ElapsedMs,
            BlockerOf(spec));
        if (spec.Kind == SimulatedActionKind.Gcd)
        {
            _queuedGcd = queued;
            _hasQueuedGcd = true;
        }
        else
        {
            _queuedOgcd = queued;
            _hasQueuedOgcd = true;
        }
    }

    // 某条车道上有没有在等的一发。
    private bool HasQueuedOn(SimulatedActionKind kind) =>
        kind == SimulatedActionKind.Gcd ? _hasQueuedGcd : _hasQueuedOgcd;

    // 某条车道上排着的那一发（调用前必须先 `HasQueuedOn`）。
    private QueuedAction PeekQueuedOn(SimulatedActionKind kind) =>
        kind == SimulatedActionKind.Gcd ? _queuedGcd : _queuedOgcd;

    // 两条车道上最早那一发的放出时刻；都没有时返回 -1。
    private long EarliestFireAtMs()
    {
        if (_hasQueuedGcd && _hasQueuedOgcd)
            return Math.Min(_queuedGcd.FireAtMs, _queuedOgcd.FireAtMs);
        if (_hasQueuedGcd)
            return _queuedGcd.FireAtMs;
        return _hasQueuedOgcd ? _queuedOgcd.FireAtMs : -1L;
    }

    // 放出来。先清车道再跑——`TryUseActionCore` 内部若因为别的原因仍不就绪
    // （例如排队期间目标死了被另一条路径挡住），那一发就此作废，不许留在队列里等下一次推进反复重试。
    private void FireQueued(SimulatedActionKind kind)
    {
        var queued = PeekQueuedOn(kind);
        if (kind == SimulatedActionKind.Gcd)
        {
            _hasQueuedGcd = false;
            _queuedGcd = default;
        }
        else
        {
            _hasQueuedOgcd = false;
            _queuedOgcd = default;
        }

        LastQueuedFiredAtMs = _clock.ElapsedMs;
        var result = TryUseActionCore(queued.ActionId, queued.Kind, queued.Target, allowQueue: false);
        LastQueuedFireSucceeded = result.Succeeded;
        LastQueuedFireFailureReason = result.Succeeded ? null : result.FailureReason;
        _queuedActionsFired++;
        if (RecordDiagnostics)
        {
            _queuedFires.Add(new QueuedFire(
                queued.ActionId,
                queued.RequestedAtMs,
                _clock.ElapsedMs,
                result.Succeeded,
                result.Succeeded ? null : result.FailureReason,
                queued.Blocker));
        }
    }

    private void ClearQueue()
    {
        _queuedGcd = default;
        _queuedOgcd = default;
        _hasQueuedGcd = false;
        _hasQueuedOgcd = false;
        LastQueuedFiredAtMs = 0;
        LastQueuedFireSucceeded = null;
        LastQueuedFireFailureReason = null;
        _queuedActionsFired = 0;
        _queuedFires.Clear();
    }
}
