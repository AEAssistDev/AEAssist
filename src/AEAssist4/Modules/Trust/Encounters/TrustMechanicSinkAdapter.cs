using System.Numerics;
using System.Runtime.InteropServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.Trust;

/// <summary>
/// <see cref="ITrustMechanicSink"/> 的宿主零分配适配器：
/// 使用构造期预分配定长缓冲将 SDK 机制模块输出原地桥接至宿主 <see cref="HazardPrimitive"/>、
/// 动态 <see cref="ArenaBounds"/>、<see cref="ChoreographySubmissionBuffer"/>（8 类绝本原语直通 Layer 1–4）、
/// <see cref="GoalSpec"/>、优先转火目标、战斗协同提示与 2D 雷达持久地标，稳态热路径严格 0 B 堆分配。
/// </summary>
public sealed class TrustMechanicSinkAdapter : ITrustMechanicSink
{
    /// <summary>单帧最大危险原语容量。</summary>
    public const int MaxHazards = SolverWorkspace.MaxHazards;

    /// <summary>单帧最大目标规约容量。</summary>
    public const int MaxGoals = 16;

    /// <summary>单帧最大雷达标注容量。</summary>
    public const int MaxRadarMarkers = RadarRenderSnapshot.MaxLandmarks;

    /// <summary>单帧最大战斗提示容量。</summary>
    public const int MaxCombatHints = 32;

    private readonly HazardPrimitive[] _hazards = new HazardPrimitive[MaxHazards];
    private readonly SdkGoalSpec[] _rawGoals = new SdkGoalSpec[MaxGoals];
    private readonly RadarLandmarkEntry[] _radarMarkers = new RadarLandmarkEntry[MaxRadarMarkers];
    private readonly SdkCombatHintSpec[] _combatHints = new SdkCombatHintSpec[MaxCombatHints];
    private readonly ChoreographySubmissionBuffer _choreographyBuffer = new();

    private int _hazardCount;
    private int _rawGoalCount;
    private int _radarMarkerCount;
    private int _combatHintCount;

    private bool _hasArenaBounds;
    private SdkArenaBounds _lastSdkBounds;
    private bool _hasCachedArenaBounds;
    private ArenaBounds _arenaBounds = ArenaBounds.CreateUnbounded();

    private bool _hasGoal;
    private bool _bestGoalMandatory;
    private float _bestGoalWeight;
    private GoalSpec _bestGoal = GoalSpec.None();

    private ulong _priorityTargetEntityId;
    private uint _priorityTargetDataId;
    private SdkPriorityTargetKind _priorityTargetKind;
    private int _highestPriorityTargetScore = int.MinValue;
    private string? _priorityTargetReasonCode;

    private bool _hasTankSwapHint;
    private bool _hasCleanseHint;
    private bool _hasDispelHint;
    private bool _hasMitigationHint;
    private bool _hasInterruptHint;

    private float _frameNowSec;
    private ulong _selfEntityId;
    private uint _autoIdCounter;

    /// <summary>当前帧提交的危险原语只读切片。</summary>
    public ReadOnlySpan<HazardPrimitive> Hazards => _hazards.AsSpan(0, _hazardCount);

    /// <summary>当前帧提交的危险原语数量。</summary>
    public int HazardCount => _hazardCount;

    /// <summary>当前帧是否提交了动态场地边界覆写。</summary>
    public bool HasArenaBounds => _hasArenaBounds;

    /// <summary>当前帧转换后的场地边界。</summary>
    public ArenaBounds ArenaBounds => _arenaBounds;

    /// <summary>直通 Layer 1/2/3/4 的 8 类绝本剧本原语提交缓冲。</summary>
    public ChoreographySubmissionBuffer ChoreographyBuffer => _choreographyBuffer;

    /// <summary>当前帧是否提交了走位目标规约。</summary>
    public bool HasGoal => _hasGoal;

    /// <summary>当前帧选出的最高优先级宿主走位目标规约。</summary>
    public GoalSpec BestGoal => _bestGoal;

    /// <summary>当前帧提交的原始 SDK 目标切片。</summary>
    public ReadOnlySpan<SdkGoalSpec> RawGoals => _rawGoals.AsSpan(0, _rawGoalCount);

    /// <summary>当前帧最高优先级的转火/打断/驱散目标实体 ID（0 表示无覆写）。</summary>
    public ulong PriorityTargetEntityId => _priorityTargetEntityId;

