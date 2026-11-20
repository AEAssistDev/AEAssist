using System.Globalization;
using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 只在本命令里用的 receding-horizon 策略：每个 GCD 决策点拿**当帧真实投影状态**重解，不查冻结的计划表。
///
/// <para>
/// 做法：把当帧量谱与状态剩余搬进 <see cref="PriorityModel"/>（<see cref="PriorityModel.Restore"/>），
/// 对当帧每个候选动作各走一遍前向 rollout（默认 8 个 GCD，可用 <c>--horizon=</c> 调），
/// 取模型期望伤害最大的那个；前向里只允许模型已建模的机制（proc 脚本、复唱组、DoT、buff、队伍窗），
/// 且只能从当前状态出发。oGCD 车道不参与重解，直接退回宿主贪心——模型对 weave 容量与复唱组的表达还不够细，
/// 让它去排 weave 只会把已经正确的补位打乱。
/// </para>
/// </summary>
internal sealed class PriorityRolloutPolicy : IPolicyProvider
{
    private const uint CausticStatusId = 1200;
    private const uint StormbiteStatusId = 1201;
    private const uint HawksEyeStatusId = 3861;
    private const uint BarrageStatusId = 128;
    private const uint BlastReadyStatusId = 2692;
    private const uint ResonantStatusId = 3862;
    private const uint RadiantStatusId = 3863;

    private static readonly uint[] DamageOgcds = [7404, 3558, 36975, 3562];

    private readonly PriorityModel _template;
    private readonly IPolicyProvider _fallback;
    private readonly PriorityRolloutOptions _options;
    private readonly Dictionary<uint, SimulatedActionSpec> _specs = new();
    private readonly long _gcdMs;

    private readonly Dictionary<uint, long> _readyAt = new();
    private readonly Dictionary<uint, long> _recastGroup = new();

    /// <summary>构造：模板模型提供事实表与口径，每次决策只 fork 不共享可变状态。</summary>
    /// <param name="template">已装好口径与事实表的模型。</param>
    /// <param name="options">前瞻配置（horizon / beam 宽 / 每层分支数）。</param>
    /// <param name="fallback">oGCD 车道与取不到候选时的兜底策略（宿主自己的贪心）。</param>
    /// <param name="gcdMs">GCD 长度（决定前向的时间轴）。</param>
    public PriorityRolloutPolicy(PriorityModel template, PriorityRolloutOptions options, IPolicyProvider fallback, long gcdMs)
    {
        _template = template;
        _options = options;
        _fallback = fallback;
        _gcdMs = Math.Max(500, gcdMs);

        foreach (var spec in template.Actions)
        {
            _specs[spec.ActionId] = spec;
            if (spec.RecastGroup is { } group)
                _recastGroup[spec.ActionId] = group;
        }
    }

    /// <summary>GCD 车道的决策数。</summary>
    public int GcdDecisions { get; private set; }

    /// <summary>实际被问到的候选总数（平均候选数 = 它 / GCD 车道决策数）。</summary>
    public int CandidatesOffered { get; private set; }

    /// <summary>oGCD 车道退回贪心的次数。</summary>
    public int OgcdFallbacks { get; private set; }

    /// <summary>重解结果与贪心选择不同的次数。</summary>
    public int ChangedFromGreedy { get; private set; }

    /// <summary>按动作聚合的"模型后悔值"：换掉贪心的动作时模型认为多赚多少（负值不该出现）。</summary>
    public Dictionary<uint, (int Count, double Regret)> RegretByAction { get; } = new();

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        if (lane != PlanActionKind.Gcd || candidates.Length == 0)
        {
            if (lane == PlanActionKind.Ogcd && candidates.Length > 0)
                OgcdFallbacks++;
            return _fallback.TrySelect(in state, candidates, lane, in weave, out choice);
        }

        GcdDecisions++;
        CandidatesOffered += candidates.Length;

        var seed = SeedOf(in state);
        var baseline = _template.Fork();
        baseline.Restore(seed);

        var bestIndex = 0;
        var bestScore = double.NegativeInfinity;
        Span<double> scores = candidates.Length <= 16 ? stackalloc double[candidates.Length] : new double[candidates.Length];

