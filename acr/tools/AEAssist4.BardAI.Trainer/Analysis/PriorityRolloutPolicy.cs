using System.Diagnostics;
using System.Globalization;
using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 只在本命令里用的 receding-horizon 策略：每个决策点拿**当帧真实投影状态**重解，不查固定的计划表。
///
/// <para>
/// 做法：把当帧量谱与状态剩余搬进 <see cref="PriorityModel"/>（<see cref="PriorityModel.Restore"/>），
/// 对当帧每个候选动作各走一遍前向 rollout（默认 8 个 GCD，可用 <c>--horizon=</c> 调），
/// 取模型期望伤害最大的那个；前向里只允许模型已建模的机制（proc 脚本、复唱组、DoT、buff、队伍窗），
/// 且只能从当前状态出发。
/// </para>
/// <para>
/// **两条车道**（<c>--rollout-lanes=</c>）：
/// <see cref="PriorityRolloutLanes.Gcd"/>（默认）只重解 GCD，oGCD 车道直接退回宿主贪心；
/// <see cref="PriorityRolloutLanes.GcdAndOgcd"/> 才把能力技纳进来——GCD 前向里的每一拍按模型边际分补 oGCD，
/// oGCD 车道本身也对每个候选重解（含切歌），并逐决策点记账。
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

    // 一拍最多织几发：与生产上限同值（`BardResolver.MaxWeavesPerCycle`）。
    private const int MaxWeaveSlots = 2;

    private static readonly uint[] DamageOgcds = [7404, 3558, 36975, 3562];

    private readonly PriorityModel _template;
    private readonly IPolicyProvider _fallback;
    private readonly PriorityRolloutOptions _options;
    private readonly Dictionary<uint, SimulatedActionSpec> _specs = new();
    private readonly long _gcdMs;
    private readonly PriorityRolloutLanes _lanes;

    // Gcd+Ogcd 档的前向 weave 候选：模型动作表里的直伤 oGCD，按威力降序、id 升序（确定性）。
    private readonly uint[] _weaveActions;

    private readonly Dictionary<uint, long> _readyAt = new();
    private readonly Dictionary<uint, long> _recastGroup = new();

    private double _rolloutMs;
    private int _rollouts;
    private int _marginProbes;

    /// <summary>构造：模板模型提供事实表与口径，每次决策只 fork 不共享可变状态。</summary>
    /// <param name="template">已装好口径与事实表的模型。</param>
    /// <param name="options">前瞻配置（horizon / beam 宽 / 每层分支数 / 参与重解的车道）。</param>
    /// <param name="fallback">oGCD 车道与取不到候选时的兜底策略（宿主自己的贪心）。</param>
    /// <param name="gcdMs">GCD 长度（决定前向的时间轴）。</param>
    public PriorityRolloutPolicy(PriorityModel template, PriorityRolloutOptions options, IPolicyProvider fallback, long gcdMs)
    {
        _template = template;
        _options = options;
        _fallback = fallback;
        _gcdMs = Math.Max(500, gcdMs);
        _lanes = options.Lanes;

        foreach (var spec in template.Actions)
        {
            _specs[spec.ActionId] = spec;
            if (spec.RecastGroup is { } group)
                _recastGroup[spec.ActionId] = group;
        }

        _weaveActions = _lanes == PriorityRolloutLanes.GcdAndOgcd ? BuildWeaveActions(template) : [];
    }

    /// <summary>GCD 车道的决策数。</summary>
    public int GcdDecisions { get; private set; }

    /// <summary>实际被问到的候选总数（平均候选数 = 它 / GCD 车道决策数）。</summary>
    public int CandidatesOffered { get; private set; }

    /// <summary>
    /// oGCD 车道"有候选可问、却没交出自己的答案"的次数（模型缺动作 / 生产贪心判这一帧不该织）。
    /// 候选为空与容量门拒绝是**车道入口**就退出，不计在这里（见 <see cref="OgcdEmptyCandidates"/>、
    /// <see cref="OgcdCapacityRejections"/>），这样一个字段在两种车道档里只有一种含义。
    /// </summary>
    public int OgcdFallbacks { get; private set; }

    /// <summary>重解结果与贪心选择不同的次数。</summary>
    public int ChangedFromGreedy { get; private set; }

    /// <summary>oGCD 车道的决策点（真的走到重解那一层）的条数。</summary>
    public int OgcdDecisions { get; private set; }

    /// <summary>oGCD 车道重解成功的条数（出了候选并交给世界）。</summary>
    public int OgcdResolved { get; private set; }

    /// <summary>oGCD 车道被容量门拒绝的次数（宿主报"这一格织不进去"）。</summary>
    public int OgcdCapacityRejections { get; private set; }

    /// <summary>oGCD 车道模型不认识候选动作（或全部不合法）的次数。</summary>
    public int OgcdResolveMisses { get; private set; }

    /// <summary>oGCD 车道里生产贪心判"这一帧不该织"（Gain ≤ 0 / 输入会被销毁）而照它退出的次数。</summary>
    public int OgcdGreedyDeclined { get; private set; }

    /// <summary>oGCD 车道重解结果与贪心不同的条数。</summary>
    public int OgcdChangedFromGreedy { get; private set; }

    /// <summary>oGCD 车道候选为空的次数。</summary>
    public int OgcdEmptyCandidates { get; private set; }

    /// <summary>oGCD 车道里当帧只剩 1 个 weave 槽的决策点数（证明容量门读的是宿主当帧读数，不是常量 2）。</summary>
    public int OgcdSingleSlotDecisions { get; private set; }

    /// <summary>按动作聚合的"模型后悔值"：换掉贪心的动作时模型认为多赚多少（负值不该出现）。</summary>
    public Dictionary<uint, (int Count, double Regret)> RegretByAction { get; } = new();

    /// <summary>逐决策点后悔值 ledger（只有 <see cref="PriorityRolloutLanes.GcdAndOgcd"/> 档才记账）。</summary>
    public PriorityRegretLedger Ledger { get; } = new();

    /// <summary>算力账：前向调用次数、weave 边际探针次数、决策点数、累计耗时（耗时只进控制台）。</summary>
    public PriorityRolloutCost Cost => new(_rollouts, _marginProbes, GcdDecisions + OgcdDecisions, _rolloutMs);

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        if (lane == PlanActionKind.Ogcd && _lanes == PriorityRolloutLanes.GcdAndOgcd)
            return TrySelectOgcd(in state, candidates, in weave, out choice);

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
        var firstWeaves = FirstBeatWeaves(in state, in weave);

        var bestIndex = 0;
        var bestScore = double.NegativeInfinity;
        Span<double> scores = candidates.Length <= 16 ? stackalloc double[candidates.Length] : new double[candidates.Length];

        for (var index = 0; index < candidates.Length; index++)
        {
            scores[index] = Score(baseline, (uint)candidates[index].Action.ActionId, seed.AtMs, firstWeaves);
            if (scores[index] > bestScore + 1e-9)
            {
                bestScore = scores[index];
                bestIndex = index;
            }
        }

        choice = candidates[bestIndex];

        // 贪心这一手也要用同一把模型尺重算：不能拿生产给的 `ExpectedGain` 混进来（那是另一套口径）。
        // 贪心没选出动作、或它选的动作在模型里拿不到分时，贪心侧记 NaN（不可评），不拿重解的分顶替。
        var greedyKnown = _fallback.TrySelect(in state, candidates, lane, in weave, out var greedy);
        var greedyId = 0u;
        var greedyExpected = double.NaN;
        if (greedyKnown)
        {
            var greedyIndex = IndexOfCandidate(candidates, (uint)greedy.Action.ActionId);
            if (greedyIndex >= 0 && !double.IsNegativeInfinity(scores[greedyIndex]))
            {
                greedyId = (uint)greedy.Action.ActionId;
                greedyExpected = scores[greedyIndex];
            }
            else
            {
                // 贪心出手了，但模型给不出分：动作 id 照记，期望留 NaN 让 ledger 标"不可评"。
                greedyId = (uint)greedy.Action.ActionId;
            }
        }

        // 每一个 GCD 决策点都记一条；两侧都有模型分才算可评（regret 才进统计）。
        var bestExpected = double.IsNegativeInfinity(bestScore) ? double.NaN : bestScore;
        RecordDecision(seed.AtMs, "gcd", baseline, greedyId, (uint)choice.Action.ActionId, greedyExpected, bestExpected);

        if (!greedyKnown || greedy.Action.ActionId == choice.Action.ActionId)
            return true;

        ChangedFromGreedy++;

        // 贪心动作不可评时没有可比的差值，不进按动作聚合的那张表。
        if (double.IsNaN(greedyExpected))
            return true;

        var regret = bestExpected - greedyExpected;
        var current = RegretByAction.TryGetValue((uint)choice.Action.ActionId, out var existing) ? existing : default;
        RegretByAction[(uint)choice.Action.ActionId] = (current.Count + 1, current.Regret + regret);

        return true;
    }

    // oGCD 车道重解：每个候选"本拍只放它、其余按 horizon 续打"各打一次模型分，取最大。
    private bool TrySelectOgcd(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        choice = default;

        // 容量门：宿主报过"这一格还能织几发"才用它。回放侧传给策略的 `weave` 是 default
        // （`RoutineHost` 只把状态投影过去），0 在那里等于"没报"，不能读成"织不进去"。
        var slots = state.WeaveCapacityKnown ? state.WeaveSlotsAvailable : Math.Max(1, weave.RemainingOgcds);
        if (candidates.Length == 0 || slots <= 0)
        {
            // 车道入口就退出（空候选 / 宿主说这一格织不进去）：这不是"重解失败"，单列计数。
            if (candidates.Length == 0)
                OgcdEmptyCandidates++;
            if (slots <= 0)
                OgcdCapacityRejections++;
            return _fallback.TrySelect(in state, candidates, PlanActionKind.Ogcd, in weave, out choice);
        }

        // 贪心先出手：它的分也要用同一把模型尺重算，不能混进生产给的 `ExpectedGain`。
        // 生产判"这一帧不织"（Gain ≤ 0 / 输入会被销毁）时研究路径不覆盖这条语义——那一帧没有
        // 可比的模型基线，重解也就没有意义。这一支照退兜底（false = 不提交），条数单列。
        if (!_fallback.TrySelect(in state, candidates, PlanActionKind.Ogcd, in weave, out var greedy))
        {
            OgcdFallbacks++;
            OgcdGreedyDeclined++;
            choice = default;
            return false;
        }

        OgcdDecisions++;

        var seed = SeedOf(in state);
        var baseline = _template.Fork();
        baseline.Restore(seed);
        var nextGcdAtMs = NextGcdAtMs(in state, seed.AtMs);
        var firstWeaves = Math.Min(MaxWeaveSlots, slots);
        if (firstWeaves == 1)
            OgcdSingleSlotDecisions++;

        var bestIndex = -1;
        var bestScore = double.NegativeInfinity;
        Span<double> scores = candidates.Length <= 16 ? stackalloc double[candidates.Length] : new double[candidates.Length];
        for (var index = 0; index < candidates.Length; index++)
        {
            var score = ScoreOgcd(baseline, (uint)candidates[index].Action.ActionId, seed.AtMs, nextGcdAtMs, firstWeaves);
            scores[index] = score;
            if (double.IsNegativeInfinity(score))
                continue;

            if (score > bestScore + 1e-9)
            {
                bestScore = score;
                bestIndex = index;
            }
        }

        // 贪心总是已经出手了（上一支已经返回 false 的情况不走到这里）；只是它选的动作未必拿得到分。
        var greedyId = (uint)greedy.Action.ActionId;
        var greedyIndex = IndexOfCandidate(candidates, greedyId);
        var greedyScored = greedyIndex >= 0 && !double.IsNegativeInfinity(scores[greedyIndex]);
        var greedyExpected = greedyScored ? scores[greedyIndex] : double.NaN;

        if (bestIndex < 0)
        {
            // 候选一个都过不了模型的门（缺动作 / 前条件不成立）：保持稳健性，退兜底。
            // 这一帧没有任何可比的模型打分，不入账，条数单列。
            OgcdFallbacks++;
            OgcdResolveMisses++;
            choice = default;
            return _fallback.TrySelect(in state, candidates, PlanActionKind.Ogcd, in weave, out choice);
        }

        choice = candidates[bestIndex];
        OgcdResolved++;

        // 贪心动作不可评时贪心侧记 NaN（ledger 标"不可评"、不进 regret 均值），不拿重解的分顶替。
        RecordDecision(
            seed.AtMs,
            "ogcd",
            baseline,
            greedyId,
            (uint)choice.Action.ActionId,
            greedyExpected,
            bestScore);

        if (greedyId != (uint)choice.Action.ActionId)
            OgcdChangedFromGreedy++;

        return true;
    }

    // 把一条候选动作扔进模型，再按配置把剩余 horizon 走完，返回"总期望伤害 + 期末 DoT 存量"的增量口径评分。
    // <paramref name="firstWeaves"/> 是**首拍**（这一格）还剩几个 weave 槽：宿主报过容量才用它。
    private double Score(PriorityModel baseline, uint actionId, long atMs, int firstWeaves)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var value = ScoreCore(baseline, actionId, atMs, firstWeaves);
        _rolloutMs += Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
        _rollouts++;
        return value;
    }

    private double ScoreCore(PriorityModel baseline, uint actionId, long atMs, int firstWeaves)
    {
        var model = baseline.Fork();
        var horizonEndMs = atMs + (_gcdMs * _options.Horizon);
        var ready = Readiness(in model);

        Play(model, actionId, atMs, ready);

        // 同一拍内把当帧剩余的 weave 槽也走掉：这才是"这一格除了 GCD 还能织什么"。
        // 默认档不走这里（那一档的前向只用固定四条直伤 oGCD）。
        if (_lanes == PriorityRolloutLanes.GcdAndOgcd)
            WeaveByModel(model, atMs, ready, firstWeaves);

        if (_options.BeamWidth <= 1)
        {
            GreedyContinue(model, atMs + _gcdMs, horizonEndMs, ready);
            return Score(model, horizonEndMs);
        }

        var best = BeamContinue(model, atMs + _gcdMs, horizonEndMs, ready);
        return Score(best, horizonEndMs);
    }

    // oGCD 车道的评分：本拍只放这一发，下一拍 GCD 起按同样配置续打到 horizon 末尾。
    private double ScoreOgcd(PriorityModel baseline, uint actionId, long atMs, long nextGcdAtMs, int firstWeaves)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var value = ScoreOgcdCore(baseline, actionId, atMs, nextGcdAtMs, firstWeaves);
        _rolloutMs += Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
        _rollouts++;
        return value;
    }

    private double ScoreOgcdCore(PriorityModel baseline, uint actionId, long atMs, long nextGcdAtMs, int firstWeaves)
    {
        if (!_specs.ContainsKey(actionId))
            return double.NegativeInfinity;

        var model = baseline.Fork();
        var horizonEndMs = atMs + (_gcdMs * _options.Horizon);
        var ready = Readiness(in model);

        if (!IsLegal(model, actionId, atMs, ready))
            return double.NegativeInfinity;

        Play(model, actionId, atMs, ready);

        var continueAtMs = Math.Max(nextGcdAtMs, atMs + 1);

        // 本拍剩下的槽还够织别的就接着织（放了一发就少一个槽；0 槽 = 这一格已排满）。
        var remaining = Math.Max(0, firstWeaves - 1);
        if (remaining > 0)
            WeaveByModel(model, atMs, ready, remaining);

        if (_options.BeamWidth <= 1)
        {
            GreedyContinue(model, continueAtMs, horizonEndMs, ready);
            return Score(model, horizonEndMs);
        }

        var best = BeamContinue(model, continueAtMs, horizonEndMs, ready);
        return Score(best, horizonEndMs);
    }

    private static double Score(PriorityModel model, long horizonEndMs) =>
        model.TotalAccumulated + model.DotStockUntil(horizonEndMs);

    // 贪心续打：每拍按"眼下最值的一条"往下走，不回溯。
    // 首拍（决策那一格）的容量已在 `ScoreCore` 里用完；这里的后续拍按每拍 2 发近似（见报告口径）。
    private void GreedyContinue(PriorityModel model, long atMs, long horizonEndMs, Dictionary<uint, long> ready, bool weaves = true)
    {
        for (var at = atMs; at < horizonEndMs; at += _gcdMs)
        {
            model.GrantSongProcs(at);
            var action = ChooseGcd(model, at, ready);
            if (action != 0)
                Play(model, action, at, ready);

            if (weaves)
                Weave(model, at, ready);
        }
    }

    // beam 续打：每一拍保留若干条序列，取到 horizon 末尾评分最高的那条继续。
    private PriorityModel BeamContinue(
        PriorityModel model,
        long atMs,
        long horizonEndMs,
        Dictionary<uint, long> ready,
        bool weaves = true)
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
                    if (weaves)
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
        if (_lanes == PriorityRolloutLanes.GcdAndOgcd)
        {
            WeaveByModel(model, atMs, ready, MaxWeaveSlots);
            return;
        }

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

    // Gcd+Ogcd 档前向的 weave：在给定的槽数内按"模型边际期望"贪心选，候选来自模型自己的动作表。
    // `slots` 是这一拍真正剩几个槽：决策那一格用宿主报的容量，续打的后续拍按 2 近似。
    private void WeaveByModel(PriorityModel model, long atMs, Dictionary<uint, long> ready, int slots)
    {
        for (var slot = 0; slot < slots; slot++)
        {
            var bestAction = 0u;
            var bestGain = 0d;
            for (var index = 0; index < _weaveActions.Length; index++)
            {
                var action = _weaveActions[index];
                if (!IsLegal(model, action, atMs, ready))
                    continue;

                var gain = Marginal(model, action, atMs, ready);
                if (gain > bestGain + 1e-9)
                {
                    bestGain = gain;
                    bestAction = action;
                }
            }

            if (bestAction == 0)
                break;

            Play(model, bestAction, atMs, ready);
        }
    }

    // 单发 oGCD 的边际期望：把它落进一份 fork，看模型当刻的累计值涨多少。
    private double Marginal(PriorityModel model, uint actionId, long atMs, Dictionary<uint, long> ready)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var probe = model.Fork();
        var probeReady = new Dictionary<uint, long>(ready);
        Play(probe, actionId, atMs, probeReady);
        var gain = Score(probe, atMs) - Score(model, atMs);
        _rolloutMs += Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
        _marginProbes++;
        return gain;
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

    // ── 记账用的小工具 ──────────────────────────────────────────────

    // 下一个 GCD 就绪时刻；读数未知时按一拍算（比"当刻就绪"保守，不会让前向原地空转）。
    private long NextGcdAtMs(in PlannerState state, long atMs) =>
        state.GcdRemainingUnknown ? atMs + _gcdMs : Math.Max(atMs + 1, state.NextGcdAtMs);

    // 决策那一格还剩几个 weave 槽：宿主报过容量就用它，没报才退回传进来的容量事实。
    // 上限与生产同值（每拍 2 发）；0 表示这一格已经排满，前向不得再补 oGCD。
    private static int FirstBeatWeaves(in PlannerState state, in WeaveCapacityFact weave)
    {
        var slots = state.WeaveCapacityKnown ? state.WeaveSlotsAvailable : weave.RemainingOgcds;
        return Math.Min(MaxWeaveSlots, Math.Max(0, slots));
    }

    private static int IndexOfCandidate(ReadOnlySpan<GreedyCandidate> candidates, uint actionId)
    {
        for (var index = 0; index < candidates.Length; index++)
        {
            if ((uint)candidates[index].Action.ActionId == actionId)
                return index;
        }

        return -1;
    }

    private static double ScoreOfCandidate(ReadOnlySpan<GreedyCandidate> candidates, ReadOnlySpan<double> scores, uint actionId, double fallbackScore)
    {
        var index = IndexOfCandidate(candidates, actionId);
        if (index < 0)
            return fallbackScore;

        var score = scores[index];
        return double.IsNegativeInfinity(score) ? fallbackScore : score;
    }

    // 记一个决策点：只有 Gcd+Ogcd 档才记账，所以默认档的报告逐字节不变。
    private void RecordDecision(
        long atMs,
        string lane,
        PriorityModel baseline,
        uint greedyActionId,
        uint bestActionId,
        double greedyExpected,
        double bestExpected)
    {
        if (_lanes != PriorityRolloutLanes.GcdAndOgcd)
            return;

        var family = FamilyOf(bestActionId != 0 ? bestActionId : greedyActionId);
        var party = _template.Profile.Party;
        var phase = PriorityRegretPhase.Of(in party, atMs, baseline.GaugeState.ActiveSong);
        Ledger.Add(new PriorityRegretEntry(
            atMs,
            lane,
            family,
            phase,
            greedyActionId,
            ActionKeyOf(greedyActionId),
            bestActionId,
            ActionKeyOf(bestActionId),
            greedyExpected,
            bestExpected));
    }

    // 动作族只能从动作规格的结构判（技能表没有"族"字段）：切歌 → song，挂 DoT → dot，只挂 buff → buff。
    private string FamilyOf(uint actionId)
    {
        if (actionId == 0)
            return "none";
        if (!_specs.TryGetValue(actionId, out var spec))
            return "unknown";

        if (spec.GaugeEffects is { } effects)
        {
            for (var index = 0; index < effects.Count; index++)
            {
                var effect = effects[index];
                if (effect.Kind == SimulatedGaugeEffectKind.Set && effect.DurationMs > 0)
                    return "song";
            }
        }

        if (spec.AppliedStatuses is { } statuses)
        {
            var buff = false;
            for (var index = 0; index < statuses.Count; index++)
            {
                var status = statuses[index];
                if (status.Potency > 0 && status.Side == SimulatedStatusSide.Target)
                    return "dot";
                if (status.Potency <= 0)
                    buff = true;
            }

            if (buff)
                return "buff";
        }

        return "damage";
    }

    private static string ActionKeyOf(uint actionId)
    {
        if (actionId == 0)
            return "idle";
        return BardActionTable.TryGetBardActionKey(actionId, out var name)
            ? name
            : string.Create(CultureInfo.InvariantCulture, $"action:{actionId}");
    }

    // 前向 weave 的候选：模型动作表里的直伤 oGCD（切歌 / 纯 buff 的边际在截断视野里约为 0，
    // 留给 oGCD 车道的重解去评），按威力降序、id 升序，保确定性。
    private static uint[] BuildWeaveActions(PriorityModel template)
    {
        var list = new List<SimulatedActionSpec>(8);
        foreach (var spec in template.Actions)
        {
            if (spec.Kind != SimulatedActionKind.Ogcd || spec.Potency <= 0f)
                continue;
            list.Add(spec);
        }

        list.Sort(static (left, right) =>
        {
            var byPotency = right.Potency.CompareTo(left.Potency);
            return byPotency != 0 ? byPotency : left.ActionId.CompareTo(right.ActionId);
        });

        var actions = new uint[list.Count];
        for (var index = 0; index < list.Count; index++)
            actions[index] = list[index].ActionId;
        return actions;
    }
}
