using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;

namespace AEAssist4.Trust;

/// <summary>外层自动刷本循环状态机所处状态。</summary>
public enum DutyCycleState : byte
{
    /// <summary>已停止。</summary>
    Stopped = 0,

    /// <summary>按玩家等级段与目录选择目标副本。</summary>
    SelectingDuty = 1,

    /// <summary>进本前战备（最强装备、耐久修理、魔晶石精炼）。</summary>
    Preparing = 2,

    /// <summary>按入口模式（Trust/DutySupport/DutyFinder）发起排本。</summary>
    Queueing = 3,

    /// <summary>等待匹配或进本确认窗弹出。</summary>
    WaitingForMatch = 4,

    /// <summary>已确认排本，等待切入副本。</summary>
    EnteringDuty = 5,

    /// <summary>已在副本中，交由 <see cref="DungeonFlowEngine"/> 执行单局流程。</summary>
    RunningDuty = 6,

    /// <summary>通关后战利品掷骰与地面补开剩余宝箱。</summary>
    PostDutyLooting = 7,

    /// <summary>通关后等待退本延迟倒计时。</summary>
    WaitingExitDelay = 8,

    /// <summary>发起退本并等待切出副本。</summary>
    LeavingDuty = 9,

    /// <summary>两轮之间的冷却间隔。</summary>
    CooldownBetweenRuns = 10,

    /// <summary>已达成目标刷本次数正常结束。</summary>
    Finished = 11,

    /// <summary>无可匹配副本或配置错误导致停止。</summary>
    Error = 12
}

/// <summary>亲信战友候选队员等级信息（用于均衡练级 / 最低等级优先编队计算）。</summary>
public readonly record struct TrustMemberCandidate(byte MemberId, byte Level);

/// <summary>外层刷本循环单帧输入上下文。</summary>
public readonly struct DutyCycleFrameContext
{
    /// <summary>玩家当前等级。</summary>
    public byte PlayerLevel { get; init; }

    /// <summary>单局副本流程所需帧上下文。</summary>
    public DungeonFlowFrameContext FlowContext { get; init; }

    /// <summary>可选当前亲信候选队员等级表（为空时由客户端默认阵容兜底）。</summary>
    public ReadOnlyMemory<TrustMemberCandidate> TrustCandidates { get; init; }

    /// <summary>玩家当前职业职能（供 v3 流式副本流程职能矩阵使用）。</summary>
    public JobRole PlayerRole { get; init; }
}

/// <summary>外层刷本循环单帧决策输出。</summary>
public readonly record struct DutyCycleTickOutput(
    DutyCycleState State,
    uint SelectedTerritoryId,
    uint SelectedConditionId,
    int CompletedRuns,
    int TargetRuns,
    DungeonFlowStepOutput FlowOutput,
    MacroMovementRequest MacroMovement);

/// <summary>
/// 外层自动刷本循环编排状态机：
/// 按玩家等级段选本 → 进本前战备 → 按 <see cref="DutyEntryMode"/>（Trust / DutySupport / DutyFinder）发起排本并自动确认 →
/// 进本后切入 <see cref="DungeonFlowEngine"/> → 通关后自动掷骰、地面补开宝箱与延迟退本 → 计数并循环下一轮。
/// </summary>
public sealed class DutyCycleOrchestrator
{
    private const float QueueRetryIntervalSec = 5.0f;
    private const float BetweenRunsCooldownSec = 3.0f;

    private readonly BuiltInDungeonCatalog _catalog;
    private readonly IMemApiDuty _duty;
    private readonly IMemApiDutyControl _dutyControl;
    private readonly PrepAndRecoveryService _prepAndRecovery;
    private readonly DungeonFlowEngine _flowEngine;
    private readonly IClock _clock;
    private readonly TrustPackLoader? _packLoader;
    private readonly PendingLootItem[] _lootScratch = new PendingLootItem[16];
    private readonly byte[] _rosterScratch = new byte[3];

