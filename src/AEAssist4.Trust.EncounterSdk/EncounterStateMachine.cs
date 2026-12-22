namespace AEAssist4.Trust.EncounterSdk;

/// <summary>
/// 状态机条件转移委托（支持只读 ref struct <see cref="EncounterWorldView"/> 参数，零装箱）。
/// </summary>
public delegate bool EncounterStatePredicate(EncounterModule module, in EncounterWorldView world);

/// <summary>
/// 状态机中单个状态的触发器类别。
/// </summary>
internal enum EncounterStateTriggerKind : byte
{
    Timeout = 0,
    CastStart = 1,
    CastEnd = 2,
    CustomPredicate = 3
}

/// <summary>
/// 副本状态机单个不可变状态节点（在模块构造期构建，运行期只读遍历、零堆分配）。
/// </summary>
public sealed class EncounterState
{
    internal EncounterState(
        uint id,
        string name,
        string phaseId,
        float durationSec,
        EncounterStateTriggerKind triggerKind,
        uint triggerActionId)
    {
        Id = id;
        Name = name;
        PhaseId = phaseId;
        DurationSec = MathF.Max(0f, durationSec);
        TriggerKind = triggerKind;
        TriggerActionId = triggerActionId;
    }

    /// <summary>状态唯一 ID。</summary>
    public uint Id { get; }

    /// <summary>状态名称（ASCII 标识）。</summary>
    public string Name { get; }

    /// <summary>所属阶段 ID。</summary>
    public string PhaseId { get; }

    /// <summary>预计超时持续时间（秒）。</summary>
    public float DurationSec { get; }

    /// <summary>默认后继状态 ID（0 表示终态或停留在当前状态）。</summary>
    public uint NextStateId { get; internal set; }

    /// <summary>进入该状态时自动设置的场地边界（可选）。</summary>
    internal bool HasBoundsOverride { get; set; }

    /// <summary>场地边界覆盖值。</summary>
    internal SdkArenaBounds BoundsOverride { get; set; }

    internal EncounterStateTriggerKind TriggerKind { get; }
    internal uint TriggerActionId { get; }
    internal Action<EncounterModule>[] OnEnterActions { get; set; } = [];
    internal Action<EncounterModule>[] OnExitActions { get; set; } = [];
    internal EncounterStatePredicate? Predicate { get; set; }
    internal uint PredicateTargetStateId { get; set; }
}

/// <summary>
/// 副本阶段与时间轴状态机（稳态更新 0 B 堆分配）。
/// </summary>
public sealed class EncounterStateMachine
{
    private readonly EncounterState[] _states;
    private int _currentIndex = -1;
    private float _stateEnterSec;
    private float _phaseEnterSec;
    private string _currentPhaseId = string.Empty;

    internal EncounterStateMachine(EncounterState[] states)
    {
        _states = states ?? [];
    }

    /// <summary>空状态机单例。</summary>
    public static EncounterStateMachine Empty { get; } = new([]);

    /// <summary>状态机内注册的状态总数。</summary>
    public int StateCount => _states.Length;

    /// <summary>当前活跃状态；未启动或为空时为 null。</summary>
    public EncounterState? CurrentState =>
        (uint)_currentIndex < (uint)_states.Length ? _states[_currentIndex] : null;

    /// <summary>当前活跃状态 ID（未启动时为 0）。</summary>
    public uint ActiveStateId => CurrentState?.Id ?? 0u;

    /// <summary>当前活跃阶段 ID。</summary>
    public string CurrentPhaseId => _currentPhaseId;

    /// <summary>判断状态机是否已启动。</summary>
    public bool IsRunning => _currentIndex >= 0;

    /// <summary>在给定时刻启动状态机（进入首个状态）。</summary>
    public void Start(EncounterModule module, float nowSec)
    {
        if (_states.Length == 0)
            return;

        _currentIndex = -1;
        _currentPhaseId = string.Empty;
        EnterStateIndex(0, module, nowSec);
    }

    /// <summary>重置状态机到未启动状态（零堆分配）。</summary>
    public void Reset()
    {
        _currentIndex = -1;
        _stateEnterSec = 0f;
        _phaseEnterSec = 0f;
        _currentPhaseId = string.Empty;
    }