    /// <summary>当前帧最高优先级目标的 DataId。</summary>
    public uint PriorityTargetDataId => _priorityTargetDataId;

    /// <summary>当前帧最高优先级目标类别。</summary>
    public SdkPriorityTargetKind PriorityTargetKind => _priorityTargetKind;

    /// <summary>当前帧最高优先级目标 ASCII 原因码。</summary>
    public string? PriorityTargetReasonCode => _priorityTargetReasonCode;

    /// <summary>当前帧提交的 2D 雷达持久地标与标注切片。</summary>
    public ReadOnlySpan<RadarLandmarkEntry> RadarMarkers => _radarMarkers.AsSpan(0, _radarMarkerCount);

    /// <summary>当前帧提交的 2D 雷达标注数量。</summary>
    public int RadarMarkerCount => _radarMarkerCount;

    /// <summary>当前帧提交的战斗协同提示切片。</summary>
    public ReadOnlySpan<SdkCombatHintSpec> CombatHints => _combatHints.AsSpan(0, _combatHintCount);

    /// <summary>当前帧提交的战斗协同提示数量。</summary>
    public int CombatHintCount => _combatHintCount;

    /// <summary>当前帧是否存在坦克换仇提示。</summary>
    public bool HasTankSwapHint => _hasTankSwapHint;

    /// <summary>当前帧是否存在友方康复净化提示。</summary>
    public bool HasCleanseHint => _hasCleanseHint;

    /// <summary>当前帧是否存在敌方增益驱散提示。</summary>
    public bool HasDispelHint => _hasDispelHint;

    /// <summary>当前帧是否存在减伤窗口提示。</summary>
    public bool HasMitigationHint => _hasMitigationHint;

    /// <summary>当前帧是否存在打断提示。</summary>
    public bool HasInterruptHint => _hasInterruptHint;

    /// <summary>每帧开始时原地归零计数（不释放任何数组，严格 0 B 堆分配）。</summary>
    public void BeginFrame(float nowSec, ulong selfEntityId)
    {
        _frameNowSec = nowSec;
        _selfEntityId = selfEntityId;
        _autoIdCounter = 0u;

        _hazardCount = 0;
        _rawGoalCount = 0;
        _radarMarkerCount = 0;
        _combatHintCount = 0;

        _hasArenaBounds = false;
        _arenaBounds = ArenaBounds.CreateUnbounded();

        _hasGoal = false;
        _bestGoalMandatory = false;
        _bestGoalWeight = float.NegativeInfinity;
        _bestGoal = GoalSpec.None();

        _priorityTargetEntityId = 0UL;
        _priorityTargetDataId = 0u;
        _priorityTargetKind = SdkPriorityTargetKind.FocusAdd;
        _highestPriorityTargetScore = int.MinValue;
        _priorityTargetReasonCode = null;

        _hasTankSwapHint = false;
        _hasCleanseHint = false;
        _hasDispelHint = false;
        _hasMitigationHint = false;
        _hasInterruptHint = false;

        _choreographyBuffer.Clear();
    }

    /// <inheritdoc />
    public void SubmitHazard(in SdkHazardSpec hazard)
    {
        if (_hazardCount >= MaxHazards)
            return;

        _hazards[_hazardCount++] = ConvertHazard(in hazard);
    }

    /// <inheritdoc />
    public void SetArenaBounds(in SdkArenaBounds bounds)
    {
        _hasArenaBounds = bounds.Shape != SdkArenaShape.Unbounded;
        if (!_hasArenaBounds)
        {
            _arenaBounds = ArenaBounds.CreateUnbounded();
            return;
        }

        // 稳态缓存：同参数凸多边形/组合场地复用上帧 ArenaBounds，避免 ImmutableArray 堆分配。
        if (_hasCachedArenaBounds && AreSdkBoundsEqual(in _lastSdkBounds, in bounds))
        {
            _arenaBounds = _cachedArenaBounds;
            return;
        }

        var converted = ConvertArenaBounds(in bounds);
        _lastSdkBounds = bounds;
        _cachedArenaBounds = converted;
        _hasCachedArenaBounds = true;
        _arenaBounds = converted;
    }

    private ArenaBounds _cachedArenaBounds = ArenaBounds.CreateUnbounded();

