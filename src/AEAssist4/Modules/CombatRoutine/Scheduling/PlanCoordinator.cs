using AEAssist4.CombatRoutine.Contracts;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine;

// plan 的宿主侧编排：持有 plan 目录、激活态与本 GCD 周期的关闸状态，负责 plan 的全生命周期。
//
// 与 PlanStateMachine.cs 里的 ActivePlan 分工：那个是纯值状态机（刻意不持宿主引用），
// 这里是驱动它的那一层。两者不要合并。
//
// 关闸状态（`_closedGcdCycle` / `_holdActivation`）搬进来的理由：它由 plan 意图写、被窗口计算读，
// 归属分明是 plan 的，留在调度器里反而要两边各存一半。
internal sealed class PlanCoordinator(SchedulerDiagnostics diagnostics)
{
    // 同一个 plan 中止后多久才允许重新请求。取值是一秒级的"人看得见的节拍"而不是帧级：
    // 触发条件往往跟着 GCD（2.5 秒）或歌（45 秒）变化，几百毫秒足够让它有变化的机会，
    // 又足以把帧率级的空转压成每秒一次。见 `Request` 的长注释。
    private const long ReRequestAfterAbortCooldownMs = 500;
    private readonly Dictionary<string, PlanDefinition> _plans = [];
    private readonly HashSet<(string PlanKey, uint Territory, ulong RuntimeSession)> _activatedOpeners = [];
    private long _activationSequence;
    private ActivePlan? _activePlan;
    // 本 GCD 周期的关闸状态：由 plan 的 HoldGcdCycle 意图设置，记录周期号与发起它的那次激活。
    // 两者都对上才继续关闸，所以 plan 结束、被打断或换了一次激活都会自然放行，不需要逐处清理。
    private long? _closedGcdCycle;
    private ActivationId? _holdActivation;

    public ActivePlan? ActivePlan => _activePlan;
    public PlanState State => _activePlan?.State ?? PlanState.Idle;
    public PlanAbortReason AbortReason => _activePlan?.AbortReason ?? PlanAbortReason.None;
    public PlanActivationSnapshot? Snapshot => _activePlan?.Snapshot;

    // 本 GCD 周期是否被 plan 关闸。窗口侧的条件（GCD 还没进排队窗口）由调用方另判——那是窗口语义。
    public bool IsCycleClosed(long gcdCycle) =>
        _closedGcdCycle == gcdCycle
        && _holdActivation is { } hold
        && _activePlan is { State: PlanState.Active } holdPlan
        && holdPlan.ActivationId == hold;

    // 步骤要求"提交前先关掉本 GCD 周期"时，记下周期号与发起它的这次激活。
    public void SetCycleHold(long gcdCycle, ActivationId activation)
    {
        _closedGcdCycle = gcdCycle;
        _holdActivation = activation;
    }

    // 只给测试与 Benchmark 用：生产路径的 plan 来自 Install（跟着 rotation 一起装载）。
    public void RegisterPlans(IEnumerable<PlanDefinition> plans)
    {
        var candidate = plans.ToArray();
        if (candidate.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != candidate.Length)
            throw new ArgumentException("Duplicate plan key.", nameof(plans));
        _plans.Clear();
        foreach (var plan in candidate)
            _plans.Add(plan.Key, plan);
    }

    // 装载一个 publication 的 plan 目录（唯一性已由调用方校验）。
    public void Install(IEnumerable<PlanDefinition> plans)
    {
        _plans.Clear();
        foreach (var plan in plans)
            _plans.Add(plan.Key, plan);
    }

    // 清空 plan 侧全部状态（publication 卸载 / 重载 / scope 变更时调用）。
    public void Reset()
    {
        _plans.Clear();
        _activePlan = null;
        _activatedOpeners.Clear();
        _closedGcdCycle = null;
        _holdActivation = null;
    }

    // 清掉激活态，但保留 plan 目录与 opener 去重（Stop / Resume / Restart 路径）。
    public void ClearActivation() => _activePlan = null;

