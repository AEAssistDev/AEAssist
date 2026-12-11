using AEAssist4.Actions;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Automation;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ContractExecutionResult = AEAssist4.CombatRoutine.Contracts.ActionExecutionResult;

namespace AEAssist4.CombatRoutine;

// CombatRoutineService 的动作执行分段：处理外部请求、命名命令、优先级请求，以及
// IActionExecutionHost / IManualActionExecutionHost 的冻结、实时校验与动作提交。
public sealed partial class CombatRoutineService
{
    private const uint SprintId = 3;
    // 代码路径的动作意图统一包装成 forced 请求再进调度：策略由宿主封闭，作者不在回调返回值里覆盖。
    private const long CodePathRequestTtlMs = 3_000;
    private const int CodePathRequestPriority = 100;

    public ContractExecutionResult RequestSprint(string source = "ui-sprint") => RequestUtility(new(UtilityKind.Sprint, "sprint", source));

    public bool InvokeNamedCommand(string name, string? invokerKey = null)
        => InvokeNamedCommand(name, invokerKey, null);

    public bool InvokeNamedCommand(string name, string? invokerKey, IReadOnlyDictionary<string, TimelineValue>? arguments)
    {
        if (_rotation is null || string.IsNullOrWhiteSpace(name))
            return false;

        try
        {
            var result = _execution.InvokeNamedCommand(name, _execution.LastFrame, _rotation.Rotation, arguments);
            if (result.Outcome == NamedCommandOutcome.SuppressBurst)
            {
                var frame = _execution.LastFrame;
                if (frame.Header.RuntimeSessionId == 0 || result.BurstSuppressionMs <= 0)
                    return false;
                _burstSuppressedUntilMs = Math.Max(_burstSuppressedUntilMs, checked(frame.Header.SampledAtMs + result.BurstSuppressionMs));
                CoreLogger.Info($"ACR state: burst suppressed for {result.BurstSuppressionMs}ms");
                return true;
            }
            if (result.Outcome != NamedCommandOutcome.Execute)
                // Completed（含"故意什么都不做"，如只打日志）与 RequestPlan 都算派发成功，只有 Rejected 不算。
                return result.Outcome != NamedCommandOutcome.Rejected;

            var sourceKey = invokerKey ?? name;
            return SubmitPriorityRequest(CodePathRequest(sourceKey, result.Intent), InvocationKind.NamedCommand, sourceKey).Outcome == PriorityRequestSubmitOutcome.Accepted;
        }
        catch (Exception exception)
        {
            CoreLogger.Warning($"Named command failed: {exception.GetType().Name}");
            return false;
        }
    }

    // internal 而不是 private：包装出来的策略是契约的一部分（forced / 宿主默认 TTL / 打断 plan），
    // 单测直接盯这一处，不用为了验证"包装得对不对"去搭一整套服务。
    internal static PriorityRequestTemplate CodePathRequest(string sourceKey, ActionIntent intent) => new(
        SourceKey: sourceKey,
        ActionKey: intent.ActionKey,
        Lane: intent.Lane,
        PriorityClass: PriorityClass.Forced,
        Priority: CodePathRequestPriority,
        Target: intent.Target,
        Weave: intent.Weave,
        TtlMs: CodePathRequestTtlMs,
        DeadlineMs: intent.DeadlineMs,
        ReplacementKey: sourceKey,
        InterruptionPolicy: PriorityInterruptionPolicy.InterruptPlan,
        ConfirmPolicy: intent.ConfirmPolicy);

    public PriorityRequestResult SubmitPriorityRequest(PriorityRequestTemplate template, InvocationKind sourceKind, string sourceKey)
    {
        if (_rotation is null) return new(PriorityRequestSubmitOutcome.Unavailable, null, PriorityRequestReason.Closing);
        var frame = _execution.LastFrame;
        frame = frame with { BurstDisabled = BurstDisabledAt(frame.Header.SampledAtMs), AoeDisabled = !IsAoeEnabled };
        return _execution.SubmitPriorityRequest(template, _rotation.SessionKey, _execution.Epoch, new(_rotation.Identity, sourceKind, sourceKey), frame, this, _rotation.Rotation);
    }

