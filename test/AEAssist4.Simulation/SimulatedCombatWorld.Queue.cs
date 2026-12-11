using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 动作队列：`SimulatedCombatWorld` 的这一部分，模拟真机 `ActionManager.UseAction` 在 `QueueWindowMs` 内的提前排队与到点释放语义。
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

    // GCD 与 oGCD 两条 lane 各自独立占一格，互不阻塞（实现 GCD 排队期间 weave oGCD）。
    private QueuedAction _queuedGcd;
    private QueuedAction _queuedOgcd;
    private bool _hasQueuedGcd;
    private bool _hasQueuedOgcd;

    /// <summary>
    /// 排队窗口：与宿主 <see cref="CombatScheduler.ActionQueueWindowMs"/> 同源，供对账断言对齐上界。
    /// </summary>
    public const long QueueWindowMs = (long)CombatScheduler.ActionQueueWindowMs;


    /// <summary>GCD lane 上是否有动作等待释放。</summary>
    public bool HasQueuedGcd => _hasQueuedGcd;

    /// <summary>oGCD lane 上是否有动作等待释放。</summary>
    public bool HasQueuedOgcd => _hasQueuedOgcd;

    /// <summary>任一 lane 上有排队动作（下一次推演将尝试释放）。</summary>
    public bool HasQueuedAction => _hasQueuedGcd || _hasQueuedOgcd;

    /// <summary>GCD lane 上排队的动作 id；没有时为 0。</summary>
    public uint QueuedGcdActionId => _hasQueuedGcd ? _queuedGcd.ActionId : 0u;

    /// <summary>oGCD lane 上排队的动作 id；没有时为 0。</summary>
    public uint QueuedOgcdActionId => _hasQueuedOgcd ? _queuedOgcd.ActionId : 0u;

    /// <summary>
    /// 指定 lane 上是否有排队动作（参数以 bool 区分 GCD lane，避免重放侧依赖内部枚举）。
    /// </summary>
    public bool HasQueuedOnLane(bool gcdLane) => gcdLane ? _hasQueuedGcd : _hasQueuedOgcd;

    /// <summary>指定 lane 上排队的动作 id；没有时为 0。</summary>
    public uint PeekQueuedActionIdOnLane(bool gcdLane) =>
        gcdLane ? QueuedGcdActionId : QueuedOgcdActionId;

    /// <summary>两条 lane 中最早一发的预计释放时刻；均无排队时为 0。</summary>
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

    // 指定 lane 上是否有排队动作。
    private bool HasQueuedOn(SimulatedActionKind kind) =>
        kind == SimulatedActionKind.Gcd ? _hasQueuedGcd : _hasQueuedOgcd;

    // 读取指定 lane 上排队的动作（调用前须确认 HasQueuedOn）。
    private QueuedAction PeekQueuedOn(SimulatedActionKind kind) =>
        kind == SimulatedActionKind.Gcd ? _queuedGcd : _queuedOgcd;

    // 两条 lane 中最早一发的预计释放时刻；均无排队时返回 -1。
    private long EarliestFireAtMs()
    {
        if (_hasQueuedGcd && _hasQueuedOgcd)
            return Math.Min(_queuedGcd.FireAtMs, _queuedOgcd.FireAtMs);
        if (_hasQueuedGcd)
            return _queuedGcd.FireAtMs;
        return _hasQueuedOgcd ? _queuedOgcd.FireAtMs : -1L;
    }

    // 释放排队动作前先清 lane 槽位，避免执行失败时残留在队列中导致重复触发。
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