    // scope（分区/会话/职业）变更时忘掉 opener 去重记录，好让新 scope 能重新激活 opener。
    public void ClearOpenerDedup() => _activatedOpeners.Clear();

    public PlanRequestResult Request(PlanRequest request, long nowMs)
    {
        if (_activePlan is { State: PlanState.Active }) return PlanRequestResult.Busy;
        // 刚中止的同一个 plan 不让立刻原样重来。
        //
        // 为什么必须有这道闸：plan 的触发条件写在 ACR 的 resolver 里，而对一次"提交被拒"（射程/视线/
        // 目标失效）**作者拿不到任何回调**——`ValidateLive` 失败时不创建 attempt，于是没有执行事件。
        // 作者因此无法为这种失败实现退避：它的条件依旧成立（比如"没有歌在唱"），只能每帧重触发。
        // 若不节流，一个首步必然失败的 plan 会以高频节奏反复激活、重试并中止，冲掉滚动日志。
        //
        // 节流窗口内返回 `Busy`（"这个 plan 现在拿不到宿主"，与"已有 plan 在运行"同一个语义档），
        // 于是 `ResolverLaneRunner` 按既有约定**继续往下扫**：低优先规则照常兜底，
        // 循环从"空转刷日志"变成"正常打循环 + 恢复序列一秒重试一次"。
        if (_activePlan is { State: PlanState.Aborted } aborted
            && string.Equals(aborted.PlanKey, request.PlanKey, StringComparison.Ordinal)
            && nowMs - aborted.LastTransitionMs < ReRequestAfterAbortCooldownMs)
        {
            diagnostics.Record($"PlanThrottled:{request.PlanKey}");
            return PlanRequestResult.Busy;
        }
        if (!_plans.TryGetValue(request.PlanKey, out var plan)) return PlanRequestResult.UnknownPlan;
        _activePlan = new ActivePlan(plan, new ActivationId(++_activationSequence));
        return PlanRequestResult.Accepted;
    }

    public void Cancel(PlanCancellationReason reason, long nowMs)
    {
        if (_activePlan?.State == PlanState.Active)
            _activePlan.Cancel(reason, nowMs);
    }

    public void Interrupt(long nowMs)
    {
        if (_activePlan?.State == PlanState.Active)
            _activePlan.Interrupt(nowMs);
    }

    // 倒计时/战斗开始触发的 opener 激活。
    // 返回值里 policy 为 null 表示帧条件不成立；ActivatedPlanKey 非 null 表示这次真的激活了；
    // alreadyActivated 区分"同 scope 已经激活过"（静默）与"压根没声明对应 opener"（主类会报一条 miss）。
    public (string? ActivatedPlanKey, PlanActivationPolicy? Policy, bool AlreadyActivated) TryActivateOpener(in CombatFrame frame)
    {
        if (_activePlan is { State: PlanState.Active } || frame.Header.RuntimeSessionId == 0 || frame.Header.TerritoryId == 0)
            return (null, null, false);
        // 倒计时/战斗开始事实缺失（null）时不激活，与旧"分区不可用不激活"行为一致。
        var encounter = frame.Encounter;
        var policy = encounter.CountdownRemainingMs is >= 0 ? PlanActivationPolicy.Countdown
            : encounter.InCombat == true && encounter.CombatElapsedMs is >= 0 ? PlanActivationPolicy.CombatStart
            : (PlanActivationPolicy?)null;
        if (policy is null) return (null, null, false);
        foreach (var plan in _plans.Values)
        {
            if (plan.Kind != PlanKind.Opener || plan.ActivationPolicy != policy) continue;
            var scope = (plan.Key, frame.Header.TerritoryId, frame.Header.RuntimeSessionId);
            if (_activatedOpeners.Add(scope))
            {
                _activePlan = new ActivePlan(plan, new ActivationId(++_activationSequence));
                return (plan.Key, policy, false);
            }
            return (null, policy, true);
        }
        return (null, policy, false);
    }

