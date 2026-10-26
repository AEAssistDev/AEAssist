using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 把 <see cref="BardPolicy"/> 包成调度器认识的 rotation 回调面。**生产包用的是同一个
/// <see cref="BardPolicy"/>**，两份接线都只有一个 resolver per lane，所以训练与模拟器跑的是同一套决策。
///
/// 起手 plan（P8 起）：生产装配里 `BardAiRotationEntry` 会声明 `BardAiPlans.Build()` 的整族 plan，
/// 并由 Always lane 的 `opener` 规则在倒计时/开打 3 秒内请求。训练器以前**没有这一段**——
/// 于是权重是在"第 1 个 GCD 就由策略全权排"的世界里学的，而线上前十几拍由固定序列接管：
/// 训练与交付是两个局面。这个类现在把同一份 plan 声明出来（`Plans` + `AdvancePlan`），
/// 由 `openerPlanKey` 决定这一场用哪一套（null = 不请求，起手也交给策略）。
///
/// 训练跑道没有倒计时（世界从 0 开始、GCD 铺成刚打出去），所以"倒计时里请求"退化成
/// "第一帧请求"；起手第一步自己的 `countdown: 1_500` 在 `PlanStateMachine` 里仍然要等到
/// 锚点（没有倒计时时它按开打时刻算，见 `BardOpeners` 的预铺 DoT 步骤）。
/// </summary>
public sealed class PolicyRotationHost : IRotationCallbackHost
{
    /// <summary>GCD 决策 lane 的诊断键。</summary>
    public const string GcdKey = "Gcd:policy";

    /// <summary>oGCD 决策 lane 的诊断键。</summary>
    public const string OgcdKey = "Ogcd:policy";

    private const string OpenerKey = "Always:opener";