    /// <summary>获取当前状态已停留秒数。</summary>
    public float GetStateElapsedSec(float nowSec) =>
        _currentIndex >= 0 ? MathF.Max(0f, nowSec - _stateEnterSec) : 0f;

    /// <summary>获取当前阶段已持续秒数。</summary>
    public float GetPhaseElapsedSec(float nowSec) =>
        _currentIndex >= 0 ? MathF.Max(0f, nowSec - _phaseEnterSec) : 0f;

    /// <summary>每帧推进状态机转移检查（零堆分配）。</summary>
    public void Update(EncounterModule module, in EncounterWorldView world)
    {
        if (_states.Length == 0)
            return;

        if (_currentIndex < 0)
        {
            Start(module, world.NowSec);
            return;
        }

        // 单帧最多连跳 8 次防止环形配置死循环。
        for (var hops = 0; hops < 8; hops++)
        {
            var state = _states[_currentIndex];
            var nextId = EvaluateTransition(state, module, in world);
            if (nextId == 0u || nextId == state.Id)
                break;

            var nextIdx = FindStateIndex(nextId);
            if (nextIdx < 0)
                break;

            EnterStateIndex(nextIdx, module, world.NowSec);
        }
    }

    /// <summary>显式跳转到指定状态 ID。</summary>
    public bool TransitionTo(uint targetStateId, EncounterModule module, float nowSec)
    {
        var idx = FindStateIndex(targetStateId);
        if (idx < 0)
            return false;

        EnterStateIndex(idx, module, nowSec);
        return true;
    }

    /// <summary>强制切换到指定阶段 ID 的首个状态（若无对应状态则仅触发阶段切换通知）。</summary>
    public void ForcePhase(string phaseId, EncounterModule module, float nowSec)
    {
        var targetPhase = phaseId ?? string.Empty;
        for (var i = 0; i < _states.Length; i++)
        {
            if (string.Equals(_states[i].PhaseId, targetPhase, StringComparison.Ordinal))
            {
                EnterStateIndex(i, module, nowSec);
                return;
            }
        }

        if (!string.Equals(_currentPhaseId, targetPhase, StringComparison.Ordinal))
        {
            var oldPhase = _currentPhaseId;
            _currentPhaseId = targetPhase;
            _phaseEnterSec = nowSec;
            module.NotifyPhaseChanged(oldPhase, targetPhase);
        }
    }

    private uint EvaluateTransition(EncounterState state, EncounterModule module, in EncounterWorldView world)
    {
        var elapsed = world.NowSec - _stateEnterSec;

        if (state.Predicate is not null && state.Predicate(module, in world))
            return state.PredicateTargetStateId != 0u ? state.PredicateTargetStateId : state.NextStateId;

        switch (state.TriggerKind)
        {
            case EncounterStateTriggerKind.CastStart:
                if (IsActionCasting(in world, state.TriggerActionId))
                    return state.NextStateId;
                if (state.DurationSec > 0f && elapsed >= state.DurationSec)
                    return state.NextStateId;
                return 0u;

            case EncounterStateTriggerKind.CastEnd:
                if (elapsed > 0.05f && !IsActionCasting(in world, state.TriggerActionId))
                    return state.NextStateId;
                if (state.DurationSec > 0f && elapsed >= state.DurationSec)
                    return state.NextStateId;
                return 0u;

            case EncounterStateTriggerKind.CustomPredicate:
                if (state.DurationSec > 0f && elapsed >= state.DurationSec)
                    return state.NextStateId;
                return 0u;

            case EncounterStateTriggerKind.Timeout:
            default:
                if (state.DurationSec > 0f && elapsed >= state.DurationSec)
                    return state.NextStateId;
                return 0u;
        }
    }

    private static bool IsActionCasting(in EncounterWorldView world, uint actionId)
    {
        if (actionId == 0u)
            return false;

        if (world.HasPrimaryBoss && world.PrimaryBoss.IsCasting && world.PrimaryBoss.CastActionId == actionId)
            return true;

        for (var i = 0; i < world.Actors.Length; i++)
        {
            var actor = world.Actors[i];
            if (actor.IsCasting && actor.CastActionId == actionId)
                return true;
        }

        return false;
    }

    private int FindStateIndex(uint stateId)
    {
        for (var i = 0; i < _states.Length; i++)
        {
            if (_states[i].Id == stateId)
                return i;
        }
        return -1;
    }

