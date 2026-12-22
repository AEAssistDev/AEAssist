using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Trust;

/// <summary>
/// 单帧零分配自动机制感知器：
/// 从 <see cref="CombatFrame"/> 的敌方读条（<c>CastLocation</c>/<c>CastRotation</c> +
/// <see cref="IMemApiData.TryGetActionGeometry"/>）、副本清单技能黑白名单与参数化覆写规则、
/// <c>OnlineDataCenter</c> 常见 AoE 名单以及 <see cref="CombatEvent"/>（<c>MapEffect</c>/<c>Tether</c>/<c>Headmarker</c>）
/// 实时生成 <see cref="HazardPrimitive"/> 写入 <see cref="SolverWorkspace"/> 或目标缓冲，
/// 同时自动标注 <see cref="HazardCertainty.DeterministicStatic"/> / <see cref="HazardCertainty.SelfOwnedDynamic"/> /
/// <see cref="HazardCertainty.AllyOwnedDynamic"/>。
/// 热路径单线程、零堆分配。
/// </summary>
public sealed class AutoHazardSensor
{
    private const float AutoAoeMaxRadiusYalms = 44f;
    private const float CastSettlementWindowSec = 0.35f;
    private const float DefaultConeHalfAngleRad = MathF.PI / 4f;
    private const float DefaultWideConeHalfAngleRad = MathF.PI / 3f;
    private const float DefaultHeadmarkerRadiusYalms = 5.0f;
    private const float DefaultHeadmarkerDurationSec = 5.0f;
    private const float DefaultTetherHalfWidthYalms = 2.0f;
    private const float DefaultTetherDurationSec = 6.0f;
    private const float DefaultMapEffectRadiusYalms = 6.0f;
    private const float DefaultMapEffectDurationSec = 4.5f;
    private const int MaxTrackedEvents = 32;

    private readonly IMemApiData _data;
    private readonly IMemApiCombatEventCapture? _eventCapture;
    private readonly CombatEvent[] _captureScratch = new CombatEvent[64];
    private readonly TrackedEventHazard[] _eventHazards = new TrackedEventHazard[MaxTrackedEvents];

    // 绑定清单时一次性预建查找表，避免每帧分配。
    private readonly HashSet<uint> _whitelist = [];
    private readonly HashSet<uint> _blacklist = [];
    private readonly HashSet<uint> _avoidSpells = [];
    private MechanicOverrideRule[] _overrideRules = [];
    private uint _boundTerritoryId;
    private ulong _lastProcessedEventSequence;
    private int _activeEventHazardCount;

