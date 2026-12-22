using System.Numerics;

namespace AEAssist4.Trust.EncounterSdk.Components;

/// <summary>
/// 同心多环波次 AOE 步进描述（值类型）。
/// </summary>
public readonly struct ConcentricRingStep
{
    /// <summary>该环形状（Circle 或 Donut）。</summary>
    public SdkHazardShape Shape { get; init; }

    /// <summary>外半径（Circle 半径或 Donut 外径）。</summary>
    public float OuterRadiusYalms { get; init; }

    /// <summary>内半径（Donut 内径；Circle 填 0）。</summary>
    public float InnerRadiusYalms { get; init; }

    /// <summary>相对于触发时刻的延时秒数。</summary>
    public float DelaySec { get; init; }

    /// <summary>该环关联动作 ID（可选，用于提前精准推进）。</summary>
    public uint ActionId { get; init; }
}

/// <summary>
/// 同心圆/月环序列 AOE 组件（如由内向外或由外向内连续波环）。
/// </summary>
public sealed class ConcentricAoes : EncounterComponent
{
    /// <summary>最大波环步数。</summary>
    public const int MaxSteps = 8;

    private readonly ConcentricRingStep[] _steps = new ConcentricRingStep[MaxSteps];
    private readonly int _stepCount;
    private Vector2 _originXZ;
    private float _startSec;
    private int _currentIndex;
    private bool _active;

    /// <summary>构造同心多环 AOE 组件。</summary>
    public ConcentricAoes(EncounterModule module, ReadOnlySpan<ConcentricRingStep> steps, uint triggerActionId = 0u)
        : base(module)
    {
        TriggerActionId = triggerActionId;
        _stepCount = Math.Min(steps.Length, MaxSteps);
        for (var i = 0; i < _stepCount; i++)
            _steps[i] = steps[i];
    }

    /// <summary>触发整套同心波环的起始技能 ID。</summary>
    public uint TriggerActionId { get; }

    /// <summary>当前推进到的波环索引。</summary>
    public int CurrentStepIndex => _currentIndex;

    /// <summary>是否处于活跃波次中。</summary>
    public bool IsRunning => _active;

    /// <summary>手动启动一组同心波环。</summary>
    public void StartSequence(Vector2 originXZ, float nowSec)
    {
        if (_stepCount == 0)
            return;
        _originXZ = originXZ;
        _startSec = nowSec;
        _currentIndex = 0;
        _active = true;
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _currentIndex = 0;
        _startSec = 0f;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (TriggerActionId != 0u && cast.ActionId == TriggerActionId && !_active)
            StartSequence(cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ, nowSec);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (!_active || _currentIndex >= _stepCount)
            return;

        if (_steps[_currentIndex].ActionId != 0u && cast.ActionId == _steps[_currentIndex].ActionId)
        {
            _currentIndex++;
            if (_currentIndex >= _stepCount)
                _active = false;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (!_active)
            return;

        while (_currentIndex < _stepCount && world.NowSec > _startSec + _steps[_currentIndex].DelaySec + 0.1f)
            _currentIndex++;

        if (_currentIndex >= _stepCount)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        // 同时提交当前环与下一环，供多阶段时空求解器预留穿波路径。
        var end = Math.Min(_currentIndex + 2, _stepCount);
        for (var i = _currentIndex; i < end; i++)
        {
            ref readonly var step = ref _steps[i];
            var hitSec = _startSec + step.DelaySec;
            var startSec = i == _currentIndex ? world.NowSec : MathF.Max(world.NowSec, hitSec - 1.5f);
            if (step.Shape == SdkHazardShape.Donut || step.InnerRadiusYalms > 0f)
            {
                sink.SubmitHazard(SdkHazardSpec.Donut(
                    _originXZ,
                    step.InnerRadiusYalms,
                    step.OuterRadiusYalms,
                    startSec,
                    hitSec,
                    id: (uint)(1000 + i)));
            }
            else
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    _originXZ,
                    step.OuterRadiusYalms,
                    startSec,
                    hitSec,
                    id: (uint)(1000 + i)));
            }
        }
    }
}