    /// <inheritdoc />
    public void SubmitGoal(in SdkGoalSpec goal)
    {
        if (_rawGoalCount < MaxGoals)
            _rawGoals[_rawGoalCount++] = goal;

        if (goal.Kind == SdkGoalKind.StayOutside)
        {
            if (_hazardCount < MaxHazards && goal.RadiusYalms > 0.1f)
            {
                var startSec = goal.StartSec > 0f ? goal.StartSec : _frameNowSec;
                var endSec = goal.EndSec > startSec ? goal.EndSec : _frameNowSec + 1.0f;
                _hazards[_hazardCount++] = HazardPrimitive.CreateCircle(
                    goal.TargetXZ,
                    goal.RadiusYalms,
                    startSec,
                    endSec,
                    HazardCertainty.DeterministicStatic,
                    goal.TargetEntityId,
                    id: 0xEE00_0000u | (++_autoIdCounter),
                    dangerWeight: goal.IsMandatory ? 2.0f : 1.0f);
            }
            return;
        }

        var weight = goal.Weight > 0f ? goal.Weight : 1f;
        var shouldReplace = !_hasGoal
            || (goal.IsMandatory && !_bestGoalMandatory)
            || (goal.IsMandatory == _bestGoalMandatory && weight > _bestGoalWeight);

        if (!shouldReplace)
            return;

        _hasGoal = true;
        _bestGoalMandatory = goal.IsMandatory;
        _bestGoalWeight = weight;
        _bestGoal = ConvertGoal(in goal);
    }

    /// <inheritdoc />
    public void SubmitSlotAssignment(in SdkSlotAssignmentSpec assignment)
    {
        var count = Math.Min(assignment.SlotCount, (byte)SlotAssignmentRule.MaxSlots);
        Span<ChoreographySlotCandidate> slots = stackalloc ChoreographySlotCandidate[count];
        for (var i = 0; i < count; i++)
        {
            var src = assignment.Slots[i];
            slots[i] = new ChoreographySlotCandidate
            {
                SlotIndex = src.SlotIndex,
                AnchorXZ = src.AnchorXZ,
                CoreRadiusYalms = src.CoreRadiusYalms,
                Symbol = (PairSymbol)src.Symbol,
                PairGroupId = src.PairGroupId,
                PreferredPosition = src.PreferredPosition,
                AllowedPositions = src.AllowedPositions,
                IsVitalSlot = src.IsVitalSlot,
                UptimeAffinity = src.UptimeAffinity
            };
        }

        var center = _hasArenaBounds && !_arenaBounds.IsUnbounded ? _arenaBounds.Center : Vector2.Zero;
        var rule = SlotAssignmentRule.Create(
            ruleId: assignment.RuleId != 0u ? assignment.RuleId : (0x5100_0000u | (++_autoIdCounter)),
            stageIndex: assignment.StageIndex,
            activateAtSec: _frameNowSec,
            resolveAtSec: assignment.ResolveAtSec > _frameNowSec ? assignment.ResolveAtSec : _frameNowSec + 4f,
            mode: (SlotAssignmentMode)assignment.Mode,
            slots: slots,
            arenaCenterXZ: center);

        _choreographyBuffer.SubmitSlotAssignment(in rule);
    }

    /// <inheritdoc />
    public void SubmitCoupledBand(in SdkCoupledBandSpec band)
    {
        var kind = band.Kind switch
        {
            SdkCoupledBandKind.PairDistanceBand => band.MinDistanceYalms > 0f && band.MaxDistanceYalms > 0f
                ? CoupledConstraintKind.DistanceBand
                : (band.MinDistanceYalms > 0f ? CoupledConstraintKind.MinDistanceOnly : CoupledConstraintKind.MaxDistanceOnly),
            SdkCoupledBandKind.ExtremumBait => band.MinDistanceYalms > 0f
                ? CoupledConstraintKind.FarthestBait
                : CoupledConstraintKind.NearestBait,
            SdkCoupledBandKind.AllyCrystalMinkowski => CoupledConstraintKind.FriendlyExclusionMinkowski,
            _ => CoupledConstraintKind.DistanceBand
        };

        var constraint = new CoupledBandConstraint
        {
            RuleId = band.RuleId != 0u ? band.RuleId : (0x5200_0000u | (++_autoIdCounter)),
            StageIndex = 0,
            Kind = kind,
            EntityAId = _selfEntityId,
            EntityBId = band.PartnerEntityId,
            StaticAnchorXZ = band.AnchorXZ,
            ActivateAtSec = band.StartSec > 0f ? band.StartSec : _frameNowSec,
            ResolveAtSec = band.EndSec > _frameNowSec ? band.EndSec : _frameNowSec + 4f,
            MinDistanceYalms = band.MinDistanceYalms,
            MaxDistanceYalms = band.MaxDistanceYalms,
            ProtectedRadiusYalms = band.ExclusionRadiusYalms,
            PlayerAoeRadiusYalms = band.MinDistanceYalms,
            Weight = band.Weight > 0f ? band.Weight : 1f
        };

        _choreographyBuffer.SubmitCoupledBand(in constraint);
    }