    private DutyRunPlan _plan = TrustSettings.CreateDefaultRunPlan();
    private DutyCycleState _state = DutyCycleState.Stopped;
    private DungeonManifest? _selectedManifest;
    private uint _selectedConditionId;
    private int _completedRuns;
    private float _stateEnteredSec;
    private float _lastQueueAttemptSec = float.NegativeInfinity;
    private bool _abortedCurrentRun;

    /// <summary>构造外层刷本循环编排器。</summary>
    public DutyCycleOrchestrator(
        BuiltInDungeonCatalog catalog,
        IMemApiDuty duty,
        IMemApiDutyControl dutyControl,
        PrepAndRecoveryService prepAndRecovery,
        DungeonFlowEngine flowEngine,
        IClock clock,
        TrustPackLoader? packLoader = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _duty = duty ?? throw new ArgumentNullException(nameof(duty));
        _dutyControl = dutyControl ?? throw new ArgumentNullException(nameof(dutyControl));
        _prepAndRecovery = prepAndRecovery ?? throw new ArgumentNullException(nameof(prepAndRecovery));
        _flowEngine = flowEngine ?? throw new ArgumentNullException(nameof(flowEngine));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _packLoader = packLoader;
    }

    /// <summary>当前刷本循环状态。</summary>
    public DutyCycleState State => _state;

    /// <summary>已完成刷本次数。</summary>
    public int CompletedRuns => _completedRuns;

    /// <summary>当前选中的副本清单。</summary>
    public DungeonManifest? SelectedManifest => _selectedManifest;

    /// <summary>最近一次战备执行摘要。</summary>
    public PreDutyPrepSummary? LastPrepSummary { get; private set; }

    /// <summary>启动外层刷本循环。</summary>
    public void Start(DutyRunPlan plan)
    {
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _plan.Normalize();
        _completedRuns = 0;
        _selectedManifest = null;
        _selectedConditionId = 0;
        _abortedCurrentRun = false;
        _lastQueueAttemptSec = float.NegativeInfinity;
        TransitionTo(DutyCycleState.SelectingDuty, _clock.ElapsedMs / 1000f);
    }

    /// <summary>立即停止刷本循环并释放单局步骤机。</summary>
    public void Stop()
    {
        _flowEngine.Stop();
        _state = DutyCycleState.Stopped;
    }

    /// <summary>
    /// 按玩家等级从当前刷本方案的 <see cref="DutyRunPlan.LevelBandRules"/> 与目录解析目标副本清单。
    /// </summary>
    public bool TrySelectDutyForLevel(
        DutyRunPlan plan,
        byte playerLevel,
        out DungeonManifest manifest,
        out uint contentFinderConditionId)
    {
        ArgumentNullException.ThrowIfNull(plan);

        // 1. 优先匹配用户配置的等级段规则（自上而下首条命中）。
        for (var i = 0; i < plan.LevelBandRules.Count; i++)
        {
            var rule = plan.LevelBandRules[i];
            if (!rule.MatchesLevel(playerLevel))
                continue;

            if (rule.TerritoryId != 0 && _catalog.TryGetByTerritory(rule.TerritoryId, out var byTerr))
            {
                manifest = byTerr;
                contentFinderConditionId = rule.ContentFinderConditionId != 0
                    ? rule.ContentFinderConditionId
                    : byTerr.ContentFinderConditionId;
                return contentFinderConditionId != 0;
            }

            if (!string.IsNullOrWhiteSpace(rule.DutyKey) && _catalog.TryGetByDutyKey(rule.DutyKey, out var byKey))
            {
                manifest = byKey;
                contentFinderConditionId = rule.ContentFinderConditionId != 0
                    ? rule.ContentFinderConditionId
                    : byKey.ContentFinderConditionId;
                return contentFinderConditionId != 0;
            }
        }

        // 2. 回退目录中满足等级且支持当前入口模式的最高等级副本。
        var all = _catalog.GetAllManifests();
        DungeonManifest? best = null;
        for (var i = 0; i < all.Count; i++)
        {
            var candidate = all[i];
            if (playerLevel < candidate.MinLevel)
                continue;
            if (!SupportsEntryMode(candidate, plan.EntryMode))
                continue;
            if (best is null || candidate.MinLevel >= best.MinLevel)
                best = candidate;
        }

        if (best is not null && best.ContentFinderConditionId != 0)
        {
            manifest = best;
            contentFinderConditionId = best.ContentFinderConditionId;
            return true;
        }

        manifest = null!;
        contentFinderConditionId = 0;
        return false;
    }

