using System.Numerics;

namespace AEAssist4.Trust.EncounterSdk.Components;

/// <summary>
/// 单个通用 AOE 实例描述（值类型，零堆分配）。
/// </summary>
public readonly struct AoeInstance
{
    /// <summary>稳定实例 ID。</summary>
    public uint Id { get; init; }

    /// <summary>几何形状类别。</summary>
    public SdkHazardShape Shape { get; init; }

    /// <summary>中心或原点（X, Z）。</summary>
    public Vector2 OriginXZ { get; init; }

    /// <summary>朝向弧度。</summary>
    public float FacingRad { get; init; }

    /// <summary>主尺寸（半径 / 外径 / 前向长度）。</summary>
    public float Param1 { get; init; }

    /// <summary>次尺寸（内径 / 半角 / 半宽）。</summary>
    public float Param2 { get; init; }

    /// <summary>第三尺寸（后向长度）。</summary>
    public float Param3 { get; init; }

    /// <summary>生效起始时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>结算过期时刻（秒）。</summary>
    public float ActivationSec { get; init; }

    /// <summary>归属实体 ID。</summary>
    public ulong OwnerEntityId { get; init; }

    /// <summary>归属确定性层级。</summary>
    public SdkHazardCertainty Certainty { get; init; }

    /// <summary>危险权重。</summary>
    public float DangerWeight { get; init; }

    /// <summary>是否为穿尾连波。</summary>
    public bool IsTrailingWave { get; init; }

    /// <summary>ActionEffect 确认时刻（秒）。</summary>
    public float ActionEffectConfirmedAtSec { get; init; }

    /// <summary>转换为标准 <see cref="SdkHazardSpec"/>。</summary>
    public SdkHazardSpec ToHazardSpec() =>
        new()
        {
            Id = Id,
            Shape = Shape,
            Certainty = Certainty,
            OriginXZ = OriginXZ,
            FacingRad = FacingRad,
            Param1 = Param1,
            Param2 = Param2,
            Param3 = Param3,
            OwnerEntityId = OwnerEntityId,
            StartSec = StartSec,
            EndSec = ActivationSec,
            DangerWeight = DangerWeight > 0f ? DangerWeight : 1f,
            IsTrailingWave = IsTrailingWave,
            ActionEffectConfirmedAtSec = ActionEffectConfirmedAtSec
        };
}

/// <summary>
/// 通用 AOE 队列管理组件（预分配 32 槽，支持自定义子类推入/弹出与自动过期，零堆分配）。
/// </summary>
public class GenericAoes : EncounterComponent
{
    /// <summary>同时追踪的最大 AOE 槽位数。</summary>
    public const int MaxAoes = 32;

    private readonly AoeInstance[] _aoes = new AoeInstance[MaxAoes];
    private int _count;

    /// <summary>构造通用 AOE 组件。</summary>
    public GenericAoes(EncounterModule module, uint watchedActionId = 0u)
        : base(module)
    {
        WatchedActionId = watchedActionId;
    }

    /// <summary>可选关联动作 ID（用于计次或事件过滤）。</summary>
    public uint WatchedActionId { get; }

    /// <summary>当前活跃 AOE 数量。</summary>
    public int ActiveCount => _count;

    /// <summary>累计结算次数。</summary>
    public int NumCasts { get; protected set; }

    /// <summary>当前活跃 AOE 只读切片。</summary>
    public ReadOnlySpan<AoeInstance> ActiveAoes => _aoes.AsSpan(0, _count);

    /// <summary>追加一条活跃 AOE（槽满时返回 false）。</summary>
    public bool AddAoe(in AoeInstance instance)
    {
        if (_count >= MaxAoes)
            return false;
        _aoes[_count++] = instance;
        return true;
    }

    /// <summary>按施放者实体 ID 移除首个匹配的 AOE。</summary>
    public bool RemoveFirstByOwner(ulong ownerEntityId)
    {
        for (var i = 0; i < _count; i++)
        {
            if (_aoes[i].OwnerEntityId != ownerEntityId)
                continue;
            RemoveAt(i);
            return true;
        }
        return false;
    }

    /// <summary>移除指定索引的 AOE。</summary>
    protected void RemoveAt(int index)
    {
        var remaining = _count - index - 1;
        if (remaining > 0)
            Array.Copy(_aoes, index + 1, _aoes, index, remaining);
        _aoes[--_count] = default;
    }

