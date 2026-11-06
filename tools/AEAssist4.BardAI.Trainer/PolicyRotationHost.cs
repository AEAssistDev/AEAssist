using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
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
///
/// 候选观测面（`GcdCandidateSnapshot`）与强制决策接缝（`ForcedDecisionPlan`）不在装配里：
/// 它们服务的是束搜索的候选打分，两层没有候选打分可抓。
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
    private bool _openerRequested;

    /// <summary>构造。给了 <paramref name="openerPlanKey"/> 就必须在 <paramref name="plans"/> 里能找到它。</summary>
    /// <param name="policy">这一场的策略。</param>
    /// <param name="plans">要声明的 plan（起手用）；null = 不声明。</param>
    /// <param name="openerPlanKey">要在第一帧请求的起手 plan key；null = 起手也交给策略。</param>
    public PolicyRotationHost(
        BardPolicy policy,
        IReadOnlyList<PlanDefinition>? plans = null,
        string? openerPlanKey = null)
    {
        _policy = policy;
        _plans = plans ?? [];
        _openerPlanKey = openerPlanKey;
        if (openerPlanKey is null)
            return;
        foreach (var plan in _plans)
            if (plan.Key == openerPlanKey)
                return;
        throw new ArgumentException($"Opener plan '{openerPlanKey}' is not declared.", nameof(openerPlanKey));
    }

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
        GcdKey => _policy.ResolveGcd(frame),
        _ => _policy.ResolveOgcd(frame),
    };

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