/// <summary>
/// 地火行进波（Exaflare）组件：追踪最多 16 条移动连爆列，同时提交即将爆炸圆与 <see cref="SdkTrailingWaveSpec"/> 穿尾规约。
/// </summary>
public sealed class Exaflare : EncounterComponent
{
    /// <summary>最大并发地火列数。</summary>
    public const int MaxLines = 16;

    private struct ExaLine
    {
        public uint Id;
        public Vector2 NextOriginXZ;
        public Vector2 StepVectorXZ;
        public Vector2 DirectionXZ;
        public float StepDistance;
        public float NextExplosionSec;
        public float TimeBetweenExplosions;
        public int ExplosionsLeft;
        public int MaxShownExplosions;
        public float LastConfirmedSec;
    }

    private readonly ExaLine[] _lines = new ExaLine[MaxLines];
    private int _count;

    /// <summary>构造地火行进波组件。</summary>
    public Exaflare(
        EncounterModule module,
        float radiusYalms,
        uint firstActionId = 0u,
        uint moveActionId = 0u,
        float defaultStepDistance = 6f,
        float defaultIntervalSec = 1.1f,
        int defaultExplosions = 5,
        int maxShown = 2)
        : base(module)
    {
        RadiusYalms = MathF.Max(0.5f, radiusYalms);
        FirstActionId = firstActionId;
        MoveActionId = moveActionId;
        DefaultStepDistance = MathF.Max(0.5f, defaultStepDistance);
        DefaultIntervalSec = MathF.Max(0.2f, defaultIntervalSec);
        DefaultExplosions = Math.Max(1, defaultExplosions);
        MaxShown = Math.Clamp(maxShown, 1, 6);
    }

    /// <summary>单跳爆炸半径（雅尔姆）。</summary>
    public float RadiusYalms { get; }

    /// <summary>首跳咏唱动作 ID。</summary>
    public uint FirstActionId { get; }

    /// <summary>后续推进结算动作 ID。</summary>
    public uint MoveActionId { get; }

    /// <summary>默认每跳前进距离（雅尔姆）。</summary>
    public float DefaultStepDistance { get; }

    /// <summary>默认跳间间隔（秒）。</summary>
    public float DefaultIntervalSec { get; }

    /// <summary>默认总爆炸步数。</summary>
    public int DefaultExplosions { get; }

    /// <summary>同时向前预览提交的爆炸圆个数。</summary>
    public int MaxShown { get; }

    /// <summary>当前活跃地火列数。</summary>
    public int ActiveLineCount => _count;

