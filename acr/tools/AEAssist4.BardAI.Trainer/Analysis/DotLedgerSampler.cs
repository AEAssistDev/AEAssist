using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>世界侧的一次实例观察：某条 DoT 在某一刻换了一份快照（落地/刷新），或第一次被看见。</summary>
/// <param name="AtMs">观察到它的时刻（帧步长内，不晚于真实落地一帧）。</param>
/// <param name="StatusId">状态 id。</param>
/// <param name="RemainingMs">这一刻的剩余时长。</param>
/// <param name="MultiplierMilli">这一刻锁进快照的增伤倍率（千分比，模型的计价刻度）。</param>
/// <param name="MultiplierExact">同一倍率的原始 double：账平要用它跟世界的加权总和对到浮点噪声，而不是先量化再对。</param>
internal readonly record struct DotLedgerSample(
    long AtMs,
    uint StatusId,
    long RemainingMs,
    int MultiplierMilli,
    double MultiplierExact);

/// <summary>
/// 逐帧采样世界侧的只读事实：两条 DoT 的快照倍率与剩余时长、药水窗口。
/// <para>为什么不直接读策略的 <see cref="BardMechanics.PlanStatusBonus"/>：账平要拿**世界真正锁下的**倍率当基准，
/// 策略那份只在 lane 被问到时才刷新，可能停在一两秒之前。这里由 <c>BardEpisodeRunner.BeforeSettlement</c>
/// 每 100 ms 读一次世界，只在「换实例」或「倍率变了」时落一条，量很小。</para>
/// </summary>
internal sealed class DotLedgerSampler
{
    private readonly SimulatedCombatWorld _world;
    private readonly uint[] _statusIds;
    private readonly List<DotLedgerSample> _samples = [];
    private readonly List<(long FromMs, long UntilMs)> _potions = [];
    private readonly bool[] _present;
    private readonly long[] _lastRemainingMs;
    private readonly int[] _lastMultiplierMilli;
    private bool _potionOpen;
    private long _potionFromMs;

    /// <summary>构造。</summary>
    /// <param name="world">这一场的战斗世界（与 runner 里的是同一个）。</param>
    /// <param name="statusIds">要盯的 DoT 状态 id。</param>
    internal DotLedgerSampler(SimulatedCombatWorld world, params uint[] statusIds)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _statusIds = statusIds is { Length: > 0 } ? statusIds : throw new ArgumentException("need at least one status id", nameof(statusIds));
        _present = new bool[_statusIds.Length];
        _lastRemainingMs = new long[_statusIds.Length];
        _lastMultiplierMilli = new int[_statusIds.Length];
    }

    /// <summary>换实例的观察点（按时间顺序）。</summary>
    internal IReadOnlyList<DotLedgerSample> Samples => _samples;

    /// <summary>药水窗口（左闭右开；最后一段没结束时右端是 <see cref="long.MaxValue"/>）。</summary>
    internal IReadOnlyList<(long FromMs, long UntilMs)> Potions => _potions;

    /// <summary>采了多少帧（用来核对步长）。</summary>
    internal int Steps { get; private set; }

    /// <summary>在一帧结算之前采一次；世界时间就是 <paramref name="atMs"/>。</summary>
    internal void Sample(long atMs)
    {
        Steps++;

        var targetObjectId = _world.CurrentTargetObjectId is { } target ? (uint)target : 0u;
        for (var index = 0; index < _statusIds.Length; index++)
        {
            var statusId = _statusIds[index];
            if (targetObjectId == 0
                || !_world.TryGetStatus(statusId, targetObjectId, out var remainingMs)
                || !_world.TryGetStatusSnapshotMultiplier(statusId, targetObjectId, out var multiplier))
            {
                _present[index] = false;
                _lastRemainingMs[index] = 0;
                _lastMultiplierMilli[index] = 0;
                continue;
            }

            var multiplierMilli = ToMilli(multiplier);
            // 剩余时长每帧都在掉，所以只有「跳起来了」或「倍率变了」才是换实例（帧步长 100 ms，刷新间隔按 GCD 算）。
            var changed = !_present[index]
                          || remainingMs > _lastRemainingMs[index]
                          || multiplierMilli != _lastMultiplierMilli[index];
            if (changed)
                _samples.Add(new DotLedgerSample(atMs, statusId, remainingMs, multiplierMilli, multiplier));

            _present[index] = true;
            _lastRemainingMs[index] = remainingMs;
            _lastMultiplierMilli[index] = multiplierMilli;
        }

        var potionUp = _world.TryGetStatus(BardStatusIds.Potion, (uint)_world.Player.ObjectId, out var potionRemainingMs)
                       && potionRemainingMs > 0;
        if (potionUp && !_potionOpen)
        {
            _potionOpen = true;
            _potionFromMs = atMs;
        }
        else if (!potionUp && _potionOpen)
        {
            _potionOpen = false;
            _potions.Add((_potionFromMs, atMs));
        }
    }

    /// <summary>收尾：把还开着的药水窗口和还没闭合的观察点收干净（结算之后调用）。</summary>
    /// <param name="untilMs">这一场的末端世界时刻。</param>
    internal void Close(long untilMs)
    {
        if (_potionOpen)
        {
            _potionOpen = false;
            _potions.Add((_potionFromMs, untilMs));
        }
    }

    /// <summary>某个时刻是否吃着药水（用于把药水乘子钉在落地那一刻）。</summary>
    internal bool PotionHeldAt(long atMs)
    {
        for (var index = 0; index < _potions.Count; index++)
        {
            var (fromMs, untilMs) = _potions[index];
            if (atMs >= fromMs && atMs < untilMs)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 落地时刻为 <paramref name="landedAtMs"/> 的那条实例在世界侧锁下的倍率。
    /// <para>取「不早于落地时刻的第一条观察」：帧步长 100 ms、GCD 2.5 s，两次换实例不可能落在同一帧里，
    /// 所以这条观察一定属于这一发。剩余时长对不上时（理论上的边界情形）继续往后找。</para>
    /// </summary>
    /// <param name="statusId">状态 id。</param>
    /// <param name="landedAtMs">落地时刻（来自 <c>StatusTimeline</c>，与世界钟同一时基）。</param>
    /// <param name="stepToleranceMs">剩余时长的容差（一帧）。</param>
    /// <param name="multiplierMilli">世界锁下的倍率（千分比）。</param>
    /// <param name="multiplierExact">世界锁下的倍率（原始 double）。</param>
    internal bool TryGetSnapshotMultiplier(
        uint statusId,
        long landedAtMs,
        long stepToleranceMs,
        out int multiplierMilli,
        out double multiplierExact)
    {
        for (var index = 0; index < _samples.Count; index++)
        {
            var sample = _samples[index];
            if (sample.StatusId != statusId || sample.AtMs < landedAtMs)
                continue;

            // 这一发落地时的剩余时长 = 满级时长 − 已经过去的时间；对不上说明它属于下一发。
            var expectedRemainingMs = landedAtMs + BardJobFacts.DotDurationMs - sample.AtMs;
            if (Math.Abs(sample.RemainingMs - expectedRemainingMs) > stepToleranceMs)
                continue;

            multiplierMilli = sample.MultiplierMilli;
            multiplierExact = sample.MultiplierExact;
            return true;
        }

        multiplierMilli = 0;
        multiplierExact = 0;
        return false;
    }

    private static int ToMilli(double multiplier) =>
        (int)Math.Round(multiplier * BardRewardModel.MilliScale, MidpointRounding.AwayFromZero);
}
