using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// resolver lane 的扫描：Always → Gcd → Ogcd 队列（队列开放才参与）；声明序即优先级，首个 Execute 短路。
//
// 帧视图由调用方（CombatScheduler）持有并每帧刷新一次，这里只借它传给回调——每帧构造一次、
// 每次按值传一个八百多字节的帧是调度器早先特意消掉的成本，别在这里退回去。
internal sealed class ResolverLaneRunner(PlanCoordinator plan, SchedulerDiagnostics diagnostics)
{
    private readonly ResolverDirectory _resolvers = new();

    // 当前 resolver 目录归属哪个 rotation（供会话同步判断）。
    public IRotationCallbackHost? Owner => _resolvers.Owner;

    public void Reset() => _resolvers.Reset();

    /// <param name="planRequestsOnly">
    /// **完全不可玩**时的受限扫描：只跑 Always 守卫/触发，且**只接受"请求 plan"**。
    /// 普通规则在这里出手会把 Boss 提前拉起来——那不是起手，是事故。
    /// </param>
    /// <param name="prePullOnly">
    /// **倒计时里**的受限扫描：三条 lane 照常跑（谁该预拉由 owner 自己从当帧事实决定），
    /// 但只有 <see cref="ActionIntent.PrePull"/> 为真的意图能被交出去。
    ///
    /// <para>
    /// 它与 <paramref name="planRequestsOnly"/> 是两件事，别合并：那个是"外面根本还没打算开打"，
    /// 这个是"还有 N 毫秒就开打、作者显式声明了一发要提前落地"。合并起来就等于回到
    /// "倒计时只能请求固定 plan"——那会把预拉动作的选择权交给一份写死的序列。
    /// </para>
    /// </param>
    public (ActionIntent? Intent, bool StopFrame) Resolve(
        IRotationCallbackHost rotation,
        FrameView callbackFrame,
        long epoch,
        in ExecutionWindow window,
        bool planRequestsOnly = false,
        bool prePullOnly = false)
    {
        var registrations = _resolvers.Ensure(rotation);
        Span<ResolverLane> lanes = stackalloc ResolverLane[3];
        var laneCount = 1;
        lanes[0] = ResolverLane.Always;
        if (!planRequestsOnly && window.CanSubmitGcd) lanes[laneCount++] = ResolverLane.Gcd;
        // 按宿主策略已经没有插槽容量时不必再问 oGCD 规则（意图级的三插放宽只走 plan 路径）。
        if (!planRequestsOnly && window.CanSubmitOgcd) lanes[laneCount++] = ResolverLane.Ogcd;
        for (var laneIndex = 0; laneIndex < laneCount; laneIndex++)
        {
            var lane = lanes[laneIndex];
            for (var index = 0; index < registrations.Length; index++)
            {
                var registration = registrations[index];
                if (registration.Lane != lane)
                    continue;

                diagnostics.NoteRuleEvaluated();

                ResolverResult result;
                try
                {
                    result = rotation.Resolve(callbackFrame, registration.Key, epoch);
                }
                catch (Exception exception)
                {
                    // 异常隔离：失败视为 NoDecision，仅记录诊断，不影响后续候选。
                    diagnostics.Record($"ResolverError:{registration.Key}:{exception.GetType().Name}");
                    // 只写进 Record 那个没人读的环形缓冲的话，一个每帧抛异常的 ACR，
                    // 日志文件里一个字都没有，排查的人只能看到"什么都没发生"。
                    diagnostics.EmitResolverFault(registration.Key, exception, callbackFrame.Header.SampledAtMs);
                    result = ResolverResult.NoDecision;
                }
                if (result.Outcome == ResolverOutcome.Execute &&
                    CombatActionToggleGate.RejectionReason(callbackFrame, result.Intent, rotation.ActionCatalog) != ErrorCode.None)
                    continue;
                if (result.Outcome != ResolverOutcome.NoDecision)
                {
                    diagnostics.Record($"Resolver:{registration.Key}:{result.Outcome}");
                    // "决定了"的判据是**这条规则真的产出了什么**。PlanRequest 单独在后面算：
                    // 它被 Busy/UnknownPlan 拒掉时会继续往下扫，最终可能谁都没给意图——
                    // 而那正是 rules=decided/evaluated 这个比值要区分的情形。算早了就会显示
                    // rules=1/1 而实际上没人决策。
                    if (result.Outcome != ResolverOutcome.PlanRequest)
                        diagnostics.NoteRuleDecided();
                }

                if (result.Outcome == ResolverOutcome.StopForFrame)
                    return (null, true);
                if (result.Outcome == ResolverOutcome.StopLane)
                    break;
                if (result.Outcome == ResolverOutcome.PlanRequest)
                {
                    // 触发规则：条件成立即请求 plan 接管（Accepted → 本帧不再出动作，序列从下一帧接管；
                    // Busy/UnknownPlan → 结构化拒绝按 NoDecision 继续，让低优先规则照常兜底）。
                    var planResult = plan.Request(result.PlanRequest, callbackFrame.Header.SampledAtMs);
                    diagnostics.Record($"Plan:{result.PlanRequest.PlanKey}:{planResult}");
                    if (planResult == PlanRequestResult.Accepted)
                    {
                        diagnostics.NoteRuleDecided();
                        return (null, true);
                    }
                    continue;
                }
                if (result.Outcome == ResolverOutcome.Execute)
                {
                    // 完全不可玩的受限扫描不交动作：守卫/触发以外的结果一律当"没决定"。
                    if (planRequestsOnly)
                        continue;
                    // 倒计时里只放行作者显式声明的预拉动作（窗口由宿主封顶，见 `ExecutionWindow.PrePullOpenMs`）。
                    if (prePullOnly && !result.Intent.PrePull)
                        continue;
                    return (result.Intent, false);
                }
            }
        }

        return (null, false);
    }
}