    /// <inheritdoc />
    public void SubmitTemporalAnchor(in SdkTemporalAnchorSpec anchor)
    {
        var constraint = new TemporalAnchorConstraint
        {
            RuleId = anchor.RuleId != 0u ? anchor.RuleId : (0x5300_0000u | (++_autoIdCounter)),
            PlacementStageIndex = 0,
            ReturnStageIndex = 1,
            OwnerEntityId = _selfEntityId,
            PlaceAtSec = _frameNowSec,
            StunAtSec = anchor.FreezeBeforeSec > 0f ? anchor.FreezeBeforeSec : anchor.ReturnAtSec,
            ReturnAtSec = anchor.ReturnAtSec > _frameNowSec ? anchor.ReturnAtSec : _frameNowSec + 5f,
            HasRecordedAnchor = true,
            RecordedAnchorXZ = anchor.AnchorXZ,
            DesiredAnchorXZ = anchor.AnchorXZ,
            AnchorToleranceYalms = anchor.AnchorRadiusYalms > 0.05f ? anchor.AnchorRadiusYalms : 0.50f,
            RequiresPreStunFacingLock = anchor.HasFacingLock,
            LockedFacingRad = anchor.LockFacingRad,
            RequireBackwardIntersection = true
        };

        _choreographyBuffer.SubmitTemporalAnchor(in constraint);
    }

    /// <inheritdoc />
    public void SubmitCloneProjection(in SdkCloneProjectionSpec clone)
    {
        var projectedHazard = ConvertHazard(new SdkHazardSpec
        {
            Id = 0x5400_0000u | (++_autoIdCounter),
            Shape = clone.Shape,
            Certainty = SdkHazardCertainty.DeterministicStatic,
            OriginXZ = clone.OriginXZ,
            FacingRad = clone.FacingRad,
            Param1 = clone.Param1,
            Param2 = clone.Param2,
            Param3 = clone.Param3,
            StartSec = MathF.Max(_frameNowSec, clone.ResolveAtSec - 0.35f),
            EndSec = clone.ResolveAtSec > _frameNowSec ? clone.ResolveAtSec : _frameNowSec + 1f,
            DangerWeight = 1.5f
        });

        var rule = new CloneProjectionRule
        {
            RuleId = 0x5400_0000u | (++_autoIdCounter),
            StageIndex = 0,
            PlayerEntityId = clone.SourceEntityId != 0UL ? clone.SourceEntityId : _selfEntityId,
            CloneEntityId = clone.CloneEntityId,
            ObservedAtSec = _frameNowSec,
            ExplicitReplayAtSec = clone.ResolveAtSec > _frameNowSec ? clone.ResolveAtSec : _frameNowSec + 3f,
            DurationSec = 0.35f,
            ArenaCenterXZ = _hasArenaBounds && !_arenaBounds.IsUnbounded ? _arenaBounds.Center : Vector2.Zero,
            CloneOriginXZ = clone.OriginXZ,
            CloneFacingRad = clone.FacingRad,
            ProjectedKind = CloneProjectedMechanicKind.Hazard,
            HasProjectedHazard = true,
            ProjectedHazard = projectedHazard
        };

        _choreographyBuffer.SubmitCloneProjection(in rule);
    }

