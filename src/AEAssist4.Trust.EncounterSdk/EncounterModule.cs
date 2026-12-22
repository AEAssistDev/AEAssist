namespace AEAssist4.Trust.EncounterSdk;

/// <summary>
/// 副本 Boss 机制模块抽象基类：持有 Pull 级跨阶段黑板、状态机与定长组件池。
/// 所有热路径（<see cref="Update"/>、<see cref="Emit"/>、24 类事件派发与 <see cref="FindComponent{T}"/>）严格 0 B 堆分配。
/// </summary>
public abstract class EncounterModule
{
    /// <summary>单个模块同时激活的最大组件数。</summary>
    public const int MaxActiveComponents = 64;

    private readonly EncounterComponent[] _components = new EncounterComponent[MaxActiveComponents];
    private int _componentCount;
    private EncounterStrategyCatalog? _strategyCatalog;
    private EncounterStrategyRuntime _activeStrategy = EncounterStrategyRuntime.Default;
    private bool _strategiesInitialized;

    /// <summary>构造副本机制模块并初始化默认场地边界与状态机。</summary>
    protected EncounterModule(SdkArenaBounds defaultBounds)
    {
        DefaultBounds = defaultBounds;
        CurrentBounds = defaultBounds;
        Blackboard = new EncounterBlackboard();
        StateMachine = BuildStateMachine();
    }

    /// <summary>Pull 级跨阶段持久黑板（仅在 <see cref="ResetRun"/> 清空）。</summary>
    public EncounterBlackboard Blackboard { get; }

    /// <summary>副本阶段与机制状态机。</summary>
    public EncounterStateMachine StateMachine { get; }

    /// <summary>默认初始场地边界。</summary>
    public SdkArenaBounds DefaultBounds { get; protected set; }

    /// <summary>当前生效场地边界。</summary>
    public SdkArenaBounds CurrentBounds { get; protected set; }

    /// <summary>当前活跃阶段 ID。</summary>
    public string CurrentPhaseId => StateMachine.CurrentPhaseId;

    /// <summary>当前激活的组件数量。</summary>
    public int ActiveComponentCount => _componentCount;

    /// <summary>当前副本声明的多攻略方案目录（未声明时零开销返回空目录）。</summary>
    public EncounterStrategyCatalog StrategyCatalog
    {
        get
        {
            EnsureStrategiesInitialized();
            return _strategyCatalog!;
        }
    }

    /// <summary>当前生效的预烘焙攻略运行态（热路径 O(1) 零堆分配查询）。</summary>
    public EncounterStrategyRuntime ActiveStrategy
    {
        get
        {
            EnsureStrategiesInitialized();
            return _activeStrategy;
        }
    }

    /// <summary>子类覆写以构建本副本状态机；默认返回空状态机。</summary>
    protected virtual EncounterStateMachine BuildStateMachine() => EncounterStateMachine.Empty;

    /// <summary>子类覆写以声明本副本支持的多套攻略预设与细粒度机制选项；普通副本无需覆写，零开销退回默认策略。</summary>
    protected virtual void DeclareStrategies(IEncounterStrategyBuilder builder) { }

    /// <summary>策略选择切换后的扩展钩子（子类可按需刷新内部缓存）。</summary>
    protected virtual void OnStrategyChanged(EncounterStrategyRuntime activeStrategy) { }

    /// <summary>应用指定副本攻略选择并即时重烘焙 <see cref="ActiveStrategy"/>；传入 null 恢复本副本默认攻略。</summary>
    public void ApplyStrategySelection(EncounterStrategySelection? selection)
    {
        EnsureStrategiesInitialized();
        _activeStrategy = _strategyCatalog!.CreateRuntime(selection);
        OnStrategyChanged(_activeStrategy);
    }

    /// <summary>子类覆写以注册整场战斗初始常驻组件（在首次初始化与 <see cref="ResetRun"/> 时调用）。</summary>
    protected virtual void OnInitializeComponents() { }

    /// <summary>模块发生阶段切换时触发的扩展钩子（已先完成不跨阶段组件的卸载）。</summary>
    protected virtual void OnPhaseChanged(string oldPhaseId, string newPhaseId) { }

    /// <summary>更新当前活跃场地边界。</summary>
    public void SetCurrentBounds(SdkArenaBounds bounds) => CurrentBounds = bounds;

    /// <summary>激活并注册一个组件实例（避免重复实例；池满时返回原实例但保持未激活）。</summary>
    public TComponent ActivateComponent<TComponent>(TComponent component)
        where TComponent : EncounterComponent
    {
        ArgumentNullException.ThrowIfNull(component);

        for (var i = 0; i < _componentCount; i++)
        {
            if (ReferenceEquals(_components[i], component))
                return component;
        }

        if (_componentCount >= MaxActiveComponents)
            return component;

        _components[_componentCount++] = component;
        component.IsActive = true;
        component.OnActivated();
        return component;
    }

