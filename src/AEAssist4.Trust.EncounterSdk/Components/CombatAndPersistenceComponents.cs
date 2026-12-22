namespace AEAssist4.Trust.EncounterSdk.Components;

/// <summary>
/// 小怪转火优先级（AddsPriority）组件：按配置的 DataId 列表与权重向宿主提交高优转火目标。
/// </summary>
public sealed class AddsPriority : EncounterComponent
{
    /// <summary>最大追踪小怪种类数。</summary>
    public const int MaxTrackedDataIds = 8;

    private readonly uint[] _dataIds = new uint[MaxTrackedDataIds];
    private readonly int[] _priorities = new int[MaxTrackedDataIds];
    private int _trackedCount;

    /// <summary>构造小怪转火优先级组件。</summary>
    public AddsPriority(EncounterModule module, uint primaryAddDataId = 0u, int priority = 80)
        : base(module)
    {
        if (primaryAddDataId != 0u)
            AddTrackedDataId(primaryAddDataId, priority);
    }

    /// <summary>注册需要优先转火的小怪 DataId 与优先级。</summary>
    public bool AddTrackedDataId(uint dataId, int priority = 80)
    {
        if (dataId == 0u || _trackedCount >= MaxTrackedDataIds)
            return false;
        _dataIds[_trackedCount] = dataId;
        _priorities[_trackedCount] = priority;
        _trackedCount++;
        return true;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < world.Actors.Length; i++)
        {
            var actor = world.Actors[i];
            if (actor.IsDead || !actor.IsTargetable || !actor.IsHostile)
                continue;

            for (var k = 0; k < _trackedCount; k++)
            {
                if (actor.DataId != _dataIds[k])
                    continue;

                sink.SubmitPriorityTarget(new SdkPriorityTargetSpec
                {
                    EntityId = actor.EntityId,
                    DataId = actor.DataId,
                    Kind = SdkPriorityTargetKind.FocusAdd,
                    Priority = _priorities[k],
                    ReasonCode = "focus_add"
                });
                break;
            }
        }
    }
}

/// <summary>
/// 可康复负面状态（CleansableDebuff）组件：追踪小队成员身上的可驱散 Debuff 并提交康复提示。
/// </summary>
public sealed class CleansableDebuff : EncounterComponent
{
    /// <summary>构造可康复负面状态组件。</summary>
    public CleansableDebuff(EncounterModule module, uint statusId, byte severity = 4)
        : base(module)
    {
        StatusId = statusId;
        Severity = severity;
    }

    /// <summary>需要康复的 StatusId（0 表示匹配任意 <c>CanDispel == true</c> 的负面状态）。</summary>
    public uint StatusId { get; }

    /// <summary>严重度等级。</summary>
    public byte Severity { get; }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var affected = PartyBitMask.Empty;
        var earliestEnd = float.MaxValue;

        for (var i = 0; i < world.Statuses.Length; i++)
        {
            var st = world.Statuses[i];
            var match = StatusId != 0u ? st.StatusId == StatusId : st.CanDispel;
            if (!match || !world.TryFindPartySlot(st.TargetEntityId, out var slot))
                continue;

            affected = affected.With(slot);
            var endSec = world.NowSec + st.RemainingSec;
            if (endSec < earliestEnd)
                earliestEnd = endSec;

            sink.SubmitCombatHint(new SdkCombatHintSpec
            {
                Kind = SdkCombatHintKind.Cleanse,
                SourceEntityId = st.SourceEntityId,
                TargetEntityId = st.TargetEntityId,
                ActionOrStatusId = st.StatusId,
                TriggerAtSec = endSec,
                Severity = Severity,
                HintCode = "cleanse_debuff"
            });
        }

        if (!affected.IsEmpty)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = 8100u ^ StatusId,
                StatusId = StatusId,
                AffectedPartyMask = affected,
                ResolveAtSec = earliestEnd,
                CleanseRequired = true
            });
        }
    }
}

/// <summary>
/// 驱散敌方增益提示（DispelHint）组件：检测到敌方持有目标增益时输出驱散提示与优先驱散目标。
/// </summary>
public sealed class DispelHint : EncounterComponent
{
    /// <summary>构造敌方增益驱散提示组件。</summary>
    public DispelHint(EncounterModule module, uint buffStatusId, byte severity = 3)
        : base(module)
    {
        BuffStatusId = buffStatusId;
        Severity = severity;
    }

    /// <summary>需要驱散的敌方状态 ID。</summary>
    public uint BuffStatusId { get; }

    /// <summary>严重度等级。</summary>
    public byte Severity { get; }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < world.Statuses.Length; i++)
        {
            var st = world.Statuses[i];
            if (st.StatusId != BuffStatusId)
                continue;

            if (!world.TryFindActor(st.TargetEntityId, out var target) || !target.IsHostile)
                continue;

            sink.SubmitCombatHint(new SdkCombatHintSpec
            {
                Kind = SdkCombatHintKind.Dispel,
                SourceEntityId = target.EntityId,
                TargetEntityId = target.EntityId,
                ActionOrStatusId = BuffStatusId,
                TriggerAtSec = world.NowSec + st.RemainingSec,
                Severity = Severity,
                HintCode = "dispel_buff"
            });

            sink.SubmitPriorityTarget(new SdkPriorityTargetSpec
            {
                EntityId = target.EntityId,
                DataId = target.DataId,
                Kind = SdkPriorityTargetKind.Dispel,
                Priority = 90,
                ReasonCode = "dispel_buff"
            });
        }
    }
}

/// <summary>
/// 不可规避全屏/团血伤害（UnavoidableDamage）组件：咏唱期输出减伤与全屏伤害提示。
/// </summary>
public sealed class UnavoidableDamage : EncounterComponent
{
    private bool _active;
    private ulong _sourceEntityId;
    private float _endSec;

