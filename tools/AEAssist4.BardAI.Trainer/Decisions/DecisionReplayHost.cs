using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// D1 的**决策点记录 host**：世界驱动完全不新写——GCD / oGCD 两条 lane 仍由
/// <see cref="FidelityRotationHost"/> 按记录时刻把日志施法交出去（B6 的强制时刻重放）；同一次
/// 回调里再让一个**影子策略**（生产 `BardPolicy`，同权重 / 同时间轴 / 无起手 plan）看一眼**同一帧**，
/// 只抄纯值（状态、候选面、会不会交）。影子不提交、不改世界、不改重放决策。
///
/// 记录的单位是**日志 GCD 施法**：每次 GCD lane 回调后看 `FidelityRotationHost.Attempts` 有没有长一条，
/// 长出来的那条就是「这一帧有一发日志 GCD 到点」。它最终是决策点还是例外，由驱动侧事后按
/// 「世界有没有接受」对账（`Attempts` vs `EpisodeResult.Trace`）。
///
/// **D2 的续跑复用同一根 host**：给了 <c>switchAtMs</c> 时，切换点之前的帧照上面重放，之后的帧交给
/// <see cref="PolicyRotationHost"/>（生产策略；第一发 GCD 可用 `ForcedDecisionPlan` 强制成要评估的候选）。
/// 这样「任意重放状态上的 Q(s,a)」就是「同一条前缀 + 生产策略跑到结束」，不需要世界 fork。
/// </summary>
internal sealed class DecisionReplayHost : IRotationCallbackHost
{
    /// <summary>GCD lane 的诊断键。</summary>
    public const string GcdKey = "Gcd:decisions";

    /// <summary>oGCD lane 的诊断键。</summary>
    public const string OgcdKey = "Ogcd:decisions";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly FidelityRotationHost _replay;
    private readonly BardPolicy _policy;
    private readonly BardObservation _observation;
    private readonly FightSchedule _schedule;
    private readonly SimulatedCombatWorld _world;
    private readonly bool _probe;
    private readonly long? _switchAtMs;
    private readonly PolicyRotationHost? _continuation;
    private readonly ForcedDecisionPlan? _continuationPlan;
    private readonly List<GcdAttempt> _gcdAttempts = [];
    private readonly Dictionary<int, string> _rejections = [];
    private int _pendingIndex = -1;
    private uint _pendingActionId;

    /// <summary>构造。</summary>
    /// <param name="actions">这条 parse 的日志施法序列（交给 <see cref="FidelityRotationHost"/>）。</param>
    /// <param name="world">这一场的世界（只为读提交回执：拒绝原因来自世界，host 不猜）。</param>
    /// <param name="policy">影子策略 / 续跑策略；与调用方同一个实例。</param>
    /// <param name="schedule">这一场的 boss 轴（决策点与例外的窗口判据）。</param>
    /// <param name="probe">true = 记录决策点（D1）；false = 只重放（D2 续跑）。</param>
    /// <param name="switchAtMs">
    /// D2：这个帧时刻之后不再重放，改由 <paramref name="policy"/> 驱动；null = 全程重放。
    /// </param>
    /// <param name="forcedActionId">
    /// D2：切换帧上强制提交的 GCD canonical id；null = 不强制（切换帧由策略自己选）。
    /// </param>
    public DecisionReplayHost(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> actions,
        SimulatedCombatWorld world,
        BardPolicy policy,
        FightSchedule schedule,
        bool probe,
        long? switchAtMs = null,
        uint? forcedActionId = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(schedule);
        _world = world;
        _policy = policy;
        _schedule = schedule;
        _probe = probe;
        _switchAtMs = switchAtMs;
        _replay = new FidelityRotationHost(actions, world.IsReady);
        _observation = new BardObservation
        {
            Valuation = BardValuation.FromTuning(policy.Tuning),
            Timeline = policy.Timeline,
        };
        if (switchAtMs is not { } switchAt)
            return;
        if (forcedActionId is not { } forced)
        {
            _continuation = new PolicyRotationHost(policy);
            return;
        }

        _continuationPlan = new ForcedDecisionPlan([new ForcedDecision(switchAt, forced)]);
        _continuation = new PolicyRotationHost(policy, forcedDecisions: _continuationPlan);
    }

    /// <summary>重放里所有到点的日志 GCD 施法（按提交顺序）。</summary>
    public IReadOnlyList<GcdAttempt> GcdAttempts => _gcdAttempts;

    /// <summary>世界拒掉某一发时给出的原因（键 = `GcdAttempts` 的下标）；只由世界回执填。</summary>
    public IReadOnlyDictionary<int, string> Rejections => _rejections;

