using AEAssist4.Framework.Log;

namespace AEAssist4.CombatRoutine;

// CombatRoutineService 的可观测性与日志限流分段：承载跳帧、量谱诊断、管线异常折叠、
// 周期心跳以及会话边界门控重置，与调度主链解耦。
public sealed partial class CombatRoutineService
{
    // ── 调试日志的限流门控 ──────────────────────────────────────────────
    // 全部是实例字段（不是静态的），理由见 Framework/Log/LogGates.cs 的文件头：本服务在
    // 测试与 Simulator 里会被反复构造，静态状态会串味。这些门控只被框架线程碰。
    // 跳帧检测每帧都要差分，心跳则按自己的节奏差分，所以两份基线各留一份。
    private FramePublishDiagnostics _lastPublishDiagnostics;
    private FramePublishDiagnostics _heartbeatDiagnostics;
    // 量谱那两路（丢分区 / 离谱读数）各留一份基线：它们不是跳帧，与上面那份分开差分。
    private FramePublishDiagnostics _lastGaugeDiagnostics;
    private long _observedAttempts;
    private long _processFrameCount;
    private long _observedProcessFrames;
    private int _consecutiveSkips;
    private LogPeriodicGate _heartbeatGate;
    private LogChangeGate _skipGate;
    private LogPeriodicGate _skipRateGate;
    // 量谱那两路各一对（最低间隔 + 变化门控）。丢帧那路的键是枚举的底层整数；越界那路的键是
    // **字段名**（`GaugeAnomaly` 已经是字符串，不额外分配）——按名字比较，两个不同字段的哈希碰撞
    // 才不会互相压掉一条警告。
    private LogChangeGate _gaugeDropGate;
    private LogPeriodicGate _gaugeDropRateGate;
    private LogKeyChangeGate _gaugeAnomalyGate;
    private LogPeriodicGate _gaugeAnomalyRateGate;
    private LogChangeGate _pipelineFaultGate;
    private LogPeriodicGate _pipelineFaultRateGate;
    private LogPeriodicGate _targetSelectorFaultGate;
    private LogChangeGate _executionGate;
    private LogChangeGate _actionNotUsableGate;
    private LogChangeGate _itemNotUsableGate;
    private LogKeyChangeGate _resolveMissGate;
    // 目标种类是枚举，用 int 型的 LogChangeGate：包成字符串 key 会诱使调用方写 ToString()，
    // 而那是一次每帧都会发生的装箱（实参先求值）。见 Framework/Log/LogGates.cs 的 LogOnceSet 注释。
    private LogChangeGate _targetResolveGate;
    // 目录声明把作者意图里的目标改掉时的那条 Warning（键取生效的目标种类：枚举不进 key，见上面那条注释）。
    private LogChangeGate _declaredTargetGate;
    // 时间轴两条静默 continue 各一个集合：键直接取包内的声明键（已存在的字符串），不拼新的。
    private LogOnceSet _timelineHotkeyMissGate;
    private LogOnceSet _timelineRequestMissGate;

    // 帧发布回调抛异常时的故障日志。首条记录完整堆栈，后续重复异常按类型折叠成计数，避免高频异常引发框架线程上的同步落盘与 I/O 阻塞。
    private void EmitPipelineFault(Exception exception, long monotonicMs)
    {
        var type = exception.GetType().Name;
        if (!_pipelineFaultGate.ShouldLog(type.GetHashCode(), monotonicMs, 3_000, out var suppressed))
            return;
        // 再加一道最低间隔：变化检测的固有弱点是"两种异常逐帧交替"会让它每帧都放行，
        // 而 Error 走的是同步 sink——那正好退化成"每种异常每帧一条"，与上面折叠的意图相反。
        if (!_pipelineFaultRateGate.ShouldLog(monotonicMs, 500))
            return;

        if (suppressed == 0)
            CoreLogger.Error($"CombatRoutine execution failed: {exception}");
        else
            CoreLogger.Error($"CombatRoutine execution failed with {type} {suppressed} more time(s) in the last 3s; the first occurrence's stack is above.");
    }

    // 跳帧日志：由这里按区间差分报，不在 CombatFramePublisher 里报——那里每帧计数是它的本职，
    // 在那里打日志就是 60 条/秒。这里只在"开始跳 / 跳的原因变了 / 卡住时的固定节奏重报"时出一条。
    private void EmitPublishDiagnostics(long monotonicMs)
    {
        var current = _frames.Diagnostics;
        // 这份基线每帧推进：跳帧原因要按"这一帧发生了什么"判，比整段区间更准。
        // 代价是下面不能再拿它算区间总量——所以消息里报两个数：`consecutive` 是"已经连着跳了几帧"，
        // `suppressed` 是"这段区间里被折叠掉了多少条"。
        var previous = _lastPublishDiagnostics;
        _lastPublishDiagnostics = current;

        if (current.SkippedFrames - previous.SkippedFrames <= 0)
        {
            _consecutiveSkips = 0;
            return;
        }

        _consecutiveSkips++;
        var (ordinal, reason) = DominantSkipReason(previous, current);
        // 先过最低间隔再过变化门控：反过来的话，被间隔挡下的那一次已经把"变化"消费掉了，
        // 折叠计数会被丢掉，而且那条变化要等满 3 秒才会再出现。这个顺序下变化最多晚 500ms 报。
        if (!_skipRateGate.ShouldLog(monotonicMs, 500))
            return;
        if (!_skipGate.ShouldLog(ordinal, monotonicMs, 3_000, out var suppressed))
            return;

        CoreLogger.Info($"ACR frame skip: reason={reason} consecutive={_consecutiveSkips} suppressed={suppressed}");
    }