    /// <inheritdoc />
    public void SubmitDebuffWave(in SdkDebuffWaveSpec wave)
    {
        var behavior = wave.RequiresStack
            ? DebuffWaveBehavior.StackGroup
            : DebuffWaveBehavior.SpreadCircle;

        var rule = new DebuffWaveExpander
        {
            RuleId = wave.WaveId != 0u ? wave.WaveId : (0x5500_0000u | (++_autoIdCounter)),
            BaseStageIndex = 0,
            OwnerEntityId = _selfEntityId,
            StatusId = wave.StatusId,
            Tier = DebuffTier.Custom,
            Behavior = behavior,
            AppliedAtSec = _frameNowSec,
            DurationSec = MathF.Max(0.1f, wave.ResolveAtSec - _frameNowSec),
            OuterRadiusYalms = wave.RadiusYalms > 0.1f ? wave.RadiusYalms : 5f,
            SnapshotDurationSec = 0.35f,
            WaveIndex = 0,
            TotalWaves = 1,
            AnchorXZ = wave.TargetXZ,
            HasFixedAnchor = wave.TargetXZ.LengthSquared() > 1e-6f
        };

        _choreographyBuffer.SubmitDebuffWave(in rule);
    }

    /// <inheritdoc />
    public void SubmitTrailingWave(in SdkTrailingWaveSpec wave)
    {
        var dir = wave.DirectionXZ.LengthSquared() > 1e-6f
            ? Vector2.Normalize(wave.DirectionXZ)
            : Vector2.UnitY;
        var count = (byte)Math.Clamp(wave.RemainingSteps, 1, 16);
        var confirmed = wave.ActionEffectConfirmedAtSec > 0f;

        var spec = new TrailingWaveSpec
        {
            RuleId = wave.WaveId != 0u ? wave.WaveId : (0x5600_0000u | (++_autoIdCounter)),
            StageIndex = 0,
            OriginXZ = wave.OriginXZ,
            StepVectorXZ = dir * MathF.Max(0.1f, wave.StepDistanceYalms),
            ShapeKind = HazardKind.Circle,
            Param1 = MathF.Max(0.5f, wave.RadiusYalms),
            FirstWaveSnapAtSec = wave.FirstHitAtSec > 0f ? wave.FirstHitAtSec : _frameNowSec + 1f,
            WaveIntervalSec = MathF.Max(0.2f, wave.IntervalSec),
            WaveCount = count,
            ActiveDurationSec = 0.15f,
            ConfirmedWaveIndex = confirmed ? (sbyte)0 : (sbyte)-1,
            ConfirmedResolvedAtSec = confirmed ? wave.ActionEffectConfirmedAtSec : -1f
        };

        _choreographyBuffer.SubmitTrailingWave(in spec);
    }

    /// <inheritdoc />
    public void SubmitKinematicsOverride(in SdkKinematicsSpec kinematics)
    {
        var kind = kinematics.Kind switch
        {
            SdkKinematicsKind.Pyretic => KinematicsOverrideKind.Pyretic,
            SdkKinematicsKind.Freezing => KinematicsOverrideKind.DeepFreeze,
            SdkKinematicsKind.Acceleration => KinematicsOverrideKind.Stillness,
            SdkKinematicsKind.Gaze => KinematicsOverrideKind.GazeAway,
            SdkKinematicsKind.Knockback => KinematicsOverrideKind.Knockback,
            SdkKinematicsKind.ForcedMarch => KinematicsOverrideKind.ForcedMarch,
            SdkKinematicsKind.ThinIce => KinematicsOverrideKind.ForcedMarch,
            SdkKinematicsKind.Misdirection => KinematicsOverrideKind.MustMove,
            _ => KinematicsOverrideKind.None
        };

        var kbDir = HazardPrimitive.DirectionFromFacing(kinematics.DirectionRad);
        var spec = new KinematicsOverrideSpec
        {
            RuleId = 0x5700_0000u | (++_autoIdCounter),
            StageIndex = 0,
            Kind = kind,
            TargetEntityId = 0UL,
            StartSec = kinematics.StartSec,
            EndSec = kinematics.EndSec > kinematics.StartSec ? kinematics.EndSec : kinematics.StartSec + 1.5f,
            SourceOriginXZ = kinematics.OriginXZ,
            GazeHalfAngleRad = MathF.PI * 0.25f,
            KnockbackDistanceYalms = kinematics.Kind == SdkKinematicsKind.Knockback ? kinematics.DistanceYalms : 0f,
            IsDirectionalKnockback = !kinematics.IsRadial,
            KnockbackDirectionXZ = kbDir,
            IgnoresAntiKnockback = !kinematics.ImmuneCanNegate,
            ForcedMarchDistanceYalms = kinematics.Kind is SdkKinematicsKind.ForcedMarch or SdkKinematicsKind.ThinIce
                ? kinematics.DistanceYalms
                : 0f,
            ForcedMarchDurationSec = MathF.Max(0.2f, kinematics.EndSec - kinematics.StartSec),
            ForcedMarchAngleOffsetRad = kinematics.DirectionRad
        };

        _choreographyBuffer.SubmitKinematicsOverride(in spec);
    }