    /// <summary>显式添加一条地火行进列。</summary>
    public bool AddLine(
        Vector2 startXZ,
        Vector2 directionXZ,
        float stepDistance,
        float firstExplosionSec,
        float intervalSec,
        int explosionsLeft,
        int maxShown = 2,
        uint id = 0u)
    {
        if (_count >= MaxLines || explosionsLeft <= 0)
            return false;

        var dir = SdkMath.NormalizeOrDefault(directionXZ, new Vector2(0f, 1f));
        _lines[_count++] = new ExaLine
        {
            Id = id != 0u ? id : (uint)(2000 + _count),
            NextOriginXZ = startXZ,
            DirectionXZ = dir,
            StepDistance = MathF.Max(0.1f, stepDistance),
            StepVectorXZ = dir * MathF.Max(0.1f, stepDistance),
            NextExplosionSec = firstExplosionSec,
            TimeBetweenExplosions = MathF.Max(0.1f, intervalSec),
            ExplosionsLeft = explosionsLeft,
            MaxShownExplosions = Math.Clamp(maxShown, 1, 6),
            LastConfirmedSec = 0f
        };
        return true;
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_lines, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (FirstActionId == 0u || cast.ActionId != FirstActionId)
            return;

        var dir = SdkMath.DirectionFromFacing(cast.RotationRad);
        AddLine(
            caster.PosXZ,
            dir,
            DefaultStepDistance,
            cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f,
            DefaultIntervalSec,
            DefaultExplosions,
            MaxShown,
            unchecked((uint)caster.EntityId));
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if ((FirstActionId != 0u && cast.ActionId == FirstActionId) ||
            (MoveActionId != 0u && cast.ActionId == MoveActionId))
        {
            var pos = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
            for (var i = 0; i < _count; i++)
            {
                if (Vector2.DistanceSquared(_lines[i].NextOriginXZ, pos) <= 4f)
                {
                    AdvanceLine(i, nowSec, confirmed: true);
                    return;
                }
            }
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _lines[i].NextExplosionSec + 0.15f)
                AdvanceLine(i, world.NowSec, confirmed: false);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            ref readonly var line = ref _lines[i];
            var show = Math.Min(line.ExplosionsLeft, line.MaxShownExplosions);
            for (var step = 0; step < show; step++)
            {
                var pos = line.NextOriginXZ + (line.StepVectorXZ * step);
                var hitSec = line.NextExplosionSec + (line.TimeBetweenExplosions * step);
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    pos,
                    RadiusYalms,
                    MathF.Max(world.NowSec, hitSec - line.TimeBetweenExplosions),
                    hitSec,
                    id: (line.Id * 16u) + (uint)step,
                    isTrailingWave: true,
                    actionEffectConfirmedAtSec: step == 0 ? line.LastConfirmedSec : 0f));
            }

            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = line.Id,
                OriginXZ = line.NextOriginXZ,
                DirectionXZ = line.DirectionXZ,
                RadiusYalms = RadiusYalms,
                StepDistanceYalms = line.StepDistance,
                IntervalSec = line.TimeBetweenExplosions,
                FirstHitAtSec = line.NextExplosionSec,
                RemainingSteps = line.ExplosionsLeft,
                ActionEffectConfirmedAtSec = line.LastConfirmedSec
            });
        }
    }

    private void AdvanceLine(int index, float nowSec, bool confirmed)
    {
        ref var line = ref _lines[index];
        line.NextOriginXZ += line.StepVectorXZ;
        line.NextExplosionSec = confirmed
            ? nowSec + line.TimeBetweenExplosions
            : line.NextExplosionSec + line.TimeBetweenExplosions;
        if (confirmed)
            line.LastConfirmedSec = nowSec;
        line.ExplosionsLeft--;

        if (line.ExplosionsLeft <= 0)
        {
            var remaining = _count - index - 1;
            if (remaining > 0)
                Array.Copy(_lines, index + 1, _lines, index, remaining);
            _lines[--_count] = default;
        }
    }
}

/// <summary>
/// 旋转 AOE 组件（扇形/直线/十字按固定角增量连发，带角速度标记）。
/// </summary>
public sealed class RotatingAoe : EncounterComponent
{
    /// <summary>最大并发旋转序列数。</summary>
    public const int MaxSequences = 8;

    private struct Sequence
    {
        public Vector2 OriginXZ;
        public float CurrentFacingRad;
        public float IncrementRad;
        public float NextActivationSec;
        public float TimeBetweenCasts;
        public int CastsLeft;
        public int ImminentCount;
    }

    private readonly Sequence[] _sequences = new Sequence[MaxSequences];
    private int _count;

    /// <summary>构造旋转 AOE 组件。</summary>
    public RotatingAoe(
        EncounterModule module,
        SdkHazardShape shape,
        float param1,
        float param2,
        uint watchedActionId = 0u)
        : base(module)
    {
        Shape = shape;
        Param1 = MathF.Max(0.1f, param1);
        Param2 = MathF.Max(0f, param2);
        WatchedActionId = watchedActionId;
    }

    /// <summary>旋转形状（Cone / Rect / Cross）。</summary>
    public SdkHazardShape Shape { get; }