    /// <summary>激活指定类型的组件（若同类型已存在则直接返回现有实例，否则通过 <c>(EncounterModule)</c> 构造）。</summary>
    public TComponent ActivateComponent<TComponent>()
        where TComponent : EncounterComponent
    {
        var existing = FindComponent<TComponent>();
        if (existing is not null)
            return existing;

        var created = (TComponent)(Activator.CreateInstance(typeof(TComponent), this)
            ?? throw new InvalidOperationException("Failed to create EncounterComponent instance."));
        return ActivateComponent(created);
    }

    /// <summary>停用并移除指定类型的首个激活组件。</summary>
    public bool DeactivateComponent<TComponent>()
        where TComponent : EncounterComponent
    {
        for (var i = 0; i < _componentCount; i++)
        {
            if (_components[i] is TComponent)
            {
                RemoveComponentAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>停用并移除指定组件实例。</summary>
    public bool DeactivateComponent(EncounterComponent component)
    {
        if (component is null)
            return false;

        for (var i = 0; i < _componentCount; i++)
        {
            if (ReferenceEquals(_components[i], component))
            {
                RemoveComponentAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>跨阶段或同阶段按类型检索首个激活组件（零堆分配）。</summary>
    public TComponent? FindComponent<TComponent>()
        where TComponent : EncounterComponent
    {
        for (var i = 0; i < _componentCount; i++)
        {
            if (_components[i] is TComponent match)
                return match;
        }
        return null;
    }

    /// <summary>整场战斗重置（清空黑板、全部组件与状态机，并重新注册初始组件）。</summary>
    public virtual void ResetRun()
    {
        for (var i = _componentCount - 1; i >= 0; i--)
        {
            var comp = _components[i];
            comp.IsActive = false;
            comp.OnDeactivated();
            comp.Reset();
            _components[i] = null!;
        }
        _componentCount = 0;

        Blackboard.ResetRun();
        StateMachine.Reset();
        CurrentBounds = DefaultBounds;
        EnsureStrategiesInitialized();
        OnInitializeComponents();
    }

    private void EnsureStrategiesInitialized()
    {
        if (_strategiesInitialized)
            return;

        _strategiesInitialized = true;
        var builder = new EncounterStrategyBuilder();
        DeclareStrategies(builder);
        _strategyCatalog = builder.Build();
        _activeStrategy = _strategyCatalog.HasStrategies
            ? _strategyCatalog.CreateRuntime(null)
            : EncounterStrategyRuntime.Default;
    }

    /// <summary>每帧推进状态机与全部激活组件（零堆分配）。</summary>
    public virtual void Update(in EncounterWorldView world)
    {
        StateMachine.Update(this, in world);

        for (var i = 0; i < _componentCount; i++)
            _components[i].Update(in world);
    }

    /// <summary>每帧向统一输出槽提交场地边界、全部组件信号与黑板雷达地标（零堆分配）。</summary>
    public virtual void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        sink.SetArenaBounds(CurrentBounds);

        for (var i = 0; i < _componentCount; i++)
            _components[i].Emit(in world, sink);

        var spatials = Blackboard.AllSpatials;
        for (var i = 0; i < spatials.Length; i++)
        {
            var marker = spatials[i];
            if (!marker.ExposeToRadar)
                continue;

            sink.SubmitRadarMarker(new SdkRadarMarkerSpec
            {
                Id = unchecked((uint)marker.TagHash) ^ (uint)marker.SpawnOrder,
                Kind = SdkRadarMarkerKind.Landmark,
                PosXZ = marker.PosXZ,
                RadiusYalms = 1.5f,
                Label = marker.RadarLabel
            });
        }
    }

    /// <summary>通知模块发生阶段切换：卸载 <c>KeepOnPhaseChange == false</c> 的组件，保留并通知跨阶段组件。</summary>
    internal void NotifyPhaseChanged(string oldPhaseId, string newPhaseId)
    {
        var write = 0;
        for (var i = 0; i < _componentCount; i++)
        {
            var comp = _components[i];
            if (!comp.KeepOnPhaseChange)
            {
                comp.IsActive = false;
                comp.OnDeactivated();
                continue;
            }

            _components[write++] = comp;
        }

        if (write < _componentCount)
            Array.Clear(_components, write, _componentCount - write);
        _componentCount = write;

        for (var i = 0; i < _componentCount; i++)
            _components[i].OnPhaseChanged(oldPhaseId, newPhaseId);

        OnPhaseChanged(oldPhaseId, newPhaseId);
    }

    private void RemoveComponentAt(int index)
    {
        var comp = _components[index];
        var remaining = _componentCount - index - 1;
        if (remaining > 0)
            Array.Copy(_components, index + 1, _components, index, remaining);
        _components[--_componentCount] = null!;
        comp.IsActive = false;
        comp.OnDeactivated();
    }

    // ─────────────────────────── 24 类事件零分配派发 ───────────────────────────

    /// <summary>派发实体生成事件。</summary>
    public void DispatchActorCreated(in EncounterActor actor, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorCreated(in actor, nowSec);
    }

    /// <summary>派发实体销毁事件。</summary>
    public void DispatchActorDestroyed(in EncounterActor actor, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorDestroyed(in actor, nowSec);
    }

    /// <summary>派发实体死亡事件。</summary>
    public void DispatchActorDeath(in EncounterActor actor, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorDeath(in actor, nowSec);
    }

    /// <summary>派发实体可选中事件。</summary>
    public void DispatchActorTargetable(in EncounterActor actor, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorTargetable(in actor, nowSec);
    }

    /// <summary>派发实体不可选中事件。</summary>
    public void DispatchActorUntargetable(in EncounterActor actor, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorUntargetable(in actor, nowSec);
    }

    /// <summary>派发实体渲染标志变化事件。</summary>
    public void DispatchActorRenderFlagsChanged(in EncounterActor actor, uint oldFlags, uint newFlags, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorRenderFlagsChanged(in actor, oldFlags, newFlags, nowSec);
    }

    /// <summary>派发状态获得事件。</summary>
    public void DispatchStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnStatusGain(in actor, in status, nowSec);
    }

    /// <summary>派发状态失去事件。</summary>
    public void DispatchStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnStatusLose(in actor, in status, nowSec);
    }

    /// <summary>派发连线建立事件。</summary>
    public void DispatchTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnTethered(in source, in tether, nowSec);
    }

    /// <summary>派发连线断开事件。</summary>
    public void DispatchUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnUntethered(in source, in tether, nowSec);
    }

    /// <summary>派发咏唱开始事件。</summary>
    public void DispatchCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnCastStarted(in caster, in cast, nowSec);
    }