    /// <summary>构造全屏不可规避伤害组件。</summary>
    public UnavoidableDamage(EncounterModule module, uint actionId, byte severity = 4, string hintCode = "raidwide")
        : base(module)
    {
        ActionId = actionId;
        Severity = severity;
        HintCode = hintCode ?? "raidwide";
    }

    /// <summary>全屏伤害动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>严重度等级。</summary>
    public byte Severity { get; }

    /// <summary>ASCII 提示编码。</summary>
    public string HintCode { get; }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId)
            return;
        _active = true;
        _sourceEntityId = caster.EntityId;
        _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == ActionId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        sink.SubmitCombatHint(new SdkCombatHintSpec
        {
            Kind = SdkCombatHintKind.Raidwide,
            SourceEntityId = _sourceEntityId,
            ActionOrStatusId = ActionId,
            TriggerAtSec = _endSec,
            Severity = Severity,
            HintCode = HintCode
        });
    }
}

/// <summary>
/// 跨阶段持久物件追踪器（<see cref="KeepOnPhaseChange"/> 默认为 <c>true</c>）：
/// 自动监听指定 DataId 的生成/状态变化并写入 <see cref="EncounterBlackboard"/> 空间注册表与 2D 雷达标注。
/// 典型用例：绝巴哈 P1 坦克引导的 3 个拘束器在 P3/P4/P5 持续读取并排序。
/// </summary>
public sealed class PersistentObjectTracker : EncounterComponent
{
    private static readonly string[] DefaultLabels =
    [
        "OBJ-1", "OBJ-2", "OBJ-3", "OBJ-4", "OBJ-5", "OBJ-6", "OBJ-7", "OBJ-8",
        "OBJ-9", "OBJ-10", "OBJ-11", "OBJ-12", "OBJ-13", "OBJ-14", "OBJ-15", "OBJ-16"
    ];

    private readonly string[] _radarLabels;
    private int _seenCount;

    /// <summary>构造跨阶段持久物件追踪器。</summary>
    public PersistentObjectTracker(
        EncounterModule module,
        uint trackedDataId,
        string spatialTag,
        bool exposeToRadar = true,
        string[]? customRadarLabels = null,
        bool removeOnDestroy = false,
        bool updatePositionEveryFrame = false)
        : base(module)
    {
        TrackedDataId = trackedDataId;
        SpatialTag = string.IsNullOrWhiteSpace(spatialTag) ? "persistent_object" : spatialTag;
        ExposeToRadar = exposeToRadar;
        _radarLabels = customRadarLabels is { Length: > 0 } ? customRadarLabels : DefaultLabels;
        RemoveOnDestroy = removeOnDestroy;
        UpdatePositionEveryFrame = updatePositionEveryFrame;
    }

    /// <summary>追踪目标实体的 DataId。</summary>
    public uint TrackedDataId { get; }

    /// <summary>写入黑板空间注册表的标签名。</summary>
    public string SpatialTag { get; }

    /// <summary>是否自动暴露给 2D 战术雷达。</summary>
    public bool ExposeToRadar { get; }

    /// <summary>实体销毁时是否从黑板移除（默认 false，跨阶段保留坐标）。</summary>
    public bool RemoveOnDestroy { get; }

    /// <summary>是否每帧刷新已有实体的最新坐标。</summary>
    public bool UpdatePositionEveryFrame { get; }

    /// <summary>累计观测到的转阶段次数（便于跨阶段诊断与验证）。</summary>
    public int PhaseChangeCount { get; private set; }

    /// <summary>跨阶段永久保留，不因转阶段被自动卸载。</summary>
    public override bool KeepOnPhaseChange => true;

    /// <inheritdoc />
    public override void Reset()
    {
        _seenCount = 0;
        PhaseChangeCount = 0;
    }

    /// <inheritdoc />
    public override void OnPhaseChanged(string oldPhaseId, string newPhaseId)
    {
        PhaseChangeCount++;
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId != TrackedDataId)
            return;
        RecordOrUpdate(in actor, Module.CurrentPhaseId, nowSec);
    }

    /// <inheritdoc />
    public override void OnActorEState(in EncounterActor actor, ushort state, float nowSec)
    {
        if (actor.DataId != TrackedDataId)
            return;
        RecordOrUpdate(in actor, Module.CurrentPhaseId, nowSec, flags: state);
    }

    /// <inheritdoc />
    public override void OnActorDestroyed(in EncounterActor actor, float nowSec)
    {
        if (RemoveOnDestroy && actor.DataId == TrackedDataId)
            Blackboard.RemoveSpatialByEntity(actor.EntityId);
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = 0; i < world.Actors.Length; i++)
        {
            var actor = world.Actors[i];
            if (actor.DataId != TrackedDataId)
                continue;

            var exists = Blackboard.TryGetSpatialByEntity(actor.EntityId, out _);
            if (!exists || UpdatePositionEveryFrame)
                RecordOrUpdate(in actor, world.PhaseId, world.NowSec);
        }
    }

    private void RecordOrUpdate(in EncounterActor actor, string phaseId, float nowSec, uint flags = 0u)
    {
        string? label = null;
        if (!Blackboard.TryGetSpatialByEntity(actor.EntityId, out _))
        {
            var idx = _seenCount < _radarLabels.Length ? _seenCount : _radarLabels.Length - 1;
            label = _radarLabels[idx];
            _seenCount++;
        }

        Blackboard.UpsertSpatialByEntity(
            SpatialTag,
            actor.EntityId,
            actor.DataId,
            actor.PosXZ,
            actor.FacingRad,
            phaseId,
            nowSec,
            flags,
            ExposeToRadar,
            label);
    }
}