    /// <inheritdoc />
    public void SubmitSprintWindow(in SdkSprintWindowSpec sprintWindow)
    {
        var priority = sprintWindow.Priority switch
        {
            SdkSprintPriority.MandatoryHard => SprintDirectivePriority.MandatoryHard,
            SdkSprintPriority.ContingencySafety => SprintDirectivePriority.ContingencySafety,
            _ => SprintDirectivePriority.UptimeOptimization
        };

        var decl = new SprintWindowDeclaration
        {
            RuleId = sprintWindow.WindowId != 0u ? sprintWindow.WindowId : (0x5800_0000u | (++_autoIdCounter)),
            StageIndex = 0,
            Tag = string.IsNullOrEmpty(sprintWindow.ReasonCode) ? null : sprintWindow.ReasonCode,
            Priority = priority,
            WindowStartSec = sprintWindow.StartSec,
            WindowEndSec = sprintWindow.EndSec,
            DeadlineSec = sprintWindow.EndSec,
            MinDistanceYalms = sprintWindow.MinDistanceYalms,
            IsMandatory = sprintWindow.Priority == SdkSprintPriority.MandatoryHard
        };

        _choreographyBuffer.SubmitSprintWindow(in decl);
    }

    /// <inheritdoc />
    public void SubmitPriorityTarget(in SdkPriorityTargetSpec priorityTarget)
    {
        if (priorityTarget.EntityId == 0UL && priorityTarget.DataId == 0u)
            return;

        if (priorityTarget.Priority > _highestPriorityTargetScore)
        {
            _highestPriorityTargetScore = priorityTarget.Priority;
            _priorityTargetEntityId = priorityTarget.EntityId;
            _priorityTargetDataId = priorityTarget.DataId;
            _priorityTargetKind = priorityTarget.Kind;
            _priorityTargetReasonCode = priorityTarget.ReasonCode;
        }
    }

    /// <inheritdoc />
    public void SubmitRadarMarker(in SdkRadarMarkerSpec marker)
    {
        if (_radarMarkerCount >= MaxRadarMarkers)
            return;

        if (marker.ExpiresAtSec > 0f && _frameNowSec > marker.ExpiresAtSec)
            return;

        _radarMarkers[_radarMarkerCount++] = new RadarLandmarkEntry
        {
            Id = marker.Id,
            Kind = (byte)marker.Kind,
            PosXZ = marker.PosXZ,
            SecondaryXZ = marker.SecondaryXZ,
            RadiusYalms = marker.RadiusYalms,
            ColorRgba = marker.ColorRgba,
            Label = marker.Label
        };
    }

    /// <inheritdoc />
    public void SubmitCombatHint(in SdkCombatHintSpec hint)
    {
        if (_combatHintCount < MaxCombatHints)
            _combatHints[_combatHintCount++] = hint;

        switch (hint.Kind)
        {
            case SdkCombatHintKind.TankSwap:
                _hasTankSwapHint = true;
                break;
            case SdkCombatHintKind.Cleanse:
                _hasCleanseHint = true;
                break;
            case SdkCombatHintKind.Dispel:
                _hasDispelHint = true;
                break;
            case SdkCombatHintKind.Mitigation:
                _hasMitigationHint = true;
                break;
            case SdkCombatHintKind.Interrupt:
                _hasInterruptHint = true;
                break;
        }
    }

    /// <inheritdoc />
    public void SetBranchState(byte activeBranchMask, byte resolvedBranchId = 0) =>
        _choreographyBuffer.SetBranchState(activeBranchMask, resolvedBranchId);