    /// <summary>派发咏唱结束事件。</summary>
    public void DispatchCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnCastFinished(in caster, in cast, nowSec);
    }

    /// <summary>派发战果结算事件。</summary>
    public void DispatchEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnEventCast(in caster, in cast, nowSec);
    }

    /// <summary>派发头顶标点事件。</summary>
    public void DispatchEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnEventIcon(in actor, iconId, targetEntityId, nowSec);
    }

    /// <summary>派发特效事件。</summary>
    public void DispatchEventVfx(in EncounterActor actor, uint vfxId, ulong targetEntityId, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnEventVfx(in actor, vfxId, targetEntityId, nowSec);
    }

    /// <summary>派发事件对象状态事件。</summary>
    public void DispatchActorEState(in EncounterActor actor, ushort state, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorEState(in actor, state, nowSec);
    }

    /// <summary>派发事件对象动画事件。</summary>
    public void DispatchActorEAnim(in EncounterActor actor, ushort param1, ushort param2, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorEAnim(in actor, param1, param2, nowSec);
    }

    /// <summary>派发播放动作时间轴事件。</summary>
    public void DispatchActorPlayActionTimeline(in EncounterActor actor, ushort timelineId, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorPlayActionTimeline(in actor, timelineId, nowSec);
    }

    /// <summary>派发 NPC 喊话事件。</summary>
    public void DispatchActorNpcYell(in EncounterActor actor, ushort yellId, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorNpcYell(in actor, yellId, nowSec);
    }

    /// <summary>派发模型状态变化事件。</summary>
    public void DispatchActorModelStateChanged(in EncounterActor actor, ushort oldState, ushort newState, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorModelStateChanged(in actor, oldState, newState, nowSec);
    }

    /// <summary>派发事件状态字节变化事件。</summary>
    public void DispatchActorEventStateChanged(in EncounterActor actor, byte oldState, byte newState, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnActorEventStateChanged(in actor, oldState, newState, nowSec);
    }

    /// <summary>派发场地机关状态变化事件。</summary>
    public void DispatchMapEffect(in MapEffectEvent mapEffect)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnMapEffect(in mapEffect);
    }

    /// <summary>派发旧式场地机关事件。</summary>
    public void DispatchLegacyMapEffect(byte sequence, byte param, ReadOnlySpan<byte> data, float nowSec)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnLegacyMapEffect(sequence, param, data, nowSec);
    }

    /// <summary>派发副本导演更新事件。</summary>
    public void DispatchDirectorUpdate(in DirectorUpdateEvent directorUpdate)
    {
        for (var i = 0; i < _componentCount; i++)
            _components[i].OnDirectorUpdate(in directorUpdate);
    }
}