    private static readonly ResolverRegistration[] PolicyOnlyRegistrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    // Always 必须排在两条决策 lane 之前：起手要先把 plan 请求出来，策略的逐帧决策才让位给它。
    private static readonly ResolverRegistration[] WithOpenerRegistrations =
    [
        new(OpenerKey, ResolverLane.Always),
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    // plan 回调的调用身份：训练器没有真实的包/rotation id，用一组稳定值当诊断名。
    private static readonly RotationIdentity TrainerRotation =
        new(new PackageId("trainer.bard"), new RotationId("trainer.bard"));

    private readonly BardPolicy _policy;
    private readonly IReadOnlyList<PlanDefinition> _plans;
    private readonly string? _openerPlanKey;
    private readonly GcdInterventions? _interventions;
    private readonly Action<GcdCandidateSnapshot>? _onGcdCandidates;
    private readonly ForcedDecisionPlan? _forcedDecisions;
    private bool _openerRequested;

    // W1 钩子的 per-frame 闸：默认一步求值两次（`EpisodeOptions.EvaluationsPerStep = 2`），两次拿到的是
    // **同一个** `SampledAtMs`。同一帧若不加闸，`ForcedApplied`/`BanUnaffected` 会对同一发记两遍。
    private long _interventionCheckedAtMs = long.MinValue;

    // D0 的续跑换束宽只做一次（最后一个强制帧之后）。null / 已经换过 = 不再写。
    private bool _continuationBeamApplied;

    /// <summary>构造。给了 <paramref name="openerPlanKey"/> 就必须在 <paramref name="plans"/> 里能找到它。</summary>
    /// <param name="policy">这一场的策略。</param>
    /// <param name="plans">要声明的 plan（起手用）；null = 不声明。</param>
    /// <param name="openerPlanKey">要在第一帧请求的起手 plan key；null = 起手也交给策略。</param>
    /// <param name="interventions">
    /// W1 的两个实验钩子（窗内序号强制 + 时段禁用）。null = 与没有这两个钩子时**逐位相同**；
    /// 提交计数由 `BardEpisodeRunner` 从同一个实例喂进来，所以两侧必须传同一个对象。
    /// </param>
    /// <param name="onGcdCandidates">
    /// E2 的 top-C 观测面：策略本来就要交一发 GCD（`HasGcd`）时回调当时**全部**候选与分数
    /// （已按分数降序 / 动作序号升序排好，含 chosen）。null = 不采集，逐位不变。
    /// 同一帧求值两次会回调两次（`AtMs` 相同），消费方按 `AtMs` 去重。
    /// </param>
    /// <param name="forcedDecisions">
    /// D0 的强制决策接缝（见 <see cref="ForcedDecisionPlan"/>）：在记录的帧上把 GCD lane 换成指定动作，
    /// 并在最后一个强制帧之后按需换续跑束宽。**null = 没有接缝，与这个参数不存在时逐位相同**；
    /// 空列表也必须由调用方传 null（这里不做"空列表等于 null"的推断，保持路径唯一）。
    /// </param>
    public PolicyRotationHost(
        BardPolicy policy,
        IReadOnlyList<PlanDefinition>? plans = null,
        string? openerPlanKey = null,
        GcdInterventions? interventions = null,
        Action<GcdCandidateSnapshot>? onGcdCandidates = null,
        ForcedDecisionPlan? forcedDecisions = null)
    {
        _policy = policy;
        _plans = plans ?? [];
        _openerPlanKey = openerPlanKey;
        _interventions = interventions;
        _onGcdCandidates = onGcdCandidates;
        _forcedDecisions = forcedDecisions;
        if (openerPlanKey is null)
            return;
        foreach (var plan in _plans)
            if (plan.Key == openerPlanKey)
                return;
        throw new ArgumentException($"Opener plan '{openerPlanKey}' is not declared.", nameof(openerPlanKey));
    }

    /// <summary>
    /// 时段禁用（W1 §4.2）命中了策略的 argmax，但**候选集里没有别的可交动作**的次数。
    /// 这些拍照原样交出去（禁用不成立），读数里要单列——它们不是"ban 生效了"。
    /// </summary>
    public int BanUnaffected { get; private set; }

    /// <inheritdoc />
    public string Name => "AI Bard (training)";

    /// <inheritdoc />
    public string Author => "AEAssist4";

    /// <inheritdoc />
    public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

    /// <inheritdoc />
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations =>
        _openerPlanKey is null ? PolicyOnlyRegistrations : WithOpenerRegistrations;

    /// <inheritdoc />
    public IReadOnlyList<PlanDefinition> Plans => _plans;

    /// <inheritdoc />
    public ActionCatalog ActionCatalog => BardActions.Catalog;

    /// <inheritdoc />
    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => resolverKey switch
    {
        OpenerKey => RequestOpener(),
        GcdKey => ResolveGcd(frame),
        _ => ResolveOgcd(frame),
    };

    // GCD lane 按固定顺序：让策略自己决策（候选集由此就绪），再看 W1 的两个实验钩子
    // （窗内序号强制 / 时段禁用），最后给 observer 抓候选快照。**没有钩子/observer 时与原来逐位相同**。
    private ResolverResult ResolveGcd(ICombatFrame frame)
    {
        var result = _policy.ResolveGcd(frame);
        var atMs = frame.Header.SampledAtMs;

        // D0 的强制决策接缝（`ForcedDecisionPlan`）：在记录下来的决策帧上把 GCD lane 换成指定动作。
        // 只有策略这一帧本来就要交 GCD（`HasGcd`）时才替换——基线前缀里这些帧都是决策点；否则
        // 强行插一发会把"策略本来不出手"的帧改写成一次提交，读数就不属于同一个决策点了。
        // null（默认）时这一整段不成立，路径与没有接缝时逐位相同。
        if (_forcedDecisions is { } forced && _policy.HasGcd && forced.TryGetAction(atMs, out var plannedGcd))
        {
            if (TryForceGcd(plannedGcd, out var plannedResult))
            {
                forced.NoteApplied();
                ApplyContinuationBeam(forced, atMs);
                return plannedResult;
            }

            // 候选集里没有它：记一次 miss、退回策略原决策（与 W1 的强制同一条口径：不伪造候选）。
            forced.NoteMiss();
        }

        ApplyContinuationBeam(_forcedDecisions, atMs);

        // W1 的两个实验钩子（§4），插在策略决策之后、候选观测之前，null 时逐位不变。
        // 同一帧时刻只判一次（见 `_interventionCheckedAtMs`）：第二次求值直接落到 observer 路径。
        if (_interventions is { } interventions && atMs != _interventionCheckedAtMs)
        {
            _interventionCheckedAtMs = atMs;

            // (a) 窗内序号强制，**forced 优先于 ban**：命中就直接返回，不再看 ban。
            //
            // 只在策略本来就要交一发 GCD 的帧上尝试（`HasGcd`）：槽 k 的语义是"第 k 个真的提交出去的
            // GCD 必须是它"，所以策略在 hold / GCD 复唱里（这一帧根本不会提交）时不该去强制，也不该
            // 记 miss——那不是"打不出来"，只是"还没轮到这一槽"。`NextForced` 为 null（槽用尽，
            // 或这一槽是 `null` = 不约束）时整个是空操作。
            //
            // `ForcedApplied` **不在这里记**：返回 intent 不等于交出去了（提交可能被宿主拒）。它由
            // 世界回执那一侧（`GcdInterventions.NoteSubmitted`）比对"真的交出去的是不是这一发"。
            if (interventions.PlanAt(atMs) is { } plan && _policy.HasGcd && plan.NextForced is { } planned)
            {
                if (TryForceGcd(planned, out var plannedResult))
                {
                    // 已知代价：策略刚把 argmax 记进了跨帧状态，包没有"改记"的接口，
                    // 下一帧执行历史会把真正交出去的这一发补记进来。P5 §1.5 接受这一点。
                    return plannedResult;
                }

                // 候选集里没有它：记一次 miss、退回策略原决策。**序号照样前进**——那一发确实交出去了，
                // 由世界回执推进（`GcdInterventions.NoteSubmitted`）。
                plan.NoteForcedMiss();
            }

            // (b) 时段禁用：策略的 argmax 命中名单时改交它的次优候选。
            //
            // `HasGcd` 这一道门是必需的：`LastGcdCandidate` 在 hold 阈值判断**之前**就赋值了，
            // 照字面判会把"策略本来要 hold"改写成"交一发次优"，读出来的 Δ 与 ban 无关。
            if (_policy.HasGcd
                && _policy.LastGcdCandidate is { } banned
                && interventions.IsBanned(banned, atMs))
            {
                if (TryAlternativeGcd(interventions, banned, atMs, out var bannedResult))
                    return bannedResult;

                // 没有次优候选：照原样交，并如实记一次"这条 ban 没起作用"。
                // **不 return**：这一帧仍然是策略自己的真实决策，observer（E2 的候选观测面）必须看到它。
                BanUnaffected++;
            }
        }

        // E2 的 top-C 观测面（§6.1）：与 W1 钩子同一个位置、候选观测之前。**只读**——不重算 mask、
        // 不改决策，`_onGcdCandidates` 为 null 时一行都不执行（逐位不变）。
        //
        // 只在这一帧策略本来就要交一发 GCD 时回调（`HasGcd`）：hold / 复唱里的帧没有"第 k+1 个提交"
        // 可言，采集它们只会让驱动按 `AtMs` 去重时拿到一条不存在的决策点。
        // W1 的强制命中会提前 return，所以被强制的那一拍没有快照；这正好是束搜索要的语义——
        // 展开第 k+1 槽时前 k 槽已固定，这一发本来就不受约束。
        if (_onGcdCandidates is not null && _policy.HasGcd)
            CaptureCandidates(atMs);

        return result;
    }

    // D0b 的续跑换束宽：顺序贪心臂在**每个强制帧**上带一段宽度（`ForcedDecision.BeamWidthAfter`），
    // 逐段复现轨迹；标准/上界臂只在最后一个强制帧之后用 plan 级的 `ContinuationBeamWidth`。
    // 位置在策略决策之后：决策点那一帧的搜索仍按上一段的束宽跑，换的只是从下一帧起的续跑。
    private void ApplyContinuationBeam(ForcedDecisionPlan? forced, long atMs)
    {
        if (forced is null || forced.Decisions.Count == 0)
            return;

        if (forced.HasPerFrameBeamSchedule)
        {
            // 顺序贪心臂：每个强制帧带一段宽度；null = 这一段保持上一档。
            if (!forced.TryGetBeamWidthAfter(atMs, out var perFrame))
                return;
            if (perFrame is { } width)
                _policy.BeamWidth = width;
            return;
        }

        if (_continuationBeamApplied || atMs < forced.LastFrameIndex
            || forced.ContinuationBeamWidth is not { } planWidth)
            return;
        _policy.BeamWidth = planWidth;
        _continuationBeamApplied = true;
    }

    private ResolverResult ResolveOgcd(ICombatFrame frame) => _policy.ResolveOgcd(frame);

    // 强制动作必须仍在**策略自己的候选集**里（`CopyGcdCandidates` 与 `ResolveGcd` 同一套 mask 与打分）。
    // 这里不重算 mask、不读世界：`view.Ready` / 手动控制的判据全在策略那一条链上。
    private bool TryForceGcd(BardAction action, out ResolverResult result)
    {
        Span<BardCandidateScore> candidates = stackalloc BardCandidateScore[BardActions.Count];
        var count = _policy.CopyGcdCandidates(candidates);
        for (var index = 0; index < count; index++)
        {
            if (candidates[index].Action != action)
                continue;
            ref readonly var def = ref BardActions.Of(action);
            result = IntentBuild.Gcd(def.Key);
            return true;
        }

        result = ResolverResult.NoDecision;
        return false;
    }

    // 时段禁用的替代动作：从**策略自己的候选集**里取分数最高、且本身不在 ban 名单上的另一发
    // （同一套 mask 与打分，与 `TryForceGcd` 同源）。tie 用严格大于 = 与 `BardPolicy.Select` 逐位一致
    // （候选按动作序号扫，平手取序号小的那一发）。
    // "另一发"只在 ban 名单上判：被禁的就是策略的 argmax，所以这里再排除一遍它的同族。
    // **不再过 hold 阈值**：ban 的语义是"这一发不许用"，不是"重新决策"（§4.2 只给了 `HasGcd` 这一道门）。
    private bool TryAlternativeGcd(
        GcdInterventions interventions,
        BardAction banned,
        long atMs,
        out ResolverResult result)
    {
        Span<BardCandidateScore> candidates = stackalloc BardCandidateScore[BardActions.Count];
        var count = _policy.CopyGcdCandidates(candidates);
        var best = (BardAction?)null;
        var bestScore = float.NegativeInfinity;
        for (var index = 0; index < count; index++)
        {
            var candidate = candidates[index];
            if (candidate.Action == banned)
                continue;
            if (interventions.IsBanned(candidate.Action, atMs))
                continue;
            if (candidate.Score <= bestScore)
                continue;
            bestScore = candidate.Score;
            best = candidate.Action;
        }

        if (best is not { } alternative)
        {
            result = ResolverResult.NoDecision;
            return false;
        }

        ref readonly var def = ref BardActions.Of(alternative);
        result = IntentBuild.Gcd(def.Key);
        return true;
    }

    // E2 的候选面：`CopyGcdCandidates` 与 `ResolveGcd` 是同一套 mask 与打分（策略自己的**全部**
    // 此刻可选的 GCD），这里只做两件事：按 `BardPolicy.Select` 的 tie 语义排序、连同 chosen 一起回调。
    // 排序规则：分数降序，平手按动作枚举序号升序——`Select` 是"严格大于才替换"的升序扫描，
    // 所以这个顺序的第一名就是它真正选中的那一发，平手的次序也与它逐位一致。**只读**，不改决策。
    private void CaptureCandidates(long atMs)
    {
        if (_policy.LastGcdCandidate is not { } chosen)
            return;

        Span<BardCandidateScore> buffer = stackalloc BardCandidateScore[BardActions.Count];
        var count = _policy.CopyGcdCandidates(buffer);
        if (count == 0)
            return;
        var candidates = new BardCandidateScore[count];
        buffer[..count].CopyTo(candidates);
        Array.Sort(candidates, static (left, right) =>
        {
            var byScore = right.Score.CompareTo(left.Score);
            return byScore != 0 ? byScore : ((int)left.Action).CompareTo((int)right.Action);
        });

        _onGcdCandidates!(new GcdCandidateSnapshot(atMs, chosen, candidates));
    }

    /// <inheritdoc />
    public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation)
    {
        PlanDefinition? plan = null;
        foreach (var candidate in _plans)
        {
            if (candidate.Key != invocation.PlanKey)
                continue;
            plan = candidate;
            break;
        }

        if (plan?.Callback is not { } callback)
            return PlanStepResult.Abort(PlanAbortReason.CallbackFault);
        var trace = Environment.GetEnvironmentVariable("BARD_TRAINER_TRACE_PLAN") is not null;
        if (trace)
        {
            var window = frame.ExecutionWindow;
            Console.Error.WriteLine($"[plan] {frame.Header.SampledAtMs}ms {invocation.StepKey} prev={invocation.PreviousOutcome} "
                                    + $"gcd={window.GcdRemainingMs} canGcd={window.CanSubmitGcd} half={window.SecondHalfOpen} "
                                    + $"weaves={window.ConfirmedWeaveCount}+{window.SubmittedWeaveReservations}/{window.AllowedWeaves}");
        }
        var context = new PlanContext(
            epoch,
            new InvocationIdentity(TrainerRotation, InvocationKind.PlanStep, $"{invocation.PlanKey}:{invocation.StepKey}"),
            invocation.ActivationId,
            invocation.StepKey,
            invocation.PreviousOutcome,
            invocation.RetryCount);
        return callback(frame, context);
    }