    /// <summary>主尺寸参数。</summary>
    public float Param1 { get; }

    /// <summary>次尺寸参数。</summary>
    public float Param2 { get; }

    /// <summary>关联动作 ID（用于精准推进）。</summary>
    public uint WatchedActionId { get; }

    /// <summary>当前活跃旋转序列数。</summary>
    public int ActiveSequenceCount => _count;

    /// <summary>注册一条旋转 AOE 序列。</summary>
    public bool AddSequence(
        Vector2 originXZ,
        float initialFacingRad,
        float incrementRad,
        float firstActivationSec,
        float timeBetweenCasts,
        int totalCasts,
        int imminentCount = 2)
    {
        if (_count >= MaxSequences || totalCasts <= 0)
            return false;

        _sequences[_count++] = new Sequence
        {
            OriginXZ = originXZ,
            CurrentFacingRad = initialFacingRad,
            IncrementRad = incrementRad,
            NextActivationSec = firstActivationSec,
            TimeBetweenCasts = MathF.Max(0.2f, timeBetweenCasts),
            CastsLeft = totalCasts,
            ImminentCount = Math.Clamp(imminentCount, 1, 4)
        };
        return true;
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_sequences, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (WatchedActionId != 0u && cast.ActionId == WatchedActionId && _count > 0)
            AdvanceSequence(0, nowSec);
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _sequences[i].NextActivationSec + 0.1f)
                AdvanceSequence(i, world.NowSec);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            ref readonly var seq = ref _sequences[i];
            var show = Math.Min(seq.CastsLeft, seq.ImminentCount);
            var angVel = seq.IncrementRad / seq.TimeBetweenCasts;
            for (var k = 0; k < show; k++)
            {
                var facing = SdkMath.NormalizeSignedAngle(seq.CurrentFacingRad + (seq.IncrementRad * k));
                var hitSec = seq.NextActivationSec + (seq.TimeBetweenCasts * k);
                var startSec = MathF.Max(world.NowSec, hitSec - seq.TimeBetweenCasts);
                var hazard = Shape switch
                {
                    SdkHazardShape.Rect => SdkHazardSpec.Rect(
                        seq.OriginXZ, facing, Param1, Param2, startSec, hitSec,
                        id: (uint)(3000 + (i * 8) + k), isRotating: true, angularVelocityRadPerSec: angVel, motionRefSec: world.NowSec),
                    SdkHazardShape.Cross => SdkHazardSpec.Cross(
                        seq.OriginXZ, facing, Param1, Param2, startSec, hitSec,
                        id: (uint)(3000 + (i * 8) + k)),
                    _ => SdkHazardSpec.Cone(
                        seq.OriginXZ, facing, Param1, Param2, startSec, hitSec,
                        id: (uint)(3000 + (i * 8) + k), isRotating: true, angularVelocityRadPerSec: angVel, motionRefSec: world.NowSec)
                };
                sink.SubmitHazard(hazard);
            }
        }
    }

    private void AdvanceSequence(int index, float nowSec)
    {
        ref var seq = ref _sequences[index];
        seq.CurrentFacingRad = SdkMath.NormalizeSignedAngle(seq.CurrentFacingRad + seq.IncrementRad);
        seq.NextActivationSec = MathF.Max(nowSec, seq.NextActivationSec) + seq.TimeBetweenCasts;
        seq.CastsLeft--;
        if (seq.CastsLeft <= 0)
        {
            var remaining = _count - index - 1;
            if (remaining > 0)
                Array.Copy(_sequences, index + 1, _sequences, index, remaining);
            _sequences[--_count] = default;
        }
    }
}

/// <summary>
/// 玩家追踪连爆圈（ChasingAoes）组件：持续跟随被点名玩家并预测下一落点，输出穿尾与动态危险。
/// </summary>
public sealed class ChasingAoes : EncounterComponent
{
    /// <summary>最大并发追踪数。</summary>
    public const int MaxChasers = 8;