    /// <summary>按亲信编队策略解析最多 3 名亲信战友 ID 写入目标缓冲区。</summary>
    public int ResolveTrustRoster(
        DutyRunPlan plan,
        ReadOnlySpan<TrustMemberCandidate> candidates,
        Span<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (destination.IsEmpty)
            return 0;

        if (plan.RosterStrategy == TrustRosterStrategy.FixedRoster)
        {
            var count = Math.Min(plan.FixedTrustMemberIds.Count, destination.Length);
            for (var i = 0; i < count; i++)
                destination[i] = plan.FixedTrustMemberIds[i];
            return count;
        }

        if (candidates.IsEmpty)
            return 0;

        Span<TrustMemberCandidate> sorted = stackalloc TrustMemberCandidate[Math.Min(candidates.Length, 16)];
        var n = sorted.Length;
        for (var i = 0; i < n; i++)
            sorted[i] = candidates[i];

        // 插入排序：LowestLevelFirst 与 BalancedLeveling 均优先将最低等级的队员排在前面，
        // BalancedLeveling 额外偏向同级时按编号均衡轮转。
        for (var i = 1; i < n; i++)
        {
            var key = sorted[i];
            var j = i - 1;
            while (j >= 0 && CompareCandidate(sorted[j], key, plan.RosterStrategy) > 0)
            {
                sorted[j + 1] = sorted[j];
                j--;
            }

            sorted[j + 1] = key;
        }

        var take = Math.Min(n, destination.Length);
        for (var i = 0; i < take; i++)
            destination[i] = sorted[i].MemberId;
        return take;
    }