    /// <summary>构造自动机制感知器。</summary>
    public AutoHazardSensor(IMemApiData data, IMemApiCombatEventCapture? eventCapture = null)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _eventCapture = eventCapture;
    }

    /// <summary>当前绑定的副本清单 TerritoryId（0 表示未绑定）。</summary>
    public uint BoundTerritoryId => _boundTerritoryId;

    /// <summary>当前正在追踪的事件类危险数（MapEffect / Tether / Headmarker）。</summary>
    public int TrackedEventHazardCount => _activeEventHazardCount;

    /// <summary>
    /// 绑定副本清单并预建黑白名单与机制覆写表（仅在切本或清单重载时调用，不在每帧调用）。
    /// </summary>
    public void BindManifest(DungeonManifest? manifest)
    {
        _whitelist.Clear();
        _blacklist.Clear();
        _avoidSpells.Clear();

        if (manifest is null)
        {
            _boundTerritoryId = 0;
            _overrideRules = [];
            return;
        }

        _boundTerritoryId = manifest.TerritoryId;
        for (var i = 0; i < manifest.HazardWhitelistActionIds.Count; i++)
            _whitelist.Add(manifest.HazardWhitelistActionIds[i]);
        for (var i = 0; i < manifest.HazardBlacklistActionIds.Count; i++)
            _blacklist.Add(manifest.HazardBlacklistActionIds[i]);
        for (var i = 0; i < manifest.AvoidSpellActionIds.Count; i++)
            _avoidSpells.Add(manifest.AvoidSpellActionIds[i]);

        _overrideRules = manifest.MechanicOverrides.Count > 0
            ? manifest.MechanicOverrides.ToArray()
            : [];
    }

    /// <summary>清空全部追踪中的瞬态事件危险（切图/团灭/重置时调用）。</summary>
    public void ResetTransientEvents()
    {
        Array.Clear(_eventHazards);
        _activeEventHazardCount = 0;
        _lastProcessedEventSequence = 0;
    }

    /// <summary>
    /// 单帧零分配采集全部活跃危险原语并直接写入 <see cref="SolverWorkspace"/>（同时更新 <c>ActiveHazardCount</c>）。
    /// </summary>
    public int SenseIntoWorkspace(
        in CombatFrame frame,
        SolverWorkspace workspace,
        float nowSec,
        PartyPlayMode partyMode = PartyPlayMode.HumanPartyMode,
        DutyEntryMode entryMode = DutyEntryMode.DutySupport,
        IReadOnlySet<uint>? onlineAoeActions = null)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        var count = SenseHazards(in frame, workspace.Hazards, nowSec, partyMode, entryMode, onlineAoeActions);
        workspace.ActiveHazardCount = count;
        return count;
    }

    /// <summary>
    /// 单帧零分配采集全部活跃危险原语写入 <paramref name="destination"/>，返回实际写入数量。
    /// </summary>
    public int SenseHazards(
        in CombatFrame frame,
        Span<HazardPrimitive> destination,
        float nowSec,
        PartyPlayMode partyMode = PartyPlayMode.HumanPartyMode,
        DutyEntryMode entryMode = DutyEntryMode.DutySupport,
        IReadOnlySet<uint>? onlineAoeActions = null)
    {
        if (destination.IsEmpty)
            return 0;

        // 1. 摄取本帧战斗事件（含可选原生事件捕获窥视，零分配）并清理已过期事件原语。
        IngestEvents(frame.Events.Events.Span, nowSec);
        if (_eventCapture is not null)
        {
            var peeked = _eventCapture.CopyPendingEvents(_captureScratch, out _);
            if (peeked > 0)
                IngestEvents(_captureScratch.AsSpan(0, peeked), nowSec);
        }

        PruneExpiredEvents(nowSec);

        var written = 0;
        var playerRole = frame.Player.Role;
        var playerId = frame.Player.ObjectId;
        var entities = frame.Entities.Span;
        var party = frame.Party.Span;

        // 2. 扫描所有敌方实体的活跃读条。
        for (var i = 0; i < entities.Length && written < destination.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            if (entity.Category != CombatEntityCategory.Hostile
                || entity.IsDead == true
                || entity.IsCasting != true
                || entity.CastActionId is not { } actionId
                || actionId == 0)
            {
                continue;
            }

            // 黑名单直接屏蔽。
            if (_blacklist.Contains(actionId))
                continue;

            var castRemainingSec = entity.CastRemainingMs is { } remMs && remMs > 0
                ? remMs / 1000f
                : 3.0f;

            // 先检查副本清单中的参数化覆写规则（按职能与模式过滤）。
            var matchedOverride = FindMatchingOverride(actionId, playerRole, partyMode, entryMode);
            if (matchedOverride is not null)
            {
                if (matchedOverride.Kind == MechanicOverrideKind.IgnoreHazard)
                    continue;

                if (matchedOverride.Kind == MechanicOverrideKind.ForceHazard)
                {
                    if (TryBuildOverrideHazard(
                            in entity,
                            matchedOverride,
                            actionId,
                            castRemainingSec,
                            nowSec,
                            playerId,
                            entities,
                            party,
                            out var overrideHazard))
                    {
                        destination[written++] = overrideHazard;
                    }

                    continue;
                }
            }

            // 自动几何解析：查 IMemApiData.TryGetActionGeometry + 白名单 / OnlineDataCenter.AoeActions。
            if (!_data.TryGetActionGeometry(actionId, out var geom))
                continue;

            var isWhitelisted = _whitelist.Contains(actionId) || _avoidSpells.Contains(actionId);
            var isOnlineAoe = onlineAoeActions is not null && onlineAoeActions.Contains(actionId);

            if (!ShouldEmitAutoGeometry(in geom, isWhitelisted, isOnlineAoe))
                continue;

            if (TryBuildGeometryHazard(
                    in entity,
                    in geom,
                    actionId,
                    castRemainingSec,
                    nowSec,
                    playerId,
                    entities,
                    party,
                    out var hazard))
            {
                destination[written++] = hazard;
            }
        }

        // 3. 将追踪中的 MapEffect / Tether / Headmarker 转为实时 HazardPrimitive。
        var playerSnapshot = frame.Player;
        for (var i = 0; i < _activeEventHazardCount && written < destination.Length; i++)
        {
            ref readonly var ev = ref _eventHazards[i];
            if (TryMaterializeEventHazard(in ev, playerId, entities, party, in playerSnapshot, out var evHazard))
                destination[written++] = evHazard;
        }

        return written;
    }

    private void IngestEvents(ReadOnlySpan<CombatEvent> events, float nowSec)
    {
        for (var i = 0; i < events.Length; i++)
        {
            ref readonly var ev = ref events[i];
            if (ev.SourceSequence != 0 && ev.SourceSequence <= _lastProcessedEventSequence)
                continue;
            if (ev.SourceSequence > _lastProcessedEventSequence)
                _lastProcessedEventSequence = ev.SourceSequence;

            switch (ev.Kind)
            {
                case CombatEventKind.Headmarker:
                {
                    var targetId = ev.TargetObjectId ?? ev.ActorObjectId;
                    if (targetId == 0)
                        break;

                    UpsertEventHazard(new TrackedEventHazard(
                        EventKind: CombatEventKind.Headmarker,
                        Id: ComputeStableId(0x484D_0000u, ev.ActionId, targetId),
                        SourceEntityId: ev.ActorObjectId,
                        TargetEntityId: targetId,
                        FixedPosition: ev.EffectPositionYalms ?? Vector3.Zero,
                        HasFixedPosition: ev.EffectPositionYalms.HasValue,
                        RadiusOrHalfWidth: DefaultHeadmarkerRadiusYalms,
                        StartSec: nowSec + DefaultHeadmarkerDurationSec,
                        EndSec: nowSec + DefaultHeadmarkerDurationSec + CastSettlementWindowSec));
                    break;
                }

                case CombatEventKind.Tether:
                {
                    var targetId = ev.TargetObjectId ?? 0UL;
                    if (ev.ActorObjectId == 0 || targetId == 0)
                        break;

                    UpsertEventHazard(new TrackedEventHazard(
                        EventKind: CombatEventKind.Tether,
                        Id: ComputeStableId(0x5445_0000u, ev.ActionId, targetId),
                        SourceEntityId: ev.ActorObjectId,
                        TargetEntityId: targetId,
                        FixedPosition: Vector3.Zero,
                        HasFixedPosition: false,
                        RadiusOrHalfWidth: DefaultTetherHalfWidthYalms,
                        StartSec: nowSec + DefaultTetherDurationSec,
                        EndSec: nowSec + DefaultTetherDurationSec + CastSettlementWindowSec));
                    break;
                }

                case CombatEventKind.TetherBroken:
                {
                    RemoveTether(ev.ActorObjectId, ev.TargetObjectId ?? 0UL);
                    break;
                }

                case CombatEventKind.MapEffect:
                {
                    if (!ev.EffectPositionYalms.HasValue)
                        break;

                    UpsertEventHazard(new TrackedEventHazard(
                        EventKind: CombatEventKind.MapEffect,
                        Id: ComputeStableId(0x4D45_0000u, ev.AuxiliaryValue, ev.ActionId),
                        SourceEntityId: ev.ActorObjectId,
                        TargetEntityId: 0UL,
                        FixedPosition: ev.EffectPositionYalms.Value,
                        HasFixedPosition: true,
                        RadiusOrHalfWidth: DefaultMapEffectRadiusYalms,
                        StartSec: nowSec,
                        EndSec: nowSec + DefaultMapEffectDurationSec));
                    break;
                }
            }
        }
    }

    private void UpsertEventHazard(in TrackedEventHazard entry)
    {
        for (var i = 0; i < _activeEventHazardCount; i++)
        {
            if (_eventHazards[i].Id == entry.Id)
            {
                _eventHazards[i] = entry;
                return;
            }
        }

        if (_activeEventHazardCount < MaxTrackedEvents)
        {
            _eventHazards[_activeEventHazardCount++] = entry;
            return;
        }

        // 满槽时替换最早过期的条目。
        var oldestIdx = 0;
        var minEnd = _eventHazards[0].EndSec;
        for (var i = 1; i < _activeEventHazardCount; i++)
        {
            if (_eventHazards[i].EndSec < minEnd)
            {
                minEnd = _eventHazards[i].EndSec;
                oldestIdx = i;
            }
        }

        _eventHazards[oldestIdx] = entry;
    }

    private void RemoveTether(ulong sourceId, ulong targetId)
    {
        for (var i = _activeEventHazardCount - 1; i >= 0; i--)
        {
            ref readonly var item = ref _eventHazards[i];
            if (item.EventKind != CombatEventKind.Tether)
                continue;

            var match = (item.SourceEntityId == sourceId && (targetId == 0 || item.TargetEntityId == targetId))
                || (sourceId != 0 && item.TargetEntityId == sourceId);
            if (!match)
                continue;

            _activeEventHazardCount--;
            _eventHazards[i] = _eventHazards[_activeEventHazardCount];
        }
    }

    private void PruneExpiredEvents(float nowSec)
    {
        for (var i = _activeEventHazardCount - 1; i >= 0; i--)
        {
            if (_eventHazards[i].EndSec <= nowSec)
            {
                _activeEventHazardCount--;
                _eventHazards[i] = _eventHazards[_activeEventHazardCount];
            }
        }
    }

    private bool TryMaterializeEventHazard(
        in TrackedEventHazard ev,
        ulong playerId,
        ReadOnlySpan<EntitySnapshot> entities,
        ReadOnlySpan<PartyMemberSnapshot> party,
        in PlayerSnapshot player,
        out HazardPrimitive hazard)
    {
        hazard = default;

        switch (ev.EventKind)
        {
            case CombatEventKind.MapEffect:
            {
                if (!ev.HasFixedPosition)
                    return false;
                hazard = HazardPrimitive.CreateCircle(
                    new Vector2(ev.FixedPosition.X, ev.FixedPosition.Z),
                    ev.RadiusOrHalfWidth,
                    ev.StartSec,
                    ev.EndSec,
                    HazardCertainty.DeterministicStatic,
                    ownerEntityId: ev.SourceEntityId,
                    id: ev.Id);
                return true;
            }

            case CombatEventKind.Headmarker:
            {
                var certainty = ClassifyTargetCertainty(ev.TargetEntityId, playerId, party, hasGroundLocation: false);
                if (!TryResolveEntityPositionXZ(ev.TargetEntityId, playerId, in player, entities, party, out var center))
                {
                    if (!ev.HasFixedPosition)
                        return false;
                    center = new Vector2(ev.FixedPosition.X, ev.FixedPosition.Z);
                }

                hazard = HazardPrimitive.CreateCircle(
                    center,
                    ev.RadiusOrHalfWidth,
                    ev.StartSec,
                    ev.EndSec,
                    certainty,
                    ownerEntityId: ev.TargetEntityId,
                    id: ev.Id);
                return true;
            }

            case CombatEventKind.Tether:
            {
                if (!TryResolveEntityPositionXZ(ev.SourceEntityId, playerId, in player, entities, party, out var src)
                    || !TryResolveEntityPositionXZ(ev.TargetEntityId, playerId, in player, entities, party, out var dst))
                {
                    return false;
                }

                var certainty = ClassifyTargetCertainty(ev.TargetEntityId, playerId, party, hasGroundLocation: false);
                hazard = HazardPrimitive.CreateCapsule(
                    src,
                    dst,
                    ev.RadiusOrHalfWidth,
                    ev.StartSec,
                    ev.EndSec,
                    certainty,
                    ownerEntityId: ev.TargetEntityId,
                    id: ev.Id);
                return true;
            }

            default:
                return false;
        }
    }

    private MechanicOverrideRule? FindMatchingOverride(
        uint actionId,
        JobRole? role,
        PartyPlayMode partyMode,
        DutyEntryMode entryMode)
    {
        for (var i = 0; i < _overrideRules.Length; i++)
        {
            var rule = _overrideRules[i];
            if (rule.ActionId == actionId && rule.Matches(role, partyMode, entryMode))
                return rule;
        }

        return null;
    }

    private static bool ShouldEmitAutoGeometry(in ActionGeometryInfo geom, bool isWhitelisted, bool isOnlineAoe)
    {
        if (geom.EffectRange == 0)
            return false;

        if (isWhitelisted)
            return true;

        // 排除单目标（CastType 1）与超大半径全屏死刑/AOE（>= 45y），除非显式加入白名单。
        if (geom.CastType <= 1)
            return false;

        if (geom.EffectRange > AutoAoeMaxRadiusYalms)
            return false;

        if (isOnlineAoe)
            return true;

        return geom.CastType is 2 or 3 or 4 or 5 or 6 or 7 or 8 or 10 or 11 or 12 or 13;
    }

    private static bool TryBuildOverrideHazard(
        in EntitySnapshot caster,
        MechanicOverrideRule rule,
        uint actionId,
        float castRemainingSec,
        float nowSec,
        ulong playerId,
        ReadOnlySpan<EntitySnapshot> entities,
        ReadOnlySpan<PartyMemberSnapshot> party,
        out HazardPrimitive hazard)
    {
        hazard = default;
        var origin3D = rule.AnchorPoint is not null
            ? rule.AnchorPoint.ToVector3()
            : caster.CastLocation ?? caster.PositionYalms;
        if (origin3D is not { } o)
            return false;

        var originXZ = new Vector2(o.X, o.Z);
        var facing = caster.CastRotation ?? caster.FacingRadians ?? 0f;
        var duration = castRemainingSec > 0.05f ? castRemainingSec : rule.DurationSec;
        var impactSec = nowSec + MathF.Max(0.15f, duration);
        var startSec = impactSec;
        var endSec = impactSec + CastSettlementWindowSec;
        var id = ComputeStableId(0x4F56_0000u, actionId, caster.ObjectId);
        var targetId = caster.CastTargetObjectId ?? 0UL;
        var certainty = rule.Certainty != HazardCertainty.DeterministicStatic
            ? rule.Certainty
            : ClassifyTargetCertainty(targetId, playerId, party, caster.CastLocation.HasValue);

        if (certainty != HazardCertainty.DeterministicStatic && targetId != 0
            && TryResolveNonPlayerPositionXZ(targetId, entities, party, out var targetPos))
        {
            originXZ = targetPos;
        }

        var kind = rule.OverrideHazardKind ?? HazardKind.Circle;
        var p1 = rule.RadiusOrLengthYalms > 0f ? rule.RadiusOrLengthYalms : 6f;
        var p2 = rule.InnerRadiusOrHalfWidthYalms;

        hazard = kind switch
        {
            HazardKind.Circle => HazardPrimitive.CreateCircle(originXZ, p1, startSec, endSec, certainty, targetId, id),
            HazardKind.Donut => HazardPrimitive.CreateDonut(originXZ, p2 > 0f ? p2 : p1 * 0.4f, p1, startSec, endSec, certainty, targetId, id),
            HazardKind.Cone => HazardPrimitive.CreateCone(originXZ, facing, p1, rule.HalfAngleDegrees * (MathF.PI / 180f), startSec, endSec, certainty, targetId, id),
            HazardKind.Rect => HazardPrimitive.CreateRect(originXZ, facing, p1, p2 > 0f ? p2 : 2.5f, 0f, startSec, endSec, certainty, targetId, id),
            HazardKind.Cross => HazardPrimitive.CreateCross(originXZ, facing, p1, p2 > 0f ? p2 : 2.5f, startSec, endSec, certainty, targetId, id),
            _ => HazardPrimitive.CreateCircle(originXZ, p1, startSec, endSec, certainty, targetId, id)
        };
        return true;
    }

    private static bool TryBuildGeometryHazard(
        in EntitySnapshot caster,
        in ActionGeometryInfo geom,
        uint actionId,
        float castRemainingSec,
        float nowSec,
        ulong playerId,
        ReadOnlySpan<EntitySnapshot> entities,
        ReadOnlySpan<PartyMemberSnapshot> party,
        out HazardPrimitive hazard)
    {
        hazard = default;
        if (caster.PositionYalms is not { } casterPos3D && !caster.CastLocation.HasValue)
            return false;

        var casterPos = caster.PositionYalms ?? caster.CastLocation!.Value;
        var casterXZ = new Vector2(casterPos.X, casterPos.Z);
        var facing = caster.CastRotation ?? caster.FacingRadians ?? 0f;
        var impactSec = nowSec + MathF.Max(0.15f, castRemainingSec);
        var startSec = impactSec;
        var endSec = impactSec + CastSettlementWindowSec;
        var id = ComputeStableId(0x4341_0000u, actionId, caster.ObjectId);
        var targetId = caster.CastTargetObjectId ?? 0UL;
        var effectRange = (float)geom.EffectRange;
        var halfWidth = geom.XAxisModifier > 0 ? geom.XAxisModifier * 0.5f : 2.0f;

        // 地面锁定读条（CastLocation 有值）默认属于确定性静态原语；锁目标追踪技能按目标归属标注 Self/Ally 动态原语。
        var hasGroundLoc = caster.CastLocation.HasValue && (geom.TargetArea || geom.CastType is 6 or 7);
        var certainty = ClassifyTargetCertainty(targetId, playerId, party, hasGroundLoc);

        switch (geom.CastType)
        {
            // 2: 目标/地面圆形；6/7: 地面目标圆形。
            case 2:
            case 6:
            case 7:
            {
                Vector2 center;
                if (caster.CastLocation is { } castLoc)
                {
                    center = new Vector2(castLoc.X, castLoc.Z);
                    if (geom.TargetArea || geom.CastType is 6 or 7)
                        certainty = HazardCertainty.DeterministicStatic;
                }
                else if (targetId != 0 && TryResolveNonPlayerPositionXZ(targetId, entities, party, out var targetXZ))
                {
                    center = targetXZ;
                }
                else
                {
                    center = casterXZ;
                }

                hazard = HazardPrimitive.CreateCircle(center, effectRange, startSec, endSec, certainty, targetId, id);
                return true;
            }

            // 5: 自身中心钢铁圆形。
            case 5:
            {
                var center = caster.CastLocation is { } loc ? new Vector2(loc.X, loc.Z) : casterXZ;
                hazard = HazardPrimitive.CreateCircle(center, effectRange, startSec, endSec, HazardCertainty.DeterministicStatic, caster.ObjectId, id);
                return true;
            }

            // 3 / 13: 定向扇形。
            case 3:
            case 13:
            {
                var halfAngle = geom.CastType == 13 ? DefaultWideConeHalfAngleRad : DefaultConeHalfAngleRad;
                if (geom.XAxisModifier is >= 10 and <= 180)
                    halfAngle = Math.Clamp(geom.XAxisModifier * 0.5f * (MathF.PI / 180f), 0.1f, MathF.PI);

                var origin = caster.CastLocation is { } loc && geom.TargetArea
                    ? new Vector2(loc.X, loc.Z)
                    : casterXZ;
                hazard = HazardPrimitive.CreateCone(origin, facing, effectRange, halfAngle, startSec, endSec, certainty, targetId != 0 ? targetId : caster.ObjectId, id);
                return true;
            }

            // 4 / 8 / 12: 定向直线矩形。
            case 4:
            case 8:
            case 12:
            {
                var origin = casterXZ;
                var rectFacing = facing;
                var length = effectRange;

                if (geom.CastType == 8 && caster.CastLocation is { } loc)
                {
                    var delta = new Vector2(loc.X, loc.Z) - origin;
                    var dist = delta.Length();
                    if (dist > 0.2f)
                    {
                        rectFacing = MathF.Atan2(delta.X, delta.Y);
                        length = MathF.Max(dist, effectRange);
                    }
                }

                var backLength = geom.CastType == 12 ? effectRange : 0f;
                hazard = HazardPrimitive.CreateRect(origin, rectFacing, length, halfWidth, backLength, startSec, endSec, certainty, targetId != 0 ? targetId : caster.ObjectId, id);
                return true;
            }

            // 10: 月环。
            case 10:
            {
                var center = caster.CastLocation is { } loc ? new Vector2(loc.X, loc.Z) : casterXZ;
                var innerR = geom.XAxisModifier > 0 && geom.XAxisModifier < geom.EffectRange
                    ? (float)geom.XAxisModifier
                    : MathF.Max(1f, effectRange * 0.4f);
                hazard = HazardPrimitive.CreateDonut(center, innerR, effectRange, startSec, endSec, HazardCertainty.DeterministicStatic, caster.ObjectId, id);
                return true;
            }

            // 11: 十字形。
            case 11:
            {
                var center = caster.CastLocation is { } loc ? new Vector2(loc.X, loc.Z) : casterXZ;
                hazard = HazardPrimitive.CreateCross(center, facing, effectRange, halfWidth, startSec, endSec, HazardCertainty.DeterministicStatic, caster.ObjectId, id);
                return true;
            }

            default:
                return false;
        }
    }

    private static HazardCertainty ClassifyTargetCertainty(
        ulong targetEntityId,
        ulong playerId,
        ReadOnlySpan<PartyMemberSnapshot> party,
        bool hasGroundLocation)
    {
        if (hasGroundLocation || targetEntityId == 0)
            return HazardCertainty.DeterministicStatic;

        if (playerId != 0 && targetEntityId == playerId)
            return HazardCertainty.SelfOwnedDynamic;

        for (var i = 0; i < party.Length; i++)
        {
            if (party[i].ObjectId == targetEntityId)
                return HazardCertainty.AllyOwnedDynamic;
        }

        return HazardCertainty.DeterministicStatic;
    }

    private static bool TryResolveEntityPositionXZ(
        ulong entityId,
        ulong playerId,
        in PlayerSnapshot player,
        ReadOnlySpan<EntitySnapshot> entities,
        ReadOnlySpan<PartyMemberSnapshot> party,
        out Vector2 posXZ)
    {
        if (entityId != 0 && entityId == playerId && player.PositionYalms is { } p)
        {
            posXZ = new Vector2(p.X, p.Z);
            return true;
        }

        return TryResolveNonPlayerPositionXZ(entityId, entities, party, out posXZ);
    }

    private static bool TryResolveNonPlayerPositionXZ(
        ulong entityId,
        ReadOnlySpan<EntitySnapshot> entities,
        ReadOnlySpan<PartyMemberSnapshot> party,
        out Vector2 posXZ)
    {
        for (var i = 0; i < party.Length; i++)
        {
            if (party[i].ObjectId == entityId && party[i].PositionYalms is { } pp)
            {
                posXZ = new Vector2(pp.X, pp.Z);
                return true;
            }
        }

        for (var i = 0; i < entities.Length; i++)
        {
            if (entities[i].ObjectId == entityId && entities[i].PositionYalms is { } ep)
            {
                posXZ = new Vector2(ep.X, ep.Z);
                return true;
            }
        }

        posXZ = Vector2.Zero;
        return false;
    }

    private static uint ComputeStableId(uint tag, uint actionId, ulong entityId)
    {
        var hash = tag ^ (actionId * 2654435761u) ^ (uint)(entityId ^ (entityId >> 32));
        return hash == 0 ? 1u : hash;
    }

    private readonly record struct TrackedEventHazard(
        CombatEventKind EventKind,
        uint Id,
        ulong SourceEntityId,
        ulong TargetEntityId,
        Vector3 FixedPosition,
        bool HasFixedPosition,
        float RadiusOrHalfWidth,
        float StartSec,
        float EndSec);
}