    private struct Chaser
    {
        public ulong TargetEntityId;
        public Vector2 PrevPosXZ;
        public Vector2 CurrentPosXZ;
        public float NextActivationSec;
        public int NumRemaining;
    }

    private readonly Chaser[] _chasers = new Chaser[MaxChasers];
    private int _count;

    /// <summary>构造玩家追踪连爆圈组件。</summary>
    public ChasingAoes(
        EncounterModule module,
        float radiusYalms,
        float moveDistYalms,
        float timeBetweenHitsSec,
        uint actionId = 0u,
        uint iconId = 0u,
        int defaultHits = 4)
        : base(module)
    {
        RadiusYalms = MathF.Max(0.5f, radiusYalms);
        MoveDistYalms = MathF.Max(0.5f, moveDistYalms);
        TimeBetweenHitsSec = MathF.Max(0.2f, timeBetweenHitsSec);
        ActionId = actionId;
        IconId = iconId;
        DefaultHits = Math.Max(1, defaultHits);
    }

    /// <summary>爆炸半径。</summary>
    public float RadiusYalms { get; }

    /// <summary>单步追踪前进距离。</summary>
    public float MoveDistYalms { get; }

    /// <summary>连续落点间隔秒数。</summary>
    public float TimeBetweenHitsSec { get; }

    /// <summary>结算动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>点名标点 ID。</summary>
    public uint IconId { get; }

    /// <summary>默认连爆次数。</summary>
    public int DefaultHits { get; }

    /// <summary>当前活跃追踪数量。</summary>
    public int ActiveChaserCount => _count;

    /// <summary>手动添加一条追踪连爆。</summary>
    public bool AddChaser(ulong targetEntityId, Vector2 startPosXZ, float firstHitSec, int numHits)
    {
        if (_count >= MaxChasers || targetEntityId == 0UL || numHits <= 0)
            return false;

        _chasers[_count++] = new Chaser
        {
            TargetEntityId = targetEntityId,
            PrevPosXZ = startPosXZ,
            CurrentPosXZ = startPosXZ,
            NextActivationSec = firstHitSec,
            NumRemaining = numHits
        };
        return true;
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_chasers, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (IconId != 0u && iconId == IconId)
        {
            var id = targetEntityId != 0UL ? targetEntityId : actor.EntityId;
            AddChaser(id, actor.PosXZ, nowSec + 3f, DefaultHits);
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId == 0u || cast.ActionId != ActionId)
            return;

        for (var i = _count - 1; i >= 0; i--)
        {
            if (_chasers[i].TargetEntityId == cast.TargetEntityId ||
                Vector2.DistanceSquared(_chasers[i].CurrentPosXZ, cast.LocationXZ) <= RadiusYalms * RadiusYalms)
            {
                AdvanceChaser(i, nowSec);
                break;
            }
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.TryFindActor(_chasers[i].TargetEntityId, out var target))
            {
                _chasers[i].PrevPosXZ = _chasers[i].CurrentPosXZ;
                _chasers[i].CurrentPosXZ = target.PosXZ;
            }

            if (world.NowSec > _chasers[i].NextActivationSec + 0.15f)
                AdvanceChaser(i, world.NowSec);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            ref readonly var c = ref _chasers[i];
            var isSelf = c.TargetEntityId == world.Player.EntityId;
            var certainty = isSelf ? SdkHazardCertainty.SelfOwnedDynamic : SdkHazardCertainty.AllyOwnedDynamic;
            sink.SubmitHazard(SdkHazardSpec.Circle(
                c.CurrentPosXZ,
                RadiusYalms,
                world.NowSec,
                c.NextActivationSec,
                certainty,
                c.TargetEntityId,
                (uint)(4000 + i),
                isTrailingWave: true));

            var dir = SdkMath.NormalizeOrDefault(c.CurrentPosXZ - c.PrevPosXZ, new Vector2(1f, 0f));
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = (uint)(4000 + i),
                OriginXZ = c.CurrentPosXZ,
                DirectionXZ = dir,
                RadiusYalms = RadiusYalms,
                StepDistanceYalms = MoveDistYalms,
                IntervalSec = TimeBetweenHitsSec,
                FirstHitAtSec = c.NextActivationSec,
                RemainingSteps = c.NumRemaining
            });
        }
    }

    private void AdvanceChaser(int index, float nowSec)
    {
        _chasers[index].NextActivationSec = nowSec + TimeBetweenHitsSec;
        _chasers[index].NumRemaining--;
        if (_chasers[index].NumRemaining <= 0)
        {
            var remaining = _count - index - 1;
            if (remaining > 0)
                Array.Copy(_chasers, index + 1, _chasers, index, remaining);
            _chasers[--_count] = default;
        }
    }
}