    /// <summary>清空全部活跃 AOE。</summary>
    public void ClearAoes()
    {
        Array.Clear(_aoes, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void Reset()
    {
        ClearAoes();
        NumCasts = 0;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (WatchedActionId != 0u && cast.ActionId == WatchedActionId)
            NumCasts++;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (_aoes[i].ActivationSec > 0f && world.NowSec > _aoes[i].ActivationSec + 0.15f)
                RemoveAt(i);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
            sink.SubmitHazard(_aoes[i].ToHazardSpec());
    }
}

/// <summary>
/// 标准咏唱型 AOE 组件：监听指定 <see cref="ActionId"/> 的开始与结束咏唱，提交对应形状危险原语。
/// </summary>
public class StandardCastAoe : GenericAoes
{
    private readonly bool _useCastLocation;

    /// <summary>构造标准咏唱 AOE 组件。</summary>
    public StandardCastAoe(
        EncounterModule module,
        uint actionId,
        SdkHazardShape shape,
        float param1,
        float param2 = 0f,
        float param3 = 0f,
        bool useCastLocation = false,
        int maxCasts = 16,
        float dangerWeight = 1f)
        : base(module, actionId)
    {
        ActionId = actionId;
        Shape = shape;
        Param1 = MathF.Max(0f, param1);
        Param2 = MathF.Max(0f, param2);
        Param3 = MathF.Max(0f, param3);
        _useCastLocation = useCastLocation;
        MaxCasts = Math.Clamp(maxCasts, 1, MaxAoes);
        DangerWeight = dangerWeight > 0f ? dangerWeight : 1f;
    }

    /// <summary>监听的技能动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>危险几何形状。</summary>
    public SdkHazardShape Shape { get; }

    /// <summary>主尺寸参数。</summary>
    public float Param1 { get; }

    /// <summary>次尺寸参数。</summary>
    public float Param2 { get; }

    /// <summary>第三尺寸参数。</summary>
    public float Param3 { get; }

    /// <summary>最大并发咏唱数量。</summary>
    public int MaxCasts { get; }

    /// <summary>危险权重。</summary>
    public float DangerWeight { get; }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId || ActiveCount >= MaxCasts)
            return;

        var origin = _useCastLocation ? cast.LocationXZ : caster.PosXZ;
        var facing = cast.RotationRad;
        AddAoe(new AoeInstance
        {
            Id = ActionId ^ unchecked((uint)caster.EntityId),
            Shape = Shape,
            OriginXZ = origin,
            FacingRad = facing,
            Param1 = Param1,
            Param2 = Param2,
            Param3 = Param3,
            StartSec = cast.StartSec > 0f ? cast.StartSec : nowSec,
            ActivationSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3f,
            OwnerEntityId = caster.EntityId,
            Certainty = SdkHazardCertainty.DeterministicStatic,
            DangerWeight = DangerWeight
        });
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId)
            return;

        if (RemoveFirstByOwner(caster.EntityId))
            NumCasts++;
    }
}

/// <summary>
/// 自身为中心的咏唱型 AOE 组件（钢铁/月环/扇形/直线/十字）。
/// </summary>
public sealed class SelfTargetedAoe : StandardCastAoe
{
    /// <summary>构造以施法者自身为原点的咏唱 AOE 组件。</summary>
    public SelfTargetedAoe(
        EncounterModule module,
        uint actionId,
        SdkHazardShape shape,
        float param1,
        float param2 = 0f,
        float param3 = 0f,
        int maxCasts = 16,
        float dangerWeight = 1f)
        : base(module, actionId, shape, param1, param2, param3, useCastLocation: false, maxCasts, dangerWeight)
    {
    }
}

/// <summary>
/// 地面落点型咏唱 AOE 组件（圆圈/黄圈等，以 <see cref="ActorCastInfo.LocationXZ"/> 为原点）。
/// </summary>
public sealed class LocationTargetedAoe : StandardCastAoe
{
    /// <summary>构造地面落点型咏唱 AOE 组件。</summary>
    public LocationTargetedAoe(
        EncounterModule module,
        uint actionId,
        float radiusYalms,
        int maxCasts = 16,
        float dangerWeight = 1f)
        : base(module, actionId, SdkHazardShape.Circle, radiusYalms, 0f, 0f, useCastLocation: true, maxCasts, dangerWeight)
    {
    }
}