    /// <summary>将 SDK <see cref="SdkArenaBounds"/> 转换为宿主 <see cref="ArenaBounds"/>。</summary>
    internal static ArenaBounds ConvertArenaBounds(in SdkArenaBounds sdk)
    {
        var inset = sdk.PlayerEdgeInsetYalms > 0f ? sdk.PlayerEdgeInsetYalms : ArenaBounds.DefaultPlayerEdgeInsetYalms;
        switch (sdk.Shape)
        {
            case SdkArenaShape.Circle:
                return ArenaBounds.CreateCircle(sdk.CenterXZ, sdk.HalfWidthOrRadius, inset);

            case SdkArenaShape.Rect:
                return ArenaBounds.CreateRect(sdk.CenterXZ, sdk.HalfWidthOrRadius, sdk.HalfLength, sdk.RotationRad, inset);

            case SdkArenaShape.ConvexPolygon when sdk.VertexCount >= 3:
            {
                var count = Math.Min((int)sdk.VertexCount, 8);
                Span<Vector2> verts = stackalloc Vector2[count];
                for (var i = 0; i < count; i++)
                    verts[i] = sdk.Vertices[i];
                return ArenaBounds.CreateConvexPolygon(verts, inset);
            }

            case SdkArenaShape.CustomDiff:
            {
                var outer = sdk.HalfLength > 0.05f
                    ? ArenaBounds.CreateRect(sdk.CenterXZ, sdk.HalfWidthOrRadius, sdk.HalfLength, sdk.RotationRad, inset)
                    : ArenaBounds.CreateCircle(sdk.CenterXZ, sdk.HalfWidthOrRadius, inset);
                if (sdk.CutoutRadiusOrHalfWidth <= 0.05f)
                    return outer;

                var hole = sdk.CutoutHalfLength > 0.05f
                    ? ArenaBounds.CreateRect(sdk.CutoutCenterXZ, sdk.CutoutRadiusOrHalfWidth, sdk.CutoutHalfLength, sdk.RotationRad, 0f)
                    : ArenaBounds.CreateCircle(sdk.CutoutCenterXZ, sdk.CutoutRadiusOrHalfWidth, 0f);
                var holes = MemoryMarshal.CreateReadOnlySpan(ref hole, 1);
                return ArenaBounds.CreateComposite(outer, holes, inset);
            }

            default:
                return ArenaBounds.CreateUnbounded();
        }
    }

    private HazardPrimitive ConvertHazard(in SdkHazardSpec sdk)
    {
        var id = sdk.Id != 0u ? sdk.Id : (0x5000_0000u | (++_autoIdCounter));
        var certainty = (HazardCertainty)sdk.Certainty;
        var weight = sdk.DangerWeight > 0f ? sdk.DangerWeight : 1f;
        var startSec = sdk.StartSec;
        var endSec = sdk.EndSec > startSec ? sdk.EndSec : startSec + 0.5f;

        switch (sdk.Shape)
        {
            case SdkHazardShape.Circle:
                return HazardPrimitive.CreateCircle(
                    sdk.OriginXZ,
                    sdk.Param1,
                    startSec,
                    endSec,
                    certainty,
                    sdk.OwnerEntityId,
                    id,
                    weight,
                    sdk.IsMovingOrRotating,
                    sdk.LinearVelocity,
                    sdk.MotionRefSec);

            case SdkHazardShape.Donut:
                return HazardPrimitive.CreateDonut(
                    sdk.OriginXZ,
                    sdk.Param2,
                    sdk.Param1,
                    startSec,
                    endSec,
                    certainty,
                    sdk.OwnerEntityId,
                    id,
                    weight);

            case SdkHazardShape.Cone:
                return HazardPrimitive.CreateCone(
                    sdk.OriginXZ,
                    sdk.FacingRad,
                    sdk.Param1,
                    sdk.Param2,
                    startSec,
                    endSec,
                    certainty,
                    sdk.OwnerEntityId,
                    id,
                    weight,
                    sdk.IsMovingOrRotating,
                    sdk.AngularVelocityRadPerSec,
                    sdk.MotionRefSec);

            case SdkHazardShape.DonutSector:
                return HazardPrimitive.CreateDonutSector(
                    sdk.OriginXZ,
                    sdk.FacingRad,
                    sdk.Param2,
                    sdk.Param1,
                    sdk.Param3 > 0f ? sdk.Param3 : MathF.PI * 0.25f,
                    startSec,
                    endSec,
                    certainty,
                    sdk.OwnerEntityId,
                    id,
                    weight,
                    sdk.IsMovingOrRotating,
                    sdk.AngularVelocityRadPerSec,
                    sdk.MotionRefSec);

            case SdkHazardShape.Rect:
                return HazardPrimitive.CreateRect(
                    sdk.OriginXZ,
                    sdk.FacingRad,
                    sdk.Param1,
                    sdk.Param2,
                    sdk.Param3,
                    startSec,
                    endSec,
                    certainty,
                    sdk.OwnerEntityId,
                    id,
                    weight,
                    sdk.IsMovingOrRotating,
                    sdk.LinearVelocity,
                    sdk.AngularVelocityRadPerSec,
                    sdk.MotionRefSec);

            case SdkHazardShape.Cross:
                return HazardPrimitive.CreateCross(
                    sdk.OriginXZ,
                    sdk.FacingRad,
                    sdk.Param1,
                    sdk.Param2,
                    startSec,
                    endSec,
                    certainty,
                    sdk.OwnerEntityId,
                    id,
                    weight,
                    sdk.IsMovingOrRotating,
                    sdk.AngularVelocityRadPerSec,
                    sdk.MotionRefSec);

            case SdkHazardShape.Capsule:
                return HazardPrimitive.CreateCapsule(
                    sdk.OriginXZ,
                    sdk.SecondaryXZ,
                    sdk.Param1,
                    startSec,
                    endSec,
                    certainty,
                    sdk.OwnerEntityId,
                    id,
                    weight);

            case SdkHazardShape.Polygon:
            {
                var maxR = 0.5f;
                var count = Math.Min((int)sdk.VertexCount, 8);
                for (var i = 0; i < count; i++)
                {
                    var d = Vector2.Distance(sdk.OriginXZ, sdk.PolygonVertices[i]);
                    if (d > maxR)
                        maxR = d;
                }

                return HazardPrimitive.CreateCircle(
                    sdk.OriginXZ,
                    maxR,
                    startSec,
                    endSec,
                    certainty,
                    sdk.OwnerEntityId,
                    id,
                    weight);
            }

            default:
                return HazardPrimitive.CreateCircle(
                    sdk.OriginXZ,
                    MathF.Max(0.5f, sdk.Param1),
                    startSec,
                    endSec,
                    certainty,
                    sdk.OwnerEntityId,
                    id,
                    weight);
        }
    }