    // 宿主发起的通用动作请求。药水已经不在这条路上——作者在自己的 catalog 里声明一个
    // CanonicalId 为 0 的 Potion 条目、宿主按用户配置解析成具体物品，不需要宿主代为决定吃什么。
    private ContractExecutionResult RequestUtility(UtilityRequest request)
    {
        var id = request.Kind switch
        {
            UtilityKind.Sprint => SprintId,
            _ => 0u
        };
        if (id == 0)
            return ContractExecutionResult.Error(ContractErrorCode.CapabilityDenied);

        var intent = new ActionIntent(
            new($"host.utility.{id}"),
            Contracts.ActionKind.Ogcd,
            ActionLane.Ogcd,
            ActionTarget.Self,
            Source: request.Source);
        return _execution.RequestUtility(intent);
    }

    FrozenSubmission IActionExecutionHost.Freeze(ActionIntent intent, CombatFrame frame)
    {
        if (FrameworkActionDecision.OwnsKey(intent.ActionKey) || DutyActionAutomation.OwnsKey(intent.ActionKey))
            return new(ContractErrorCode.CapabilityDenied, 0, null);

        var query = FrameQuery.Action(frame, intent.ActionKey);
        var actual = query is { ResolvedId: { } resolved } ? resolved : 0u;
        if (actual == 0)
        {
            // 这里和 ValidateLive 的 ActionUnavailable 用同一个错误码，但病因完全不同：
            // 这边是"这个 catalog 键压根解析不出动作 id"，那边是"解析出来了、但此刻不能用"。
            // 不分开的话，两者在诊断里长得一模一样，只能靠猜。
            if (_resolveMissGate.ShouldLog(intent.ActionKey.Value, frame.Header.SampledAtMs, 2_000, out var missedSuppressed))
                CoreLogger.Warning($"ACR action resolve miss: key={intent.ActionKey.Value} source={intent.Source} declared={query is not null} resolvedId={query?.ResolvedId} suppressed={missedSuppressed}");
            return new(ContractErrorCode.ActionUnavailable, 0, null);
        }
        // 已发布帧保证采样连贯，目标解析只会因目标缺失/不可用而失败，没有"分区不可用"这条分支。
        // **目录声明优先于作者意图**：声明 Self 的动作一律锁给自己（见 `DeclaredTarget`）——
        // 射程 0 的自身技拿别人做射程判定会被游戏回 566，这里兜住并把它报出来。
        var declared = ActionTargetResolver.DeclaredTarget(query, intent.Target);
        if (declared.Kind != intent.Target.Kind
            && _declaredTargetGate.ShouldLog((int)declared.Kind, frame.Header.SampledAtMs, 2_000, out var declaredSuppressed))
            CoreLogger.Warning($"ACR target overridden by catalog: action={intent.ActionKey.Value} source={intent.Source} intentTarget={intent.Target.Kind} declaredTarget={declared.Kind} suppressed={declaredSuppressed}");
        var target = ActionTargetResolver.Resolve(frame, declared,
            query?.TargetCompatibility == ActionTargetCompatibility.DeadPartyMember);
        if (!target.Succeeded)
        {
            // key 用 int 不用 Kind.ToString()：枚举的 ToString 会装箱，而实参是**先求值**的，
            // 哪怕这次门控不放行也已付过那 24 字节。Freeze 在热路径上，这一处就是每帧一次。
            if (_targetResolveGate.ShouldLog((int)intent.Target.Kind, frame.Header.SampledAtMs, 2_000, out var targetSuppressed))
                CoreLogger.Warning($"ACR target resolve failed: code={target.ErrorCode} spec={intent.Target.Kind} action={intent.ActionKey.Value} source={intent.Source} suppressed={targetSuppressed}");
            return new(target.ErrorCode, actual, null);
        }

        // 目标准入：倒计时只许当前目标，常规战斗追加敌人列表，迷宫仇恨动作可补列表外的小怪。
        // 这是**否决**——拒绝同一个 ObjectId，绝不重解析成另一个目标（见 combat-routine-targeting spec）；
        // 只对敌对意图生效，治伤/上盾/地面 AoE 不归这里管。判定与训练器共用 HostileTargetAdmission。
        var admission = HostileTargetAdmission.Check(query, frame, target.Target, intent.DungeonTrash);
        if (admission != TargetAdmission.Admitted)
        {
            _targetAdmissionLog.Reject(frame.Header.SampledAtMs, intent, target.Target.GetValueOrDefault().ObjectId,
                admission, TargetSelection.PhaseOf(frame));
            _targetSelectionDiagnostics = _targetSelectionDiagnostics.RejectedAs(admission);
            return new(ContractErrorCode.TargetUnavailable, actual, null);
        }

        return new(ContractErrorCode.None, actual, target.Target);
    }