/// <summary>
/// 持久地面毒池/火圈（Voidzone）组件：支持按实体 DataId 生命周期或技能落地时长追踪。
/// </summary>
public sealed class Voidzone : EncounterComponent
{
    /// <summary>最大追踪地面危险区数量。</summary>
    public const int MaxZones = 32;

    private struct ZoneEntry
    {
        public ulong EntityId;
        public Vector2 OriginXZ;
        public float StartSec;
        public float EndSec;
    }

    private readonly ZoneEntry[] _zones = new ZoneEntry[MaxZones];
    private int _count;

    /// <summary>构造地面持久危险区追踪组件。</summary>
    public Voidzone(
        EncounterModule module,
        float radiusYalms,
        uint entityDataId = 0u,
        uint dropActionId = 0u,
        float dropDurationSec = 30f,
        float dangerWeight = 1.5f)
        : base(module)
    {
        RadiusYalms = MathF.Max(0.1f, radiusYalms);
        EntityDataId = entityDataId;
        DropActionId = dropActionId;
        DropDurationSec = MathF.Max(0.5f, dropDurationSec);
        DangerWeight = dangerWeight > 0f ? dangerWeight : 1.5f;
    }

    /// <summary>毒池半径（雅尔姆）。</summary>
    public float RadiusYalms { get; }

    /// <summary>追踪的场内实体 DataId（0 表示不按实体追踪）。</summary>
    public uint EntityDataId { get; }

    /// <summary>落下毒池的技能 ActionId（0 表示不按技能追踪）。</summary>
    public uint DropActionId { get; }

    /// <summary>按技能落下时的持续秒数。</summary>
    public float DropDurationSec { get; }

    /// <summary>危险权重。</summary>
    public float DangerWeight { get; }

    /// <summary>当前活跃地面危险区数量。</summary>
    public int ZoneCount => _count;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_zones, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (EntityDataId == 0u || actor.DataId != EntityDataId || _count >= MaxZones)
            return;

        UpsertEntityZone(actor.EntityId, actor.PosXZ, nowSec, nowSec + 3600f);
    }

    /// <inheritdoc />
    public override void OnActorDestroyed(in EncounterActor actor, float nowSec)
    {
        if (EntityDataId == 0u || actor.DataId != EntityDataId)
            return;
        RemoveByEntity(actor.EntityId);
    }

    /// <inheritdoc />
    public override void OnActorEState(in EncounterActor actor, ushort state, float nowSec)
    {
        if (EntityDataId == 0u || actor.DataId != EntityDataId)
            return;

        if (state == 0x0004)
            RemoveByEntity(actor.EntityId);
        else
            UpsertEntityZone(actor.EntityId, actor.PosXZ, nowSec, nowSec + 3600f);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (DropActionId == 0u || cast.ActionId != DropActionId || _count >= MaxZones)
            return;

        _zones[_count++] = new ZoneEntry
        {
            EntityId = 0UL,
            OriginXZ = cast.LocationXZ,
            StartSec = nowSec,
            EndSec = nowSec + DropDurationSec
        };
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec >= _zones[i].EndSec)
                RemoveAt(i);
            else if (_zones[i].EntityId != 0UL && world.TryFindActor(_zones[i].EntityId, out var actor))
                _zones[i].OriginXZ = actor.PosXZ;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            ref readonly var z = ref _zones[i];
            sink.SubmitHazard(SdkHazardSpec.Circle(
                z.OriginXZ,
                RadiusYalms,
                z.StartSec,
                z.EndSec,
                SdkHazardCertainty.DeterministicStatic,
                z.EntityId,
                EntityDataId ^ (uint)i,
                DangerWeight));
        }
    }

    private void UpsertEntityZone(ulong entityId, Vector2 posXZ, float startSec, float endSec)
    {
        for (var i = 0; i < _count; i++)
        {
            if (_zones[i].EntityId == entityId)
            {
                _zones[i].OriginXZ = posXZ;
                return;
            }
        }
        if (_count < MaxZones)
        {
            _zones[_count++] = new ZoneEntry
            {
                EntityId = entityId,
                OriginXZ = posXZ,
                StartSec = startSec,
                EndSec = endSec
            };
        }
    }

    private void RemoveByEntity(ulong entityId)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (_zones[i].EntityId == entityId)
                RemoveAt(i);
        }
    }

    private void RemoveAt(int index)
    {
        var remaining = _count - index - 1;
        if (remaining > 0)
            Array.Copy(_zones, index + 1, _zones, index, remaining);
        _zones[--_count] = default;
    }
}