    private static GoalSpec ConvertGoal(in SdkGoalSpec goal)
    {
        var weight = goal.Weight > 0f ? goal.Weight : 2.5f;
        return goal.Kind switch
        {
            SdkGoalKind.SoakDisk => GoalSpec.CreateSoakDisk(
                goal.TargetXZ,
                goal.RadiusYalms > 0.1f ? goal.RadiusYalms : 1.5f,
                MathF.Max(weight, goal.IsMandatory ? 12f : 6f)),

            SdkGoalKind.StackOnAlly => GoalSpec.CreateSoakDisk(
                goal.TargetXZ,
                goal.RadiusYalms > 0.1f ? goal.RadiusYalms : 3.0f,
                MathF.Max(weight, 10f)),

            SdkGoalKind.FollowNpc => GoalSpec.CreateNpcOracleGoal(
                goal.TargetXZ,
                Math.Clamp(weight, 0.1f, 1.0f),
                goal.RadiusYalms > 0.5f ? goal.RadiusYalms : 2.0f),

            _ => GoalSpec.CreatePointAnchor(
                goal.TargetXZ,
                goal.DeadbandYalms > 0.05f ? goal.DeadbandYalms : 0.35f,
                MathF.Max(weight, goal.IsMandatory ? 10f : 2.5f))
        };
    }

    private static bool AreSdkBoundsEqual(in SdkArenaBounds a, in SdkArenaBounds b)
    {
        if (a.Shape != b.Shape
            || a.CenterXZ != b.CenterXZ
            || a.HalfWidthOrRadius != b.HalfWidthOrRadius
            || a.HalfLength != b.HalfLength
            || a.RotationRad != b.RotationRad
            || a.PlayerEdgeInsetYalms != b.PlayerEdgeInsetYalms
            || a.VertexCount != b.VertexCount
            || a.CutoutCenterXZ != b.CutoutCenterXZ
            || a.CutoutRadiusOrHalfWidth != b.CutoutRadiusOrHalfWidth
            || a.CutoutHalfLength != b.CutoutHalfLength)
        {
            return false;
        }

        if (a.Shape == SdkArenaShape.ConvexPolygon)
        {
            var count = Math.Min((int)a.VertexCount, 8);
            for (var i = 0; i < count; i++)
            {
                if (a.Vertices[i] != b.Vertices[i])
                    return false;
            }
        }

        return true;
    }
}