    // 目标型 GCD 可以通过游戏队列出手；地面动作直接使用坐标，没有原生排队路径。
    private bool IsActionPlayable(ActionIntent intent, uint actual, ResolvedActionTarget target, bool checkExplicitTarget)
        => _actions.IsUnlocked(actual) && _actions.IsLevelEnough(actual)
            && ((checkExplicitTarget ? _actions.IsReadyOnTarget(actual, target.ObjectId) : _actions.IsReady(actual))
                || (intent.Kind == Contracts.ActionKind.Gcd && target.Kind == ResolvedActionTargetKind.ObjectId
                    && _actions.CanQueueGcd(actual, _actions.GetCooldownMs(actual), target.ObjectId)));

    ContractErrorCode IManualActionExecutionHost.ValidateManualAction(ActionIntent intent, uint actual, ResolvedActionTarget target)
    {
        if (!_source.TryReadLiveEntity(target.ObjectId, out var live) || live.IsTargetable != true
            || live.DataId != target.FrozenDataId)
            return ContractErrorCode.TargetUnavailable;
        if (_actions.ReadActionQueue() is { ActionId: > 0 })
            return ContractErrorCode.WindowUnavailable;
        if (!IsActionPlayable(intent, actual, target, checkExplicitTarget: true))
            return ContractErrorCode.ActionUnavailable;
        return _actions.CheckActionRange(actual, target) switch
        {
            Framework.MemApi.ActionRangeCheck.Ok => ContractErrorCode.None,
            Framework.MemApi.ActionRangeCheck.OutOfRange => ContractErrorCode.OutOfRange,
            Framework.MemApi.ActionRangeCheck.LineOfSightBlocked => ContractErrorCode.LineOfSightBlocked,
            _ => ContractErrorCode.TargetUnavailable
        };
    }