    /// <summary>重放 host 跳过的条目数（item / unknown / 表外动作，两条 lane 合计）。</summary>
    public int Skipped => _replay.Skipped;

    /// <summary>续跑里强制进候选集的次数（D2；全重放时恒 0）。</summary>
    public int ForcedApplied => _continuationPlan?.ForcedApplied ?? 0;

    /// <summary>续跑里强制动作不在策略候选集里、退回策略原决策的次数（D2；这些 Q 不可评）。</summary>
    public int ForcedMisses => _continuationPlan?.ForcedMisses ?? 0;

    /// <inheritdoc />
    public string Name => "AI Bard (decision replay)";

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
        SettlePending();
        if (_switchAtMs is { } switchAt && frame.Header.SampledAtMs >= switchAt)
        {
            var switchKey = resolverKey == GcdKey ? PolicyRotationHost.GcdKey : PolicyRotationHost.OgcdKey;
            return _continuation!.Resolve(frame, switchKey, epoch);
        }

        if (resolverKey == GcdKey)
            return ResolveGcd(frame);

        // oGCD lane：影子策略按生产的调用节奏也过一遍（只影响策略自己的跨帧记忆，不产生候选快照），
        // 然后照常重放日志里的 oGCD。
        if (_probe)
            _policy.ResolveOgcd(frame);
        return _replay.Resolve(frame, FidelityRotationHost.OgcdKey, epoch);
    }

    // 上一次到点的 GCD 提交有没有被世界拒掉：世界自己记 `LastFailureActionId` / `LastFailureReason`，
    // 下一次进 host 时对一次账（每次提交只对一次）。回执是唯一来源，host 不按帧猜。
    private void SettlePending()
    {
        if (_pendingIndex < 0)
            return;
        if (_world.LastFailureActionId == _pendingActionId && _world.LastFailureReason is { } reason)
            _rejections[_pendingIndex] = reason;
        _pendingIndex = -1;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _replay.Dispose();
        _continuation?.Dispose();
    }

    // GCD lane：先让影子策略按生产的方式决策一次（刷新 + 搜索 + 候选面），再让重放 host 交日志里的那一发。
    //
    // **只在世界真的转好了才问重放 host**：调度器的 GCD lane 在复唱剩 ≤ 500 ms 时就开放（真机的排队窗口），
    // 而模拟世界拒绝提前提交（`IsReady` 要求复唱归零）。`FidelityRotationHost` 每被问一次就消费掉队头，
    // 所以不拦这一下，日志里早到 ≤ 500 ms 的那一拍会被世界拒掉、那一发就永久丢了（B6 的 500 ms 队列接受
    // 正是为这件事存在的，见 `DirectWorldReplay`）。这一道门只是"晚一点问"，重放本身一个字不改。
    private ResolverResult ResolveGcd(ICombatFrame frame)
    {
        var probe = _probe ? CaptureProbe(frame) : null;
        // 世界真的能接这一发才问重放 host：GCD 复唱归零 + 不在动画锁里。调度器的 GCD lane 在
        // 复唱剩 ≤ 500 ms 时就开放（真机的排队窗口），而模拟世界拒绝提前提交（`IsReady` 要求复唱归零、
        // 动画锁清零）。`FidelityRotationHost` 每被问一次就消费掉队头，所以不拦这一下，日志里早到的那一拍
        // 会被世界拒掉、那一发就永久丢了（B6 的 500 ms 队列接受正是为这件事存在的，见 `DirectWorldReplay`）。
        // 这一道门只是"晚一点问"，重放本身一个字不改。
        var window = frame.ExecutionWindow;
        if ((window.GcdRemainingMs ?? 0) > 0 || (window.AnimationLockRemainingMs ?? 0) > 0)
            return ResolverResult.NoDecision;
        var before = _replay.Attempts.Count;
        var result = _replay.Resolve(frame, FidelityRotationHost.GcdKey, 0);
        if (_replay.Attempts.Count > before)
        {
            var attempt = _replay.Attempts[^1];
            _gcdAttempts.Add(Describe(frame, attempt, probe));
            _pendingIndex = _gcdAttempts.Count - 1;
            _pendingActionId = attempt.ActionId;
        }

        return result;
    }

    // 影子策略的一次观察：`ResolveGcd` 与生产同一个调用、同一套 mask 与打分；随后 `CopyGcdCandidates`
    // 拿它自己的候选面（排序与 `PolicyRotationHost.CaptureCandidates` 逐位一致）。
    private DecisionProbe CaptureProbe(ICombatFrame frame)
    {
        _policy.ResolveGcd(frame);
        _observation.Refresh(frame);
        _observation.SetDotSnapshotMultipliers(
            _policy.CausticSnapshotMultiplier, _policy.StormSnapshotMultiplier);
        Span<BardCandidateScore> buffer = stackalloc BardCandidateScore[BardActions.Count];
        var count = _policy.CopyGcdCandidates(buffer);
        var candidates = new DecisionCandidate[count];
        for (var index = 0; index < count; index++)
            candidates[index] = new DecisionCandidate(buffer[index].Action, buffer[index].Score);
        Array.Sort(candidates, static (left, right) =>
        {
            var byScore = right.Score.CompareTo(left.Score);
            return byScore != 0 ? byScore : ((int)left.Action).CompareTo((int)right.Action);
        });

        var chosen = _policy.HasGcd ? _policy.LastGcdCandidate : null;
        var chosenScore = chosen is { } chosenAction ? ScoreOf(candidates, chosenAction) : 0f;
        var argmax = candidates.Length > 0 ? candidates[0].Action : (BardAction?)null;
        var argmaxScore = candidates.Length > 0 ? candidates[0].Score : 0f;
        return new DecisionProbe(
            frame.Header.SampledAtMs, _observation.State, candidates, chosen, chosenScore, argmax, argmaxScore);
    }

    // 候选面里某个动作的分数（候选面按分数降序；线性找，规模 5–9）。
    private static float ScoreOf(IReadOnlyList<DecisionCandidate> candidates, BardAction action)
    {
        for (var index = 0; index < candidates.Count; index++)
        {
            if (candidates[index].Action == action)
                return candidates[index].Score;
        }

        return 0f;
    }

    // 一发到点的日志 GCD：帧上的判据（窗口 / 死亡 / 目标 / 动作可用性）连同影子快照一起留成纯值。
    private GcdAttempt Describe(ICombatFrame frame, FidelityRotationHost.Attempt attempt, DecisionProbe? probe)
    {
        var atMs = frame.Header.SampledAtMs;
        var window = _schedule.WindowAt(atMs);
        var dead = frame.Player.IsDead == true || (window & FightWindow.PlayerDead) != 0;
        var hasTarget = false;
        var targetable = false;
        if (frame.CurrentTarget.ObjectId is { } targetId)
        {
            var entities = frame.Entities.Span;
            for (var index = 0; index < entities.Length; index++)
            {
                if (entities[index].ObjectId != targetId)
                    continue;
                hasTarget = true;
                targetable = entities[index].IsTargetable == true;
                break;
            }
        }

        return new GcdAttempt(
            atMs,
            attempt.RecordedAtMs,
            attempt.ActionId,
            attempt.ReadyAtSubmit,
            WindowName(window),
            WindowName(_schedule.WindowAt(attempt.RecordedAtMs)),
            dead,
            hasTarget,
            targetable,
            frame.ExecutionWindow.GcdRemainingMs ?? 0,
            frame.ExecutionWindow.AnimationLockRemainingMs ?? 0,
            Usable(frame, attempt.ActionId),
            probe);
    }

    // 日志动作在帧上声明的可用性（`IsUsable`）；映射不到技能表时为 null。
    private static bool? Usable(ICombatFrame frame, uint actionId)
    {
        if (!BardActions.TryFindByCanonicalId(actionId, out var action))
            return null;
        var key = BardActions.Of(action).Key.Value;
        var states = frame.ActionStates.Span;
        for (var index = 0; index < states.Length; index++)
        {
            if (string.Equals(states[index].ActionKey.Value, key, StringComparison.Ordinal))
                return states[index].IsUsable;
        }

        return null;
    }

    /// <summary>帧时刻的时间轴窗口名（`none` / `untargetable` / `invulnerable` / `action-locked` / `dead`）。</summary>
    internal static string WindowName(FightWindow window) => window switch
    {
        FightWindow.None => "none",
        FightWindow.Untargetable => "untargetable",
        FightWindow.Invulnerable => "invulnerable",
        FightWindow.ActionLocked => "action-locked",
        FightWindow.PlayerDead => "dead",
        _ => window.ToString().ToLowerInvariant(),
    };

    /// <summary>
    /// 一发到点的日志 GCD 在帧上的全部判据（纯值）。`Probe` 为 null = 这一帧没有影子快照（D2 续跑）。
    /// </summary>
    internal sealed record GcdAttempt(
        long AtMs,
        long RecordedAtMs,
        uint ActionId,
        bool ReadyAtSubmit,
        string Window,
        string WindowAtLog,
        bool PlayerDead,
        bool HasTarget,
        bool TargetTargetable,
        long GcdRemainingAtFrame,
        long AnimationLockAtFrame,
        bool? ActionUsable,
        DecisionProbe? Probe);
}