    // 心跳：回答"整个循环还在不在跑、现在看到的是什么"。放在 ProcessFrame 而不是 RunFrame，
    // 因为 RunFrame 只在帧发布成功时才被调到——而跳帧恰恰是"什么都没发生"的头号原因，必须照样可见。
    //
    // 这个位置不在热路径上（战斗中 3 秒一次），所以是全仓唯一允许读会分配的快照
    // （ActivePlanSnapshot 的 History 是 AsReadOnly 出来的）的地方。
    private void EmitHeartbeat(long monotonicMs)
    {
        var combatActive = _auras.IsInCombat() || (IsEnabled && !IsPaused && !IsStopped);
        if (!_heartbeatGate.ShouldLog(monotonicMs, combatActive ? 3_000 : 30_000))
            return;

        var diagnostics = _frames.Diagnostics;
        var published = diagnostics.PublishedFrames - _heartbeatDiagnostics.PublishedFrames;
        var skipped = diagnostics.SkippedFrames - _heartbeatDiagnostics.SkippedFrames;
        var (_, skipReason) = DominantSkipReason(_heartbeatDiagnostics, diagnostics);
        _heartbeatDiagnostics = diagnostics;

        // 用单调的累计数，不用 `Attempts.Count`：后者是容量 64 的滚动表，涨到 64 就永远不变了，
        // 一场长一点的仗之后这个字段会一直是 0。
        var attempts = _execution.Attempts;
        var attemptDelta = _execution.SubmittedCount - _observedAttempts;
        _observedAttempts = _execution.SubmittedCount;
        // 每一次 ProcessFrame 恰好把 published 或 skipped 推进一格；回调抛异常时两个都不推进
        // （Published() 在回调之后），所以这三者的差就是"回调炸了几次"。
        // 注意别拿 attempt 增量来比——attempt 只在真的提交了动作时才涨，跟帧数不是一回事。
        var processFrames = _processFrameCount - _observedProcessFrames;
        _observedProcessFrames = _processFrameCount;
        var callbackFaults = processFrames - published - skipped;
        var drift = callbackFaults > 0 ? $" callbackFault=+{callbackFaults}" : string.Empty;

        var window = _execution.LastWindow;
        var plan = _execution.ActivePlanSnapshot;
        var last = attempts.Count > 0 ? attempts[^1] : default;
        var lastText = attempts.Count == 0
            ? "none"
            : $"{last.ActionKey.Value}/{last.ActualId}/{last.State}/cyc{last.GcdCycle}/src{last.Source}";

        // LastWindow 只在 RunFrame 里刷新：这一区间一帧都没发出去时，它是上一帧的陈旧值。
        var windowText = published == 0
            ? "stale"
            : $"gcd:{window.CanSubmitGcd} ogcd:{window.CanSubmitOgcd} cycle:{window.GcdCycle} remain:{window.GcdRemainingMs} dur:{window.GcdDurationMs} lock:{window.AnimationLockRemainingMs} weave:{window.ConfirmedWeaveCount}+{window.SubmittedWeaveReservations}/{window.AllowedWeaves} closed:{window.ClosedForCycle}";

        CoreLogger.Info(
            $"ACR heartbeat: frames=+{published}pub/+{skipped}skip attempts=+{attemptDelta}{drift} skipReason={skipReason} "
            + $"enabled={IsEnabled} paused={IsPaused} stopped={IsStopped} dead={_client.IsDead} betweenAreas={_auras.IsBetweenAreas()} inCombat={_auras.IsInCombat()} "
            + $"rotation={_rotation?.Key ?? "<none>"} epoch={_execution.Epoch} "
            + $"plan={plan?.State.ToString() ?? "Idle"}/{plan?.PlanKey ?? "-"} step={plan?.StepKey ?? "-"}#{plan?.StepIndex ?? -1} abort={plan?.AbortReason.ToString() ?? "-"} "
            + $"window[{windowText}] last={lastText} lastError={_execution.LastResult.ErrorCode} "
            + $"pull={_execution.PullWindowRemainingMs}ms "
            + $"timeline={_activeTimelineName ?? "<none>"} candidates={_timelineCandidates.Count}");
    }