    ContractErrorCode IActionExecutionHost.ValidateLive(ActionIntent intent, uint actual, ResolvedActionTarget target)
    {
        if (DutyActionAutomation.OwnsKey(intent.ActionKey))
            return _dutyActions.Validate(_execution.LastFrame, intent.ActionKey, actual, target, _source);
        if (_rotation is null && !FrameworkActionDecision.OwnsKey(intent.ActionKey))
            return ContractErrorCode.StaleSession;
        if (FrameworkActionDecision.IsTankStance(intent.ActionKey) && _actions.CheckActionChange(actual) != actual)
            return ContractErrorCode.ActionUnavailable;
        // 窗口不在此处校验：已由 ExecutionWindowGates.Allows 在 CombatScheduler.Submit 中判决完毕。
        // 此处刻意不重复判定，避免策略上限（如常规 2 插）冲突覆盖 plan 允许的第三插物理上限。
        // 回归网：CombatRoutineServiceWindowTests。
        // 道具/药水只有两个事实：背包里有没有、道具自己的复唱转没转。
        // 缺一个就当场失败——不建 attempt、不重试，调用方（plan 步骤）按"直接跳过"处理。
        if (intent.Kind is Contracts.ActionKind.Item or Contracts.ActionKind.Potion)
        {
            var item = _actions.ReadItemState(actual);
            if (item.Owned && item.RecastRemainingMs <= 0)
                return ContractErrorCode.None;
            // ItemUnavailable 一个码盖住了"背包里没有"和"正在复唱"两件事，处理方式却完全不同
            // （前者要换物品，后者只要等）。日志里必须分得开。
            if (_itemNotUsableGate.ShouldLog((int)actual, _execution.LastFrame.Header.SampledAtMs, 2_000, out var itemSuppressed))
                CoreLogger.Warning($"ACR item not usable: id={actual} owned={item.Owned} recastMs={item.RecastRemainingMs:F0} action={intent.ActionKey.Value} suppressed={itemSuppressed}");
            _probe.ObserveBlocked(ContractErrorCode.ItemUnavailable, intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.Ok);
            return ContractErrorCode.ItemUnavailable;
        }
        var frameworkRaise = FrameworkActionDecision.IsRaise(intent.ActionKey);
        var frameworkInterrupt = FrameworkInterruptDecision.OwnsKey(intent.ActionKey);
        var compatibility = FrameQuery.Action(_execution.LastFrame, intent.ActionKey)?.TargetCompatibility;
        var deadPartyMember = compatibility == ActionTargetCompatibility.DeadPartyMember;
        var targetsDead = frameworkRaise || deadPartyMember;
        var friendlyTarget = compatibility == ActionTargetCompatibility.Friendly
            && target.Kind == ResolvedActionTargetKind.ObjectId && target.ObjectId != _execution.LastFrame.Player.ObjectId;
        var checkExplicitTarget = targetsDead || frameworkInterrupt || intent.DungeonTrash;
        if (intent.Kind is (Contracts.ActionKind.Gcd or Contracts.ActionKind.Ogcd)
            && !friendlyTarget && !IsActionPlayable(intent, actual, target, checkExplicitTarget))
            return ReportUnavailableAction(intent, actual, target, checkExplicitTarget);
        if (target.Kind == ResolvedActionTargetKind.ObjectId && target.ObjectId == 0)
        {
            _probe.ObserveBlocked(ContractErrorCode.InvalidTarget, intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.TargetUnresolved, ProbeRotationSettings);
            return ContractErrorCode.InvalidTarget;
        }
        // 拆成两条而不是合成一个大 `||`：合起来写在编译器眼里 `live` 是"可能未赋值"（CS0165），
        // 因为 `&&`/`||` 的短路保证不进定值分析；拆开之后第一条的早返回本身就是那条保证。
        // 可空事实的判据一字未改：`!= true` / `!= false` 读不到（null）一样算"不可用"。
        if (target.Kind == ResolvedActionTargetKind.ObjectId)
        {
            if (!_source.TryReadLiveEntity(target.ObjectId, out var live) || live.IsTargetable != true
                || live.IsDead != targetsDead
                || (frameworkRaise && !FrameworkRaiseDecision.AllowsTarget(_execution.LastFrame, live, _configuration.CombatRoutine.EffectiveRaiseScope))
                || (frameworkInterrupt && !FrameworkInterruptDecision.IsInterruptibleCast(live))
                || (intent.DungeonTrash && !TargetSelection.IsDungeonTrash(live))
                || (deadPartyMember && !ActionTargetResolver.IsDeadPartyMember(_execution.LastFrame, live)))
            {
                _probe.ObserveBlocked(ContractErrorCode.TargetUnavailable, intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.TargetUnresolved, ProbeRotationSettings);
                return ContractErrorCode.TargetUnavailable;
            }
            // 光凭 ObjectId 只建立得起"存在一个 id 相同、可选中、没死的对象"，从来不是"它就是当初那个对象"：
            // 槽位回收之后同一个整数会指向另一个敌人，而这一发 GCD 就落到它身上。锁定时抄下来的 DataId
            // 是同一性佐证，对不上就拒绝——**绝不重新解析**、绝不改成"退而求其次打另一个"。
            // `FrozenDataId` 为 null 表示这个目标形态没有可比项（地面坐标，或本字段加入之前锁定的目标），
            // 那时退回上面那条弱判据：宁可维持既有行为，也不拿一个猜出来的期望值去误拒。
            if (target.FrozenDataId is { } expectedDataId && live.DataId != expectedDataId)
            {
                _probe.ObserveBlocked(ContractErrorCode.TargetUnavailable, intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.TargetUnresolved, ProbeRotationSettings);
                return ContractErrorCode.TargetUnavailable;
            }
        }
        // 射程与视线分开报：合成一个 OutOfRange 会让"隔着墙"在诊断里永远显示成"太远了"。
        if (intent.Kind is Contracts.ActionKind.Gcd or Contracts.ActionKind.Ogcd)
        {
            var rangeCheck = _actions.CheckActionRange(actual, target);
            if (rangeCheck != Framework.MemApi.ActionRangeCheck.Ok)
            {
                var blockedCode = rangeCheck == Framework.MemApi.ActionRangeCheck.LineOfSightBlocked
                    ? ContractErrorCode.LineOfSightBlocked
                    : ContractErrorCode.OutOfRange;
                // 视线被挡是游戏给的权威答案，记一小段：下一帧的选择不再挑它。
                // 超距不记——那是"正在靠近"的正常状态，记了会形成"靠近→被排除→没有目标→不动"的自锁。
                if (blockedCode == ContractErrorCode.LineOfSightBlocked)
                    _rejections.Observe(target.ObjectId, _execution.LastFrame.Header.SampledAtMs);
                _probe.ObserveBlocked(blockedCode, intent, actual, target, _execution.LastFrame, rangeCheck, ProbeRotationSettings);
            }
            // 先记录友方目标的射程与视线，再向原生入口查询该队友的动作可用性。
            if (rangeCheck == Framework.MemApi.ActionRangeCheck.Ok && friendlyTarget
                && !IsActionPlayable(intent, actual, target, checkExplicitTarget: true))
                return ReportUnavailableAction(intent, actual, target, checkExplicitTarget: true);
            return rangeCheck switch
            {
                Framework.MemApi.ActionRangeCheck.Ok => ContractErrorCode.None,
                Framework.MemApi.ActionRangeCheck.OutOfRange => ContractErrorCode.OutOfRange,
                Framework.MemApi.ActionRangeCheck.LineOfSightBlocked => ContractErrorCode.LineOfSightBlocked,
                _ => ContractErrorCode.TargetUnavailable
            };
        }
        return ContractErrorCode.None;
    }