/// <summary>
/// 技能释放计数组件：统计指定技能的战果结算或咏唱完成次数，供状态机 <c>ComponentCondition</c> 判定转阶段。
/// </summary>
public sealed class CastCounter : EncounterComponent
{
    private readonly uint _actionId;
    private readonly bool _countOnCastFinish;

    /// <summary>构造技能计数器。</summary>
    public CastCounter(EncounterModule module, uint actionId, bool countOnCastFinish = false)
        : base(module)
    {
        _actionId = actionId;
        _countOnCastFinish = countOnCastFinish;
    }

    /// <summary>监听的技能动作 ID。</summary>
    public uint ActionId => _actionId;

    /// <summary>已累计触发次数。</summary>
    public int NumCasts { get; private set; }

    /// <summary>最近一次触发时刻（秒）。</summary>
    public float LastCastSec { get; private set; }

    /// <inheritdoc />
    public override void Reset()
    {
        NumCasts = 0;
        LastCastSec = 0f;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (!_countOnCastFinish && cast.ActionId == _actionId)
        {
            NumCasts++;
            LastCastSec = nowSec;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (_countOnCastFinish && cast.ActionId == _actionId)
        {
            NumCasts++;
            LastCastSec = nowSec;
        }
    }
}

/// <summary>
/// 咏唱提示组件：当指定技能处于咏唱中时，向宿主输出减伤/全屏伤害/打断提示与优先打断目标。
/// </summary>
public sealed class CastHint : EncounterComponent
{
    private ulong _casterEntityId;
    private uint _casterDataId;
    private ulong _targetEntityId;
    private float _castEndSec;
    private bool _isInterruptible;
    private bool _isActiveCast;

    /// <summary>构造咏唱提示组件。</summary>
    public CastHint(
        EncounterModule module,
        uint actionId,
        SdkCombatHintKind hintKind = SdkCombatHintKind.Raidwide,
        string hintCode = "cast_hint",
        byte severity = 3,
        bool submitInterruptTarget = false)
        : base(module)
    {
        ActionId = actionId;
        HintKind = hintKind;
        HintCode = hintCode ?? "cast_hint";
        Severity = severity;
        SubmitInterruptTarget = submitInterruptTarget;
    }

    /// <summary>监听的技能动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>提示类型。</summary>
    public SdkCombatHintKind HintKind { get; }

    /// <summary>ASCII 提示编码。</summary>
    public string HintCode { get; }

    /// <summary>严重度等级。</summary>
    public byte Severity { get; }

    /// <summary>是否在可打断时额外提交优先打断目标。</summary>
    public bool SubmitInterruptTarget { get; }

    /// <summary>当前是否处于激活咏唱状态。</summary>
    public bool IsCasting => _isActiveCast;

    /// <inheritdoc />
    public override void Reset()
    {
        _isActiveCast = false;
        _casterEntityId = 0UL;
        _casterDataId = 0u;
        _targetEntityId = 0UL;
        _castEndSec = 0f;
        _isInterruptible = false;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId)
            return;

        _isActiveCast = true;
        _casterEntityId = caster.EntityId;
        _casterDataId = caster.DataId;
        _targetEntityId = cast.TargetEntityId;
        _castEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3f;
        _isInterruptible = cast.IsInterruptible || caster.IsCastInterruptible;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == ActionId && caster.EntityId == _casterEntityId)
            _isActiveCast = false;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_isActiveCast && world.NowSec > _castEndSec + 0.1f)
            _isActiveCast = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_isActiveCast)
            return;

        sink.SubmitCombatHint(new SdkCombatHintSpec
        {
            Kind = HintKind,
            SourceEntityId = _casterEntityId,
            TargetEntityId = _targetEntityId,
            ActionOrStatusId = ActionId,
            TriggerAtSec = _castEndSec,
            Severity = Severity,
            HintCode = HintCode
        });

        if (SubmitInterruptTarget && _isInterruptible && _casterEntityId != 0UL)
        {
            sink.SubmitPriorityTarget(new SdkPriorityTargetSpec
            {
                EntityId = _casterEntityId,
                DataId = _casterDataId,
                Kind = SdkPriorityTargetKind.Interrupt,
                Priority = 100,
                ReasonCode = HintCode
            });
        }
    }
}