    /// <summary>每帧推进外层刷本循环状态机。</summary>
    public DutyCycleTickOutput Update(in DutyCycleFrameContext ctx)
    {
        var nowSec = _clock.ElapsedMs / 1000f;

        if (_state is DutyCycleState.Stopped or DutyCycleState.Finished or DutyCycleState.Error)
            return BuildOutput(default, MacroMovementRequest.None);

        // 若已在副本外却处于运行态，归位重新选本。
        var inDuty = _duty.IsBoundByDuty();

        switch (_state)
        {
            case DutyCycleState.SelectingDuty:
            {
                if (_plan.TargetRunCount > 0 && _completedRuns >= _plan.TargetRunCount)
                {
                    TransitionTo(DutyCycleState.Finished, nowSec);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                // 若启动时人已在副本中，优先按 TrustPackLoader 加载流式 C# 副本流程，否则回退 BuiltInDungeonCatalog。
                if (inDuty)
                {
                    var currentTerr = _duty.GetCurrentTerritoryId();
                    var role = ctx.PlayerRole != JobRole.None ? ctx.PlayerRole : ctx.FlowContext.PlayerRole;
                    if (currentTerr != 0
                        && _packLoader is not null
                        && _packLoader.TryCreateFlow(currentTerr, out var packFlow, out _)
                        && packFlow is not null)
                    {
                        _selectedManifest = null;
                        _flowEngine.StartDungeonFlow(packFlow, _plan, ctx.FlowContext.PlayerPosition, role);
                        TransitionTo(DutyCycleState.RunningDuty, nowSec);
                        return BuildOutput(default, MacroMovementRequest.None);
                    }

                    if (_catalog.TryGetByTerritory(currentTerr, out var activeManifest))
                    {
                        _selectedManifest = activeManifest;
                        _selectedConditionId = activeManifest.ContentFinderConditionId;
                        _flowEngine.StartDungeon(activeManifest, _plan, ctx.FlowContext.PlayerPosition);
                        TransitionTo(DutyCycleState.RunningDuty, nowSec);
                        return BuildOutput(default, MacroMovementRequest.None);
                    }
                }

                if (!TrySelectDutyForLevel(_plan, ctx.PlayerLevel, out var manifest, out var conditionId))
                {
                    TransitionTo(DutyCycleState.Error, nowSec);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                _selectedManifest = manifest;
                _selectedConditionId = conditionId;
                _abortedCurrentRun = false;
                TransitionTo(DutyCycleState.Preparing, nowSec);
                return BuildOutput(default, MacroMovementRequest.None);
            }

            case DutyCycleState.Preparing:
            {
                if (ctx.FlowContext.IsBetweenAreas || _dutyControl.IsInCutscene())
                    return BuildOutput(default, MacroMovementRequest.None);

                LastPrepSummary = _prepAndRecovery.ExecutePreDutyPrep(_plan);
                TransitionTo(DutyCycleState.Queueing, nowSec);
                return BuildOutput(default, MacroMovementRequest.None);
            }

            case DutyCycleState.Queueing:
            {
                if (inDuty)
                {
                    var role = ctx.PlayerRole != JobRole.None ? ctx.PlayerRole : ctx.FlowContext.PlayerRole;
                    EnterRunningDuty(ctx.FlowContext.PlayerPosition, nowSec, role);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                if (_dutyControl.IsDutyConfirmOpen())
                {
                    if (_dutyControl.TryConfirmDuty())
                        TransitionTo(DutyCycleState.EnteringDuty, nowSec);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                if ((nowSec - _lastQueueAttemptSec) >= QueueRetryIntervalSec)
                {
                    _lastQueueAttemptSec = nowSec;
                    if (TryDispatchQueue(_selectedConditionId, ctx.TrustCandidates.Span))
                        TransitionTo(DutyCycleState.WaitingForMatch, nowSec);
                }

                return BuildOutput(default, MacroMovementRequest.None);
            }

            case DutyCycleState.WaitingForMatch:
            {
                if (inDuty)
                {
                    var role = ctx.PlayerRole != JobRole.None ? ctx.PlayerRole : ctx.FlowContext.PlayerRole;
                    EnterRunningDuty(ctx.FlowContext.PlayerPosition, nowSec, role);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                if (_dutyControl.IsDutyConfirmOpen())
                {
                    if (_dutyControl.TryConfirmDuty())
                        TransitionTo(DutyCycleState.EnteringDuty, nowSec);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                var qState = _dutyControl.GetQueueState();
                if (qState == DutyQueueState.Entering)
                {
                    TransitionTo(DutyCycleState.EnteringDuty, nowSec);
                }
                else if (qState == DutyQueueState.Idle && (nowSec - _stateEnteredSec) >= QueueRetryIntervalSec)
                {
                    TransitionTo(DutyCycleState.Queueing, nowSec);
                }

                return BuildOutput(default, MacroMovementRequest.None);
            }

            case DutyCycleState.EnteringDuty:
            {
                if (inDuty)
                {
                    var role = ctx.PlayerRole != JobRole.None ? ctx.PlayerRole : ctx.FlowContext.PlayerRole;
                    EnterRunningDuty(ctx.FlowContext.PlayerPosition, nowSec, role);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                if (_dutyControl.IsDutyConfirmOpen())
                    _dutyControl.TryConfirmDuty();

                return BuildOutput(default, MacroMovementRequest.None);
            }

            case DutyCycleState.RunningDuty:
            {
                if (!inDuty)
                {
                    _flowEngine.Stop();
                    TransitionTo(DutyCycleState.CooldownBetweenRuns, nowSec);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                RollPendingLootIfConfigured();

                var flowContext = ctx.FlowContext;
                var flowOut = _flowEngine.Update(in flowContext);
                if (flowOut.State == DungeonFlowState.Completed || _duty.IsOver())
                {
                    _abortedCurrentRun = false;
                    TransitionTo(DutyCycleState.PostDutyLooting, nowSec);
                    return BuildOutput(flowOut, MacroMovementRequest.None);
                }

                if (flowOut.State == DungeonFlowState.Aborted || flowOut.ShouldAbortDuty)
                {
                    _abortedCurrentRun = true;
                    _flowEngine.Stop();
                    TransitionTo(DutyCycleState.LeavingDuty, nowSec);
                    return BuildOutput(flowOut, MacroMovementRequest.None);
                }

                return BuildOutput(flowOut, flowOut.MacroMovement);
            }

            case DutyCycleState.PostDutyLooting:
            {
                if (!inDuty)
                {
                    OnDutyExited(nowSec);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                RollPendingLootIfConfigured();

                if (_flowEngine.TrySweepPostDutyChests(ctx.FlowContext.PlayerPosition, out var chestMacro))
                    return BuildOutput(default, chestMacro);

                TransitionTo(DutyCycleState.WaitingExitDelay, nowSec);
                return BuildOutput(default, MacroMovementRequest.None);
            }

            case DutyCycleState.WaitingExitDelay:
            {
                if (!inDuty)
                {
                    OnDutyExited(nowSec);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                RollPendingLootIfConfigured();

                if ((nowSec - _stateEnteredSec) >= _plan.ExitDutyDelaySec)
                    TransitionTo(DutyCycleState.LeavingDuty, nowSec);

                return BuildOutput(default, MacroMovementRequest.None);
            }

            case DutyCycleState.LeavingDuty:
            {
                if (!inDuty)
                {
                    OnDutyExited(nowSec);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                if (_prepAndRecovery.TryConsumeHumanJitterSlot())
                    _dutyControl.TryLeaveDuty(forced: _abortedCurrentRun);

                return BuildOutput(default, MacroMovementRequest.None);
            }

            case DutyCycleState.CooldownBetweenRuns:
            {
                if (ctx.FlowContext.IsBetweenAreas || inDuty)
                    return BuildOutput(default, MacroMovementRequest.None);

                if (_plan.TargetRunCount > 0 && _completedRuns >= _plan.TargetRunCount)
                {
                    TransitionTo(DutyCycleState.Finished, nowSec);
                    return BuildOutput(default, MacroMovementRequest.None);
                }

                if ((nowSec - _stateEnteredSec) >= BetweenRunsCooldownSec)
                    TransitionTo(DutyCycleState.SelectingDuty, nowSec);

                return BuildOutput(default, MacroMovementRequest.None);
            }

            default:
                return BuildOutput(default, MacroMovementRequest.None);
        }
    }

    private bool TryDispatchQueue(uint conditionId, ReadOnlySpan<TrustMemberCandidate> candidates)
    {
        if (conditionId == 0)
            return false;

        return _plan.EntryMode switch
        {
            DutyEntryMode.Trust => QueueTrust(conditionId, candidates),
            DutyEntryMode.DutySupport => _dutyControl.TryQueueDutySupport(conditionId),
            DutyEntryMode.DutyFinder => _dutyControl.TryQueueRegularDuty(conditionId, _plan.ToDutyQueueOptions()),
            _ => false
        };
    }

    private bool QueueTrust(uint conditionId, ReadOnlySpan<TrustMemberCandidate> candidates)
    {
        var count = ResolveTrustRoster(_plan, candidates, _rosterScratch);
        return _dutyControl.TryQueueTrustDuty(conditionId, _rosterScratch.AsSpan(0, count));
    }

    private void EnterRunningDuty(Vector3 playerPos, float nowSec, JobRole playerRole = JobRole.None)
    {
        var activeTerr = _duty.GetCurrentTerritoryId();
        if ((activeTerr != 0 || _selectedConditionId != 0)
            && _packLoader is not null
            && _packLoader.TryCreateFlow(activeTerr, out var packFlow, out _, _selectedConditionId)
            && packFlow is not null)
        {
            _flowEngine.StartDungeonFlow(packFlow, _plan, playerPos, playerRole);
            TransitionTo(DutyCycleState.RunningDuty, nowSec);
            return;
        }

        if (_selectedManifest is null || (activeTerr != 0 && _selectedManifest.TerritoryId != activeTerr))
        {
            if (activeTerr != 0 && _catalog.TryGetByTerritory(activeTerr, out var loaded))
                _selectedManifest = loaded;
        }

        if (_selectedManifest is not null)
            _flowEngine.StartDungeon(_selectedManifest, _plan, playerPos);

        TransitionTo(DutyCycleState.RunningDuty, nowSec);
    }

    private void OnDutyExited(float nowSec)
    {
        _flowEngine.Stop();
        if (!_abortedCurrentRun)
            _completedRuns++;

        _abortedCurrentRun = false;

        if (_plan.TargetRunCount > 0 && _completedRuns >= _plan.TargetRunCount)
            TransitionTo(DutyCycleState.Finished, nowSec);
        else
            TransitionTo(DutyCycleState.CooldownBetweenRuns, nowSec);
    }

    private void RollPendingLootIfConfigured()
    {
        if (_plan.LootRule == TrustLootRule.Ignore)
            return;

        var count = _dutyControl.CopyPendingLoot(_lootScratch);
        for (var i = 0; i < count; i++)
        {
            ref readonly var item = ref _lootScratch[i];
            if (item.AlreadyRolled)
                continue;

            LootRollAction? action = _plan.LootRule switch
            {
                TrustLootRule.NeedThenGreed => item.CanNeed ? LootRollAction.Need : item.CanGreed ? LootRollAction.Greed : null,
                TrustLootRule.GreedOnly => item.CanGreed ? LootRollAction.Greed : null,
                TrustLootRule.PassAll => item.CanPass ? LootRollAction.Pass : null,
                _ => null
            };

            if (action is { } roll && _prepAndRecovery.TryConsumeHumanJitterSlot())
            {
                _dutyControl.TryRollLoot(item.Index, roll);
                break;
            }
        }
    }

    private void TransitionTo(DutyCycleState next, float nowSec)
    {
        _state = next;
        _stateEnteredSec = nowSec;
    }

    private DutyCycleTickOutput BuildOutput(in DungeonFlowStepOutput flowOut, in MacroMovementRequest macro) =>
        new(
            _state,
            _selectedManifest?.TerritoryId ?? 0u,
            _selectedConditionId,
            _completedRuns,
            _plan.TargetRunCount,
            flowOut,
            macro);

    private static bool SupportsEntryMode(DungeonManifest manifest, DutyEntryMode mode) => mode switch
    {
        DutyEntryMode.Trust => manifest.SupportsTrust,
        DutyEntryMode.DutySupport => manifest.SupportsDutySupport,
        DutyEntryMode.DutyFinder => manifest.SupportsDutyFinder,
        _ => true
    };

    private static int CompareCandidate(TrustMemberCandidate a, TrustMemberCandidate b, TrustRosterStrategy strategy)
    {
        var lvlCmp = a.Level.CompareTo(b.Level);
        if (lvlCmp != 0)
            return lvlCmp;

        return strategy == TrustRosterStrategy.BalancedLeveling
            ? a.MemberId.CompareTo(b.MemberId)
            : b.MemberId.CompareTo(a.MemberId);
    }
}