    private ContractErrorCode ReportUnavailableAction(ActionIntent intent, uint actual, ResolvedActionTarget target, bool checkExplicitTarget)
    {
        // 等级、解锁和游戏就绪原因只在确实需要写日志时补读。
        if (_actionNotUsableGate.ShouldLog((int)actual, _execution.LastFrame.Header.SampledAtMs, 2_000, out var suppressed))
        {
            var ready = checkExplicitTarget ? _actions.IsReadyOnTarget(actual, target.ObjectId) : _actions.IsReady(actual);
            CoreLogger.Warning($"ACR action not usable: id={actual} unlocked={_actions.IsUnlocked(actual)} levelEnough={_actions.IsLevelEnough(actual)} ready={ready} key={intent.ActionKey.Value} suppressed={suppressed}");
        }
        _probe.ObserveBlocked(ContractErrorCode.ActionUnavailable, intent, actual, target, _execution.LastFrame, Framework.MemApi.ActionRangeCheck.Ok, ProbeRotationSettings);
        return ContractErrorCode.ActionUnavailable;
    }

    bool IActionExecutionHost.Request(ActionIntent intent, uint actualId, ResolvedActionTarget target)
    {
        var isAction = intent.Kind is Contracts.ActionKind.Gcd or Contracts.ActionKind.Ogcd;
        var state = _execution.LastHostState;
        var trackQueue = isAction && intent.Lane == ActionLane.Gcd && target.Kind == ResolvedActionTargetKind.ObjectId
            && HotbarPressSequence.InQueueWindow(state.GcdRemainingMs);
        var before = trackQueue ? _actions.ReadActionQueue() : null;
        var adjusted = isAction ? _actions.CheckActionChange(actualId) : 0u;
        if (isAction)
            _hotbarPresses.Pulse(_actions, adjusted, state.NowMs);

        var result = _actions.TryUseAction(actualId, intent.Kind is Contracts.ActionKind.Item or Contracts.ActionKind.Potion ? Framework.MemApi.ActionKind.Item : Framework.MemApi.ActionKind.Action, target);
        if (result.Succeeded && before is not null)
            _hotbarPresses.Track(before, _actions.ReadActionQueue(), adjusted, target.ObjectId, _execution.LastFrame, state);
        var frame = _execution.LastFrame;
        var aoe = frame.AoeTargeting;
        if (result.Succeeded && aoe.IsValid && intent.ActionKey == aoe.ActionKey
            && intent.Target.Kind == ActionTargetKind.ObjectId && target.Kind == ResolvedActionTargetKind.ObjectId
            && target.ObjectId == aoe.ObjectId && target.FrozenDataId is { } dataId)
        {
            if (target.ObjectId != frame.CurrentTarget.ObjectId)
                _aoeOutline = ((target.ObjectId, dataId), frame.Header, state.NowMs + AoeOutlineDurationMs);
            else
                ClearAoeOutline();
        }
        // 探针在 `TryUseAction` 之后读：提交瞬间的"可用性/复唱/射程"读数与动作结果必须在同一行里，
        // 否则事后对不上"这一发是为什么出去的"。`LastFrame` 就是本帧 ACR 看过的那份帧。
        _probe.ObserveUse(intent, actualId, target, result, _execution.LastFrame, ProbeRotationSettings);
        return result.Succeeded;
    }
}