    // 本区间跳帧的主导原因（增量最大的那一个）。返回稳定序号供门控判"变没变"，
    // 名字全是字符串常量，所以这条路径零分配。
    private static (int Ordinal, string Name) DominantSkipReason(in FramePublishDiagnostics before, in FramePublishDiagnostics after)
    {
        var ordinal = 0;
        var best = 0L;
        var name = "None";
        var noPlayer = after.SkippedNoPlayer - before.SkippedNoPlayer;
        if (noPlayer > best) { best = noPlayer; ordinal = 1; name = "NoPlayer"; }
        var sourceFault = after.SkippedSourceFault - before.SkippedSourceFault;
        if (sourceFault > best) { best = sourceFault; ordinal = 2; name = "SourceFault"; }
        var overflow = after.SkippedCapacityOverflow - before.SkippedCapacityOverflow;
        if (overflow > best) { best = overflow; ordinal = 3; name = "CapacityOverflow"; }
        var samplerFault = after.SkippedActionSamplerFault - before.SkippedActionSamplerFault;
        if (samplerFault > best) { best = samplerFault; ordinal = 4; name = "ActionSamplerFault"; }
        var skew = after.SkippedGenerationSkew - before.SkippedGenerationSkew;
        if (skew > best) { best = skew; ordinal = 5; name = "GenerationSkew"; }
        var enemyList = after.SkippedEnemyListFault - before.SkippedEnemyListFault;
        if (enemyList > best) { best = enemyList; ordinal = 6; name = "EnemyListFault"; }
        return (ordinal, name);
    }

    // 量谱那两路诊断**不是跳帧**，所以不走 `DominantSkipReason`：载荷结构非法只丢量谱分区（帧照发），
    // 离谱读数只记一笔报告。两者都在这里按"这一帧发生了什么"差分报出，门控顺序与跳帧那条一致
    // （先最低间隔、再变化门控），理由见 `EmitPublishDiagnostics`。
    private void EmitGaugeDiagnostics(long monotonicMs)
    {
        var current = _frames.Diagnostics;
        var previous = _lastGaugeDiagnostics;
        _lastGaugeDiagnostics = current;

        var dropped = current.DroppedInvalidGauge - previous.DroppedInvalidGauge;
        if (dropped > 0
            && _gaugeDropRateGate.ShouldLog(monotonicMs, 500)
            && _gaugeDropGate.ShouldLog((int)current.GaugeDrop, monotonicMs, 3_000, out var dropSuppressed))
        {
            // 丢掉的是"这一帧的量谱分区"，不是整帧：帧照发，量谱相关的规则这一帧不成立。
            CoreLogger.Warning($"ACR gauge dropped: reason={current.GaugeDrop} frames=+{dropped} total={current.DroppedInvalidGauge} suppressed={dropSuppressed}");
        }

        var anomalies = current.GaugeAnomalies - previous.GaugeAnomalies;
        if (anomalies > 0
            && _gaugeAnomalyRateGate.ShouldLog(monotonicMs, 500)
            && _gaugeAnomalyGate.ShouldLog(current.GaugeAnomaly ?? string.Empty, monotonicMs, 3_000, out var anomalySuppressed))
        {
            // 只报不拦：这个读数越界了，但帧已经照原样带出去了——它是"来源结构可能变了"的信号，不是判定。
            CoreLogger.Warning($"ACR gauge anomaly: field={current.GaugeAnomaly} value={current.GaugeAnomalyValue} readings=+{anomalies} total={current.GaugeAnomalies} suppressed={anomalySuppressed}");
        }
    }

    // 会话边界清门控。不清的话"每个 key 只报一次"会退化成"每个进程只报一次"——
    // 重载之后同一个 resolver 再抛异常就再也看不见了。
    private void ResetGates()
    {
        _skipGate.Reset();
        // 纯时间型的 `LogPeriodicGate`（`_skipRateGate` / 两个 `_gauge*RateGate`）不在这里清：
        // 它们自己按时间恢复，清了只会让卸载重载之后立刻多出一条。见 src/AEAssist4/Framework/AGENTS.md。
        _gaugeDropGate.Reset();
        _gaugeAnomalyGate.Reset();
        _executionGate.Reset();
        _actionNotUsableGate.Reset();
        _itemNotUsableGate.Reset();
        _resolveMissGate.Reset();
        _targetResolveGate.Reset();
        _declaredTargetGate.Reset();
        _timelineHotkeyMissGate.Reset();
        _timelineRequestMissGate.Reset();
        // 目标准入的两份会话状态：日志门控 + 视线拒绝记忆。不一起清的话，上一个 ACR 挡过的目标
        // 会在新 ACR 的前 400ms 里继续被跳过，而日志里看不出这是跨会话的残留。
        _targetAdmissionLog.Reset();
        _rejections.Reset();
        // 连续跳帧计数是状态而不是门控，但同样不能跨会话留着。
        _consecutiveSkips = 0;
    }
}