    private void EnterStateIndex(int nextIndex, EncounterModule module, float nowSec)
    {
        var oldPhase = _currentPhaseId;
        if ((uint)_currentIndex < (uint)_states.Length)
        {
            var exitActions = _states[_currentIndex].OnExitActions;
            for (var i = 0; i < exitActions.Length; i++)
                exitActions[i](module);
        }

        _currentIndex = nextIndex;
        var nextState = _states[nextIndex];
        _stateEnterSec = nowSec;

        var newPhase = nextState.PhaseId;
        if (!string.Equals(oldPhase, newPhase, StringComparison.Ordinal))
        {
            _currentPhaseId = newPhase;
            _phaseEnterSec = nowSec;
            if (!string.IsNullOrEmpty(oldPhase))
                module.NotifyPhaseChanged(oldPhase, newPhase);
        }

        if (nextState.HasBoundsOverride)
            module.SetCurrentBounds(nextState.BoundsOverride);

        var enterActions = nextState.OnEnterActions;
        for (var i = 0; i < enterActions.Length; i++)
            enterActions[i](module);
    }
}

/// <summary>
/// 贴近 BossModReborn 风格的流式状态机构建器（仅在模块初始化期调用）。
/// </summary>
public sealed class EncounterStateMachineBuilder
{
    private readonly List<StateDraft> _drafts = new();
    private string _activePhaseId = "P1";

    /// <summary>在指定阶段作用域内声明一组状态。</summary>
    public EncounterStateMachineBuilder Phase(string phaseId, Action<EncounterStateMachineBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var prevPhase = _activePhaseId;
        _activePhaseId = string.IsNullOrWhiteSpace(phaseId) ? "P1" : phaseId;
        configure(this);
        _activePhaseId = prevPhase;
        return this;
    }

    /// <summary>声明一个通用状态节点。</summary>
    public StateBuilder State(uint id, string name, float durationSec = 0f) =>
        AddDraft(id, name, durationSec, EncounterStateTriggerKind.Timeout, 0u);

    /// <summary>声明一个按超时推进的状态节点。</summary>
    public StateBuilder Timeout(uint id, float durationSec, string name = "") =>
        AddDraft(id, name, durationSec, EncounterStateTriggerKind.Timeout, 0u);

    /// <summary>声明一个等待指定技能开始咏唱的状态节点。</summary>
    public StateBuilder CastStart(uint id, uint actionId, float expectedDelaySec, string name = "") =>
        AddDraft(id, name, expectedDelaySec, EncounterStateTriggerKind.CastStart, actionId);

    /// <summary>声明一个等待指定技能咏唱结束的状态节点。</summary>
    public StateBuilder CastEnd(uint id, uint actionId, float castDurationSec, string name = "") =>
        AddDraft(id, name, castDurationSec, EncounterStateTriggerKind.CastEnd, actionId);