        for (var index = 0; index < candidates.Length; index++)
        {
            scores[index] = Score(baseline, (uint)candidates[index].Action.ActionId, seed.AtMs);
            if (scores[index] > bestScore + 1e-9)
            {
                bestScore = scores[index];
                bestIndex = index;
            }
        }

        choice = candidates[bestIndex];



        // 贪心的选择只用来记后悔值：重解说到底改了什么，改得值不值。
        if (!_fallback.TrySelect(in state, candidates, lane, in weave, out var greedy))
            return true;

        if (greedy.Action.ActionId == choice.Action.ActionId)
            return true;


        ChangedFromGreedy++;
        for (var index = 0; index < candidates.Length; index++)
        {
            if (candidates[index].Action.ActionId != greedy.Action.ActionId)
                continue;

            var regret = bestScore - scores[index];
            var current = RegretByAction.TryGetValue((uint)choice.Action.ActionId, out var existing) ? existing : default;
            RegretByAction[(uint)choice.Action.ActionId] = (current.Count + 1, current.Regret + regret);
            break;
        }

        return true;
    }

    // 把一条候选动作扔进模型，再按配置把剩余 horizon 走完，返回"总期望伤害 + 期末 DoT 存量"的增量口径评分。
    private double Score(PriorityModel baseline, uint actionId, long atMs)
    {
        var model = baseline.Fork();
        var horizonEndMs = atMs + (_gcdMs * _options.Horizon);
        var ready = Readiness(in model);

        Play(model, actionId, atMs, ready);

        if (_options.BeamWidth <= 1)
        {
            GreedyContinue(model, atMs + _gcdMs, horizonEndMs, ready);
            return Score(model, horizonEndMs);
        }

        var best = BeamContinue(model, atMs + _gcdMs, horizonEndMs, ready);
        return Score(best, horizonEndMs);
    }

    private static double Score(PriorityModel model, long horizonEndMs) =>
        model.TotalAccumulated + model.DotStockUntil(horizonEndMs);

    // 贪心续打：每拍按"眼下最值的一条"往下走，不回溯。
    private void GreedyContinue(PriorityModel model, long atMs, long horizonEndMs, Dictionary<uint, long> ready)
    {
        for (var at = atMs; at < horizonEndMs; at += _gcdMs)
        {
            model.GrantSongProcs(at);
            var action = ChooseGcd(model, at, ready);
            if (action != 0)
                Play(model, action, at, ready);

            Weave(model, at, ready);
        }
    }

    // beam 续打：每一拍保留若干条序列，取到 horizon 末尾评分最高的那条继续。
    private PriorityModel BeamContinue(PriorityModel model, long atMs, long horizonEndMs, Dictionary<uint, long> ready)
    {
        var beam = new List<(PriorityModel Model, Dictionary<uint, long> Ready)> { (model, ready) };
        for (var at = atMs; at < horizonEndMs; at += _gcdMs)
        {
            var next = new List<(PriorityModel Model, Dictionary<uint, long> Ready)>(beam.Count * _options.BranchCount);
            for (var index = 0; index < beam.Count; index++)
            {
                var node = beam[index].Model;
                node.GrantSongProcs(at);
                var branches = Shortlist(node, at, beam[index].Ready);
                for (var branch = 0; branch < branches.Count; branch++)
                {
                    var child = node.Fork();
                    var childReady = new Dictionary<uint, long>(beam[index].Ready);
                    Play(child, branches[branch], at, childReady);
                    Weave(child, at, childReady);
                    next.Add((child, childReady));
                }
            }

            if (next.Count == 0)
                break;

            next.Sort((left, right) => Score(right.Model, horizonEndMs).CompareTo(Score(left.Model, horizonEndMs)));
            if (next.Count > _options.BeamWidth)
                next.RemoveRange(_options.BeamWidth, next.Count - _options.BeamWidth);
            beam = next;
        }

        return beam[0].Model;
    }

    // 续打的候选短名单：按局面规则给出"眼下值得打"的几条，beam 只在这几条里分支。
    private List<uint> Shortlist(PriorityModel model, long atMs, Dictionary<uint, long> ready)
    {
        var list = new List<uint>(4);
        var first = ChooseGcd(model, atMs, ready);
        if (first != 0)
            list.Add(first);

        foreach (var candidate in new uint[] { 16495, 16496, 3560, 7409 })
        {
            if (list.Count >= _options.BranchCount)
                break;
            if (list.Contains(candidate))
                continue;
            if (!IsLegal(model, candidate, atMs, ready))
                continue;
            list.Add(candidate);
        }

        return list;
    }

    private uint ChooseGcd(PriorityModel model, long atMs, Dictionary<uint, long> ready)
    {
        var caustic = model.StatusRemainingAt(CausticStatusId);
        var storm = model.StatusRemainingAt(StormbiteStatusId);

        // 铁颚箭只在两条 DoT 都还活着、且至少有一条快断时才值得：它是 refreshOnly，
        // 只要有一条已经掉档（超过宽限），这一发就只是 100 威力的废 GCD。
        if (caustic > 0 && storm > 0 && Math.Min(caustic, storm) <= 6_000 && IsLegal(model, 3560, atMs, ready))
            return 3560;
        if (caustic <= 6_000 && IsLegal(model, 7406, atMs, ready))
            return 7406;
        if (storm <= 6_000 && IsLegal(model, 7407, atMs, ready))
            return 7407;
        if (model.OwnsStatus(BlastReadyStatusId) && IsLegal(model, 25784, atMs, ready))
            return 25784;
        if (IsLegal(model, 16496, atMs, ready))
            return 16496;
        if (IsLegal(model, 7409, atMs, ready))
            return 7409;
        if (model.OwnsStatus(RadiantStatusId) && IsLegal(model, 36977, atMs, ready))
            return 36977;
        if (model.OwnsStatus(ResonantStatusId) && IsLegal(model, 36976, atMs, ready))
            return 36976;
        return IsLegal(model, 16495, atMs, ready) ? 16495u : 0u;
    }

    private void Weave(PriorityModel model, long atMs, Dictionary<uint, long> ready)
    {
        var slots = 0;
        for (var index = 0; index < DamageOgcds.Length && slots < 2; index++)
        {
            var action = DamageOgcds[index];
            if (!IsLegal(model, action, atMs, ready))
                continue;
            Play(model, action, atMs, ready);
            slots++;
        }
    }

    private bool IsLegal(PriorityModel model, uint actionId, long atMs, Dictionary<uint, long> ready)
    {
        if (!_specs.TryGetValue(actionId, out var spec))
            return false;
        if (ready.TryGetValue(actionId, out var readyAt) && readyAt > atMs)
            return false;
        return model.PreconditionsMet(actionId);
    }

    // 落一条动作并更新复唱就绪时刻（复唱组共享：同组动作一起被推到同一刻）。
    private void Play(PriorityModel model, uint actionId, long atMs, Dictionary<uint, long> ready)
    {
        model.Step(new PriorityModelStep(atMs, actionId));
        if (!_specs.TryGetValue(actionId, out var spec))
            return;

        var readyAt = atMs + (long)spec.RecastMs;
        ready[actionId] = readyAt;
        if (_recastGroup.TryGetValue(actionId, out var group))
        {
            foreach (var pair in _recastGroup)
            {
                if (pair.Value == group)
                    ready[pair.Key] = Math.Max(ready.TryGetValue(pair.Key, out var existing) ? existing : 0, readyAt);
            }
        }
    }

    // 就绪时刻从当帧真实复唱组读数起步：rollout 不许假装技能已经转好。
    private Dictionary<uint, long> Readiness(in PriorityModel model)
    {
        var ready = new Dictionary<uint, long>(_specs.Count);
        foreach (var spec in _specs.Values)
        {
            var key = _recastGroup.TryGetValue(spec.ActionId, out var group) ? (int)group : (int)spec.ActionId;
            var remaining = _pendingRecast.TryGetValue(key, out var value) ? value : 0;
            ready[spec.ActionId] = model.CursorAtMs + Math.Max(0L, remaining);
        }

        return ready;
    }

    private readonly Dictionary<int, long> _pendingRecast = new();

    // 当帧读到的复唱剩余（由 Seed 一并写入）。
    internal void SeedRecasts(in PlannerState state)
    {
        _pendingRecast.Clear();
        for (var index = 0; index < state.RecastGroupCount; index++)
        {
            var group = state.RecastGroups[index];
            var remaining = group.NextChargeAtMs - state.NowMs;
            if (remaining > 0 && group.Charges >= 0)
                _pendingRecast[group.GroupKey] = remaining;
        }
    }

    // 当帧真实状态 -> 模型种子：量谱、歌、尾声、身上状态、目标 DoT 剩余，全部只读当帧。
    private PriorityModelSeed SeedOf(in PlannerState state)
    {
        SeedRecasts(in state);

        var song = state.TryGetGauge(PlanGaugeField.ActiveSong, out var activeSong) ? activeSong : 0;
        var soulVoice = state.TryGetGauge(PlanGaugeField.SoulVoice, out var voice) ? voice : 0;
        var repertoire = state.TryGetGauge(PlanGaugeField.Repertoire, out var stacks) ? stacks : 0;
        var songRemaining = state.TryGetGauge(PlanGaugeField.SongRemainingMs, out var remaining) ? remaining : 0;
        var coda = 0;
        if (state.TryGetGauge(PlanGaugeField.CodaMage, out var mage) && mage > 0)
            coda++;
        if (state.TryGetGauge(PlanGaugeField.CodaArmy, out var army) && army > 0)
            coda++;
        if (state.TryGetGauge(PlanGaugeField.CodaWanderer, out var wanderer) && wanderer > 0)
            coda++;

        var statuses = new List<PriorityModelSeedStatus>(16);
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsActiveAt(state.NowMs))
                continue;
            statuses.Add(new PriorityModelSeedStatus(
                slot.StatusId,
                Math.Max(0, slot.RemainingAtMs(state.NowMs)),
                Math.Max(1, (int)slot.Stacks),
                0));
        }

        // DoT 可能挂在任何一个敌对目标上（世界按最后一次施加的宿主判 refresh），
        // 所以按"所有目标里剩余最长的那一条"建状态：这代表"这类毒还挂着"，宿主细节 rollouts 不需要。
        var dotRemaining = new Dictionary<uint, long>(2);
        for (var enemyIndex = 0; enemyIndex < state.EnemyCount; enemyIndex++)
        {
            var enemy = state.Enemies[enemyIndex];
            if (!enemy.IsUsed)
                continue;

            for (var slotIndex = 0; slotIndex < PlanCapacity.EnemyStatusesPerEnemy; slotIndex++)
            {
                var slot = enemy.Statuses[slotIndex];
                if (!slot.IsActiveAt(state.NowMs))
                    continue;
                if (slot.StatusId is not (CausticStatusId or StormbiteStatusId))
                    continue;

                var remainingMs = Math.Max(0, slot.RemainingAtMs(state.NowMs));
                if (remainingMs > dotRemaining.GetValueOrDefault(slot.StatusId))
                    dotRemaining[slot.StatusId] = remainingMs;
            }
        }

        foreach (var pair in dotRemaining)
        {
            statuses.Add(new PriorityModelSeedStatus(
                pair.Key,
                pair.Value,
                1,
                pair.Key == CausticStatusId ? GeneratedFacts.CausticTickPotency : GeneratedFacts.StormTickPotency));
        }

        // 已用次数：鹰眼脚本按序号裁决，rollout 必须接着世界的序号走，否则会把"这一发有没有 proc"判反。
        var uses = new List<PriorityModelSeedUse>(_specs.Count);
        var weaponUses = 0;
        foreach (var spec in _specs.Values)
        {
            var count = state.ActionUseCountOf((int)spec.ActionId);
            if (count > 0)
                uses.Add(new PriorityModelSeedUse(spec.ActionId, count));
            if (spec.Kind == SimulatedActionKind.Gcd)
                weaponUses += Math.Max(0, count);
        }

        return new PriorityModelSeed(
            state.NowMs,
            soulVoice,
            repertoire,
            (BardSong)song,
            Math.Max(0, songRemaining),
            coda,
            statuses,
            uses,
            weaponUses);
    }
}