    /// <inheritdoc />
    public void Dispose() { }

    // 起手只请求一次（与生产 `BardAiRotationEntry.StartOpener` 同口径：请求出去就不再重试）。
    // 请求被宿主拒掉（Busy/UnknownPlan）属于装配错误，构造函数里已经把 UnknownPlan 挡掉了。
    //
    // **手动控制比起手更硬**：序列里有被关掉的动作就整段不请求（训练场景的关爆发/关 DoT/禁用清单
    // 与玩家设置走同一条判据）。请求不成立时**不置位** `_openerRequested`，所以场景一直是受限的
    // 那一场里每帧都会再问一次 —— 这只花一次 `IsBlocked` 遍历，换来"这一场的读数里没有违规提交"。
    private ResolverResult RequestOpener()
    {
        if (_openerPlanKey is not { } planKey || _openerRequested)
            return ResolverResult.NoDecision;
        if (!BardAiRotationEntry.OpenerAllowedBy(planKey, _policy.Control))
            return ResolverResult.NoDecision;
        _openerRequested = true;
        if (Environment.GetEnvironmentVariable("BARD_TRAINER_TRACE_PLAN") is not null)
            Console.Error.WriteLine($"[plan] request {planKey}");
        return ResolverResult.RequestPlan(new PlanRequest(planKey, "trainer.opener"));
    }
}