    /// <summary>声明一个等待组件条件满足的状态节点。</summary>
    public StateBuilder ComponentCondition<TComponent>(
        uint id,
        float expectedDelaySec,
        Func<TComponent, bool> predicate,
        string name = "")
        where TComponent : EncounterComponent
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var builder = AddDraft(id, name, expectedDelaySec, EncounterStateTriggerKind.CustomPredicate, 0u);
        builder.TransitionWhen((module, in _) =>
        {
            var comp = module.FindComponent<TComponent>();
            return comp is not null && predicate(comp);
        });
        return builder;
    }

    /// <summary>编译生成不可变状态机实例。</summary>
    public EncounterStateMachine Build()
    {
        var states = new EncounterState[_drafts.Count];
        for (var i = 0; i < _drafts.Count; i++)
        {
            var d = _drafts[i];
            var nextId = d.ExplicitNextStateId;
            if (nextId == 0u && i + 1 < _drafts.Count && !d.IsTerminal)
                nextId = _drafts[i + 1].Id;

            var state = new EncounterState(d.Id, d.Name, d.PhaseId, d.DurationSec, d.TriggerKind, d.TriggerActionId)
            {
                NextStateId = nextId,
                HasBoundsOverride = d.HasBoundsOverride,
                BoundsOverride = d.BoundsOverride,
                OnEnterActions = d.OnEnterActions.ToArray(),
                OnExitActions = d.OnExitActions.ToArray(),
                Predicate = d.Predicate,
                PredicateTargetStateId = d.PredicateTargetStateId
            };
            states[i] = state;
        }
        return new EncounterStateMachine(states);
    }

    private StateBuilder AddDraft(
        uint id,
        string name,
        float durationSec,
        EncounterStateTriggerKind triggerKind,
        uint triggerActionId)
    {
        var draft = new StateDraft
        {
            Id = id,
            Name = name ?? string.Empty,
            PhaseId = _activePhaseId,
            DurationSec = durationSec,
            TriggerKind = triggerKind,
            TriggerActionId = triggerActionId
        };
        _drafts.Add(draft);
        return new StateBuilder(draft);
    }

    internal sealed class StateDraft
    {
        public uint Id;
        public string Name = string.Empty;
        public string PhaseId = "P1";
        public float DurationSec;
        public EncounterStateTriggerKind TriggerKind;
        public uint TriggerActionId;
        public uint ExplicitNextStateId;
        public bool IsTerminal;
        public bool HasBoundsOverride;
        public SdkArenaBounds BoundsOverride;
        public readonly List<Action<EncounterModule>> OnEnterActions = new();
        public readonly List<Action<EncounterModule>> OnExitActions = new();
        public EncounterStatePredicate? Predicate;
        public uint PredicateTargetStateId;
    }

    /// <summary>单个状态节点的流式配置器。</summary>
    public readonly struct StateBuilder
    {
        private readonly StateDraft _draft;

        internal StateBuilder(StateDraft draft) => _draft = draft;

        /// <summary>进入该状态时激活指定类型的机制组件（使用自定义工厂）。</summary>
        public StateBuilder ActivateOnEnter<TComponent>(Func<EncounterModule, TComponent> factory)
            where TComponent : EncounterComponent
        {
            ArgumentNullException.ThrowIfNull(factory);
            _draft.OnEnterActions.Add(module => module.ActivateComponent(factory(module)));
            return this;
        }

        /// <summary>进入该状态时激活指定类型的机制组件（调用接受 <see cref="EncounterModule"/> 的构造器）。</summary>
        public StateBuilder ActivateOnEnter<TComponent>()
            where TComponent : EncounterComponent
        {
            _draft.OnEnterActions.Add(static module => module.ActivateComponent<TComponent>());
            return this;
        }

        /// <summary>离开该状态时停用并移除指定类型的机制组件。</summary>
        public StateBuilder DeactivateOnExit<TComponent>()
            where TComponent : EncounterComponent
        {
            _draft.OnExitActions.Add(static module => module.DeactivateComponent<TComponent>());
            return this;
        }

        /// <summary>注册进入状态回调。</summary>
        public StateBuilder OnEnter(Action<EncounterModule> action)
        {
            ArgumentNullException.ThrowIfNull(action);
            _draft.OnEnterActions.Add(action);
            return this;
        }

        /// <summary>注册离开状态回调。</summary>
        public StateBuilder OnExit(Action<EncounterModule> action)
        {
            ArgumentNullException.ThrowIfNull(action);
            _draft.OnExitActions.Add(action);
            return this;
        }

        /// <summary>配置条件转移；若 <paramref name="nextStateId"/> 为 0 则跳转到默认下一状态。</summary>
        public StateBuilder TransitionWhen(EncounterStatePredicate predicate, uint nextStateId = 0u)
        {
            ArgumentNullException.ThrowIfNull(predicate);
            _draft.Predicate = predicate;
            _draft.PredicateTargetStateId = nextStateId;
            return this;
        }

        /// <summary>显式指定默认后继状态 ID。</summary>
        public StateBuilder Next(uint nextStateId)
        {
            _draft.ExplicitNextStateId = nextStateId;
            return this;
        }

        /// <summary>将该状态标记为终态（不自动链向后续声明状态）。</summary>
        public StateBuilder Terminal()
        {
            _draft.IsTerminal = true;
            return this;
        }

        /// <summary>进入该状态时切换场地边界。</summary>
        public StateBuilder SetBounds(SdkArenaBounds bounds)
        {
            _draft.HasBoundsOverride = true;
            _draft.BoundsOverride = bounds;
            return this;
        }
    }
}