/// <summary>
/// 视线遮蔽（LineOfSightAoe）组件：施放全屏秒杀时自动在最近的掩体（冰柱/陨石/黑板地标）背侧生成安全锚点。
/// </summary>
public sealed class LineOfSightAoe : EncounterComponent
{
    private readonly ulong _blockerTagHash;
    private bool _active;
    private Vector2 _originXZ;
    private float _startSec;
    private float _endSec;
    private ulong _casterEntityId;

    /// <summary>构造视线遮蔽 AOE 组件。</summary>
    public LineOfSightAoe(
        EncounterModule module,
        uint actionId,
        float maxRadiusYalms = 60f,
        uint blockerDataId = 0u,
        string? blockerBlackboardTag = null,
        float hideBehindOffsetYalms = 1.8f)
        : base(module)
    {
        ActionId = actionId;
        MaxRadiusYalms = MathF.Max(1f, maxRadiusYalms);
        BlockerDataId = blockerDataId;
        _blockerTagHash = SdkMath.Fnv1a64(blockerBlackboardTag);
        HideBehindOffsetYalms = MathF.Max(0.5f, hideBehindOffsetYalms);
    }

    /// <summary>监听的全屏视线技能 ID。</summary>
    public uint ActionId { get; }

    /// <summary>全屏影响半径。</summary>
    public float MaxRadiusYalms { get; }

    /// <summary>掩体实体 DataId（可选）。</summary>
    public uint BlockerDataId { get; }

    /// <summary>躲在掩体背侧的偏移距离（雅尔姆）。</summary>
    public float HideBehindOffsetYalms { get; }

    /// <summary>当前是否处于视线躲避窗口。</summary>
    public bool IsActiveCast => _active;

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _casterEntityId = 0UL;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId)
            return;

        _active = true;
        _casterEntityId = caster.EntityId;
        _originXZ = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        _startSec = nowSec;
        _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == ActionId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_active && world.NowSec > _endSec + 0.1f)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        var playerXZ = world.Player.PosXZ;
        var hasBest = false;
        var bestDistSq = float.MaxValue;
        var bestHidePos = Vector2.Zero;

        if (BlockerDataId != 0u)
        {
            for (var i = 0; i < world.Actors.Length; i++)
            {
                var actor = world.Actors[i];
                if (actor.DataId != BlockerDataId || actor.IsDead)
                    continue;
                EvaluateBlocker(actor.PosXZ, playerXZ, ref hasBest, ref bestDistSq, ref bestHidePos);
            }
        }

        if (_blockerTagHash != 0UL)
        {
            var markers = default(SpatialMarkerBuffer32);
            var count = world.Blackboard.GetSpatialsByTag(_blockerTagHash, markers);
            for (var i = 0; i < count; i++)
                EvaluateBlocker(markers[i].PosXZ, playerXZ, ref hasBest, ref bestDistSq, ref bestHidePos);
        }

        if (hasBest)
        {
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.PointAnchor,
                TargetXZ = bestHidePos,
                RadiusYalms = 1.0f,
                Weight = 10f,
                StartSec = _startSec,
                EndSec = _endSec,
                DeadbandYalms = 0.35f,
                IsMandatory = true
            });
        }

        sink.SubmitHazard(SdkHazardSpec.Circle(
            _originXZ,
            MaxRadiusYalms,
            _startSec,
            _endSec,
            SdkHazardCertainty.DeterministicStatic,
            _casterEntityId,
            ActionId,
            dangerWeight: 5f));
    }

    private void EvaluateBlocker(
        Vector2 blockerXZ,
        Vector2 playerXZ,
        ref bool hasBest,
        ref float bestDistSq,
        ref Vector2 bestHidePos)
    {
        var awayDir = SdkMath.NormalizeOrDefault(blockerXZ - _originXZ, new Vector2(0f, 1f));
        var candidate = blockerXZ + (awayDir * HideBehindOffsetYalms);
        var distSq = Vector2.DistanceSquared(playerXZ, candidate);
        if (distSq < bestDistSq)
        {
            bestDistSq = distSq;
            bestHidePos = candidate;
            hasBest = true;
        }
    }
}