    // 倒计时的逐帧观测 + 取消处置。**必须排在 `CheckBoundaries` 之前**：步骤预算的"能不能动"
    // 要读这一帧的取消判定，晚一帧就多烧一帧预算，也可能多出去一发动作。
    //
    // 取消 = 这一把没拉，整条 plan 结束；并且**撤掉这个 opener 的去重记录**——去重是按
    // （plan, 分区, 会话）记的，不撤的话玩家重新 `/countdown` 时它再也激活不了。
    public void ObserveCountdown(in CombatFrame frame, long nowMs)
    {
        if (_activePlan is not { State: PlanState.Active } plan)
            return;
        plan.ObserveCountdown(frame);
        if (!plan.CountdownCancelled)
            return;
        plan.Cancel(PlanCancellationReason.CountdownCancelled, nowMs);
        _activatedOpeners.Remove((plan.PlanKey, frame.Header.TerritoryId, frame.Header.RuntimeSessionId));
        diagnostics.Record($"PlanCountdownCancelled:{plan.PlanKey}");
    }

    // 步骤预算的"能动"判定：手空着（动画锁清零、没在读条）、本周期没被关闸。
    // 这一步最近给的意图落在 GCD 槽位时，还要 GCD 已经进排队窗口——不然一个紧跟在上个 GCD 后面的
    // GCD 步骤会把整份预算烧在等 GCD 转好上，永远轮不到自己那一拍。
    public bool CanStepAct(in ExecutionHostState state, in ExecutionWindow window)
    {
        if (state.IsCasting || state.AnimationLockMs > 0 || window.ClosedForCycle)
            return false;
        return _activePlan?.StepLane != ActionLane.Gcd || window.CanSubmitGcd;
    }

    public ActionIntent? Advance(in CombatFrame frame, IRotationCallbackHost? rotation, FrameView callbackFrame, long epoch)
    {
        if (_activePlan is not { State: PlanState.Active })
            return null;
        if (rotation is null)
            return null;
        if (!_activePlan.IsEligible(frame))
            return null;
        // 异常隔离：callback 抛异常视为 CallbackFault Abort，不向外冒泡。
        PlanStepResult result;
        try
        {
            var invocation = _activePlan.Invocation;
            result = rotation.AdvancePlan(callbackFrame, epoch, invocation);
        }
        catch (Exception exception)
        {
            diagnostics.Record($"PlanCallbackError:{exception.GetType().Name}");
            diagnostics.EmitPlanCallbackFault(_activePlan.PlanKey, exception, frame.Header.SampledAtMs);
            _activePlan.Abort(PlanAbortReason.CallbackFault, frame.Header.SampledAtMs);
            return null;
        }
        return result.Outcome switch
        {
            PlanStepOutcome.Wait => _activePlan.Wait(frame.Header.SampledAtMs),
            PlanStepOutcome.Execute when CombatActionToggleGate.RejectionReason(frame, result.Intent, rotation.ActionCatalog) != ContractErrorCode.None =>
                Skip(frame.Header.SampledAtMs),
            PlanStepOutcome.Execute => _activePlan.Select(result.Intent, frame.Header.SampledAtMs),
            PlanStepOutcome.Complete => Complete(frame.Header.SampledAtMs),
            PlanStepOutcome.Skip => Skip(frame.Header.SampledAtMs),
            PlanStepOutcome.Abort => Abort(result.AbortReason, frame.Header.SampledAtMs),
            _ => null
        };
    }

    public ActionIntent? Complete(long nowMs) { _activePlan?.CompleteStep(nowMs); return null; }
    public ActionIntent? Skip(long nowMs) { _activePlan?.Skip(nowMs); return null; }
    public ActionIntent? Abort(PlanAbortReason reason, long nowMs) { _activePlan?.Abort(reason, nowMs); return null; }

    public static PlanAbortReason MapAbort(ContractErrorCode error) => error switch
    {
        ContractErrorCode.TargetMissing or ContractErrorCode.SourceUnavailable or ContractErrorCode.InvalidTarget => PlanAbortReason.TargetResolution,
        ContractErrorCode.RequestNotAccepted => PlanAbortReason.RequestRejected,
        _ => PlanAbortReason.LiveValidation
    };
}