/// <summary>
/// 旋风（Twister）组件：在咏唱快照瞬间记录全队坐标并在原位生成致命小圆，迫使玩家立刻离位。
/// </summary>
public sealed class Twister : EncounterComponent
{
    /// <summary>最大旋风记录槽位。</summary>
    public const int MaxTwisters = 16;

    private readonly Vector2[] _positions = new Vector2[MaxTwisters];
    private int _count;
    private float _spawnSec;
    private float _expireSec;
    private bool _pendingSnapshot;
    private bool _casting;
    private float _castEndSec;

    /// <summary>构造旋风机制组件。</summary>
    public Twister(
        EncounterModule module,
        uint actionId,
        float radiusYalms = 2.0f,
        float lingerDurationSec = 6.0f)
        : base(module)
    {
        ActionId = actionId;
        RadiusYalms = MathF.Max(0.5f, radiusYalms);
        LingerDurationSec = MathF.Max(1f, lingerDurationSec);
    }

    /// <summary>旋风咏唱动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>旋风判定半径（雅尔姆）。</summary>
    public float RadiusYalms { get; }

    /// <summary>旋风留场持续秒数。</summary>
    public float LingerDurationSec { get; }

    /// <summary>当前留场旋风数量。</summary>
    public int TwisterCount => _count;

    /// <inheritdoc />
    public override void Reset()
    {
        _count = 0;
        _pendingSnapshot = false;
        _casting = false;
        _spawnSec = 0f;
        _expireSec = 0f;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId)
            return;

        _casting = true;
        _castEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 2.5f;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId)
            return;

        _casting = false;
        _pendingSnapshot = true;
        _spawnSec = nowSec;
        _expireSec = nowSec + LingerDurationSec;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_pendingSnapshot)
        {
            _pendingSnapshot = false;
            _count = 0;
            for (var i = 0; i < world.Party.Length && _count < MaxTwisters; i++)
            {
                if (!world.Party[i].IsDead)
                    _positions[_count++] = world.Party[i].PosXZ;
            }
            if (_count == 0 && world.Player.IsAlive)
                _positions[_count++] = world.Player.PosXZ;
        }

        if (_count > 0 && world.NowSec >= _expireSec)
            _count = 0;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_casting && world.Player.IsAlive)
        {
            // 读条尾声提前给出 StayOutside，引导角色开始错位。
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.StayOutside,
                TargetXZ = world.Player.PosXZ,
                RadiusYalms = RadiusYalms + 1.5f,
                Weight = 4f,
                StartSec = MathF.Max(world.NowSec, _castEndSec - 0.8f),
                EndSec = _castEndSec + 0.6f,
                IsMandatory = true
            });
        }

        for (var i = 0; i < _count; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(
                _positions[i],
                RadiusYalms,
                _spawnSec,
                _expireSec,
                SdkHazardCertainty.DeterministicStatic,
                id: (uint)(5000 + i),
                dangerWeight: 8f));
        }
    }
}
