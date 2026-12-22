using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.Trust;

/// <summary>
/// 预分配零分配实体状态跟踪器与事件派发器（容量 256）：
/// 每帧对 <see cref="CombatFrame.Entities"/> 执行确定性帧间差分，向活跃 <see cref="EncounterModule"/>
/// 派发实体生命周期与底层字段变化事件以及全部 <see cref="CombatFrame.Events"/>，并组装零堆分配 <see cref="EncounterWorldView"/>。
/// </summary>
public sealed class EncounterWorldTracker
{
    /// <summary>单帧可追踪的最大场内实体数。</summary>
    public const int MaxTrackedEntities = 256;

    /// <summary>单帧可缓存的最大小队成员数。</summary>
    public const int MaxPartyMembers = 8;

    /// <summary>单帧可缓存的最大状态效果数。</summary>
    public const int MaxStatuses = 128;

    private struct TrackedSlot
    {
        public ulong EntityId;
        public uint LastSeenGeneration;
        public EncounterActor Actor;
    }

    private readonly TrackedSlot[] _tracked = new TrackedSlot[MaxTrackedEntities];
    private readonly EncounterActor[] _actorsScratch = new EncounterActor[MaxTrackedEntities];
    private readonly EncounterActor[] _partyScratch = new EncounterActor[MaxPartyMembers];
    private readonly EncounterStatus[] _statusesScratch = new EncounterStatus[MaxStatuses];
    private readonly EncounterBlackboard _fallbackBlackboard = new();
    private readonly PartyPositionResolver _partyPositionResolver;

    private PartyRosterSnapshot _lastPartyRoster;
    private int _trackedCount;
    private int _lastActorCount;
    private int _lastPartyCount;
    private int _lastStatusCount;
    private uint _generation;
    private float _lastFrameSec;
    private bool _hasLastFrame;

    /// <summary>构造预分配零分配实体追踪器（可注入 <see cref="PartyPositionResolver"/>）。</summary>
    public EncounterWorldTracker(PartyPositionResolver? partyPositionResolver = null)
    {
        _partyPositionResolver = partyPositionResolver ?? new PartyPositionResolver();
    }

    /// <summary>最近一帧通过 <see cref="PartyPositionResolver"/> 确定的 8 人无碰撞小队站位快照。</summary>
    public PartyRosterSnapshot LastPartyRoster => _lastPartyRoster;

    /// <summary>当前正在追踪的实体槽位数。</summary>
    public int TrackedCount => _trackedCount;

    /// <summary>最近一帧的场内实体切片（零分配）。</summary>
    public ReadOnlySpan<EncounterActor> LastActors => _actorsScratch.AsSpan(0, _lastActorCount);

    /// <summary>最近一帧的小队成员切片（零分配）。</summary>
    public ReadOnlySpan<EncounterActor> LastParty => _partyScratch.AsSpan(0, _lastPartyCount);

    /// <summary>清空全部追踪表与帧计数（团灭重置或切本卸载时调用，0 B 堆分配）。</summary>
    public void Reset()
    {
        Array.Clear(_tracked, 0, _trackedCount);
        _trackedCount = 0;
        _lastActorCount = 0;
        _lastPartyCount = 0;
        _lastStatusCount = 0;
        _generation = 0u;
        _lastFrameSec = 0f;
        _hasLastFrame = false;
        _lastPartyRoster = default;
        _fallbackBlackboard.ResetRun();
    }

    /// <summary>
    /// 处理单帧战斗快照：执行实体帧间差分、派发全部事件至 <paramref name="activeModule"/>，
    /// 并输出借用内部预分配缓冲的只读 <see cref="EncounterWorldView"/>（稳态 0 B 堆分配）。
    /// </summary>
    public EncounterWorldView ProcessFrame(
        in CombatFrame frame,
        EncounterModule? activeModule,
        uint primaryBossDataId = 0u,
        PartyPositionOverrideTable? partyOverrides = null)
    {
        var nowSec = frame.Header.SampledAtMs * 0.001f;
        var deltaSec = _hasLastFrame ? Math.Clamp(nowSec - _lastFrameSec, 0f, 1.0f) : 0f;
        _lastFrameSec = nowSec;
        _hasLastFrame = true;
        _generation++;
        if (_generation == 0u)
            _generation = 1u;

        // 1. 解析全队 8 人无碰撞确定性站位名册（MT..D4，0 B 分配）并组装本地玩家与小队切片。
        var roster = _partyPositionResolver.Resolve(in frame, partyOverrides);
        _lastPartyRoster = roster;

        var playerSnap = frame.Player;
        var selfId = playerSnap.ObjectId;
        var playerActor = EncounterActor.FromPlayer(in playerSnap, partySlot: 0);
        if (roster.SelfPosition != PartyPosition.None && playerActor.PartyPosition != roster.SelfPosition)
            playerActor = playerActor with { PartyPosition = roster.SelfPosition };

        var partyCount = BuildPartySlice(in frame, in playerActor, in roster, selfId, out var playerSlot);
        _lastPartyCount = partyCount;

        // 2. 组装状态快照切片（读取原生 StatusSnapshot.ExtraParam）。
        var statuses = frame.Statuses.Span;
        var statusCount = Math.Min(statuses.Length, MaxStatuses);
        for (var i = 0; i < statusCount; i++)
            _statusesScratch[i] = EncounterStatus.FromSnapshot(in statuses[i]);
        _lastStatusCount = statusCount;

        // 3. 扫描当前帧实体，执行确定性差分并识别主 Boss。
        var entities = frame.Entities.Span;
        var targetId = frame.CurrentTarget.ObjectId ?? frame.Player.CurrentTargetObjectId ?? 0UL;
        var actorCount = 0;
        var hasPrimaryBoss = false;
        var primaryBossScore = 0;
        EncounterActor primaryBoss = default;

        for (var i = 0; i < entities.Length && actorCount < MaxTrackedEntities; i++)
        {
            ref readonly var entity = ref entities[i];
            if (entity.ObjectId == 0UL)
                continue;

            ResolvePartyMeta(entity.ObjectId, partyCount, out var pSlot, out var pPos, out var isBuddy);
            var actor = new EncounterActor(
                in entity,
                partySlot: pSlot,
                partyPosition: pPos,
                isNpcBuddy: isBuddy);

            _actorsScratch[actorCount++] = actor;

            // 识别主 Boss（优先匹配显式 primaryBossDataId，其次 IsBoss，其次当前敌对目标）。
            var bossScore = 0;
            if (primaryBossDataId != 0u && actor.DataId == primaryBossDataId && !actor.IsDead)
                bossScore = 3;
            else if (entity.IsBoss == true && !actor.IsDead)
                bossScore = 2;
            else if (targetId != 0UL && actor.EntityId == targetId && actor.IsHostile && !actor.IsDead)
                bossScore = 1;

            if (bossScore > primaryBossScore)
            {
                primaryBossScore = bossScore;
                primaryBoss = actor;
                hasPrimaryBoss = true;
            }

            // 帧间实体差分与生命周期事件派发。
            DiffAndTrackEntity(in actor, activeModule, nowSec);
        }
        _lastActorCount = actorCount;

        // 4. 检测本帧消失的实体，按确定性顺序派发 OnActorDestroyed 并原地压缩表。
        SweepDestroyedEntities(activeModule, nowSec);

        // 5. 派发 CombatFrame.Events 中的全部网络与战斗事件。
        if (activeModule is not null)
        {
            var eventsSpan = frame.Events.Events.Span;
            for (var i = 0; i < eventsSpan.Length; i++)
                DispatchCombatEvent(in eventsSpan[i], activeModule, in playerActor, actorCount, partyCount, statusCount, nowSec);
        }

        // 6. 组装零分配 EncounterWorldView。
        return new EncounterWorldView
        {
            NowSec = nowSec,
            DeltaSec = deltaSec,
            TerritoryId = frame.Header.TerritoryId,
            PhaseId = activeModule?.CurrentPhaseId ?? string.Empty,
            PhaseElapsedSec = activeModule?.StateMachine.GetPhaseElapsedSec(nowSec) ?? 0f,
            Player = playerActor,
            PlayerSlot = playerSlot,
            PrimaryBoss = primaryBoss,
            HasPrimaryBoss = hasPrimaryBoss,
            Party = _partyScratch.AsSpan(0, partyCount),
            Actors = _actorsScratch.AsSpan(0, actorCount),
            Statuses = _statusesScratch.AsSpan(0, statusCount),
            Arena = activeModule?.CurrentBounds ?? SdkArenaBounds.Unbounded(),
            Blackboard = activeModule?.Blackboard ?? _fallbackBlackboard
        };
    }

    private int BuildPartySlice(
        in CombatFrame frame,
        in EncounterActor playerActor,
        in PartyRosterSnapshot roster,
        ulong selfId,
        out int playerSlot)
    {
        var count = 0;
        playerSlot = -1;
        var partySpan = frame.Party.Span;
        var tankSeen = 0;
        var healerSeen = 0;
        var meleeSeen = 0;

        for (var i = 0; i < partySpan.Length && count < MaxPartyMembers; i++)
        {
            ref readonly var member = ref partySpan[i];
            if (member.ObjectId == 0UL)
                continue;

            if (member.ObjectId == selfId)
            {
                playerSlot = count;
                _partyScratch[count] = new EncounterActor
                {
                    EntityId = playerActor.EntityId,
                    DataId = playerActor.DataId,
                    Category = playerActor.Category,
                    PositionYalms = playerActor.PositionYalms,
                    HitboxRadius = playerActor.HitboxRadius,
                    FacingRad = playerActor.FacingRad,
                    IsTargetable = playerActor.IsTargetable,
                    IsHostile = false,
                    IsDead = playerActor.IsDead,
                    InCombat = playerActor.InCombat,
                    CurrentHp = playerActor.CurrentHp,
                    MaxHp = playerActor.MaxHp,
                    TargetId = playerActor.TargetId,
                    IsCasting = playerActor.IsCasting,
                    CastActionId = playerActor.CastActionId,
                    CastRemainingSec = playerActor.CastRemainingSec,
                    CastLocationXZ = playerActor.CastLocationXZ,
                    CastRotationRad = playerActor.CastRotationRad,
                    IsPlayer = true,
                    IsNpcBuddy = false,
                    Role = playerActor.Role,
                    PartyPosition = playerActor.PartyPosition,
                    PartySlot = count
                };
                count++;
                continue;
            }

            var pos = roster.GetPosition(member.ObjectId);
            if (pos == PartyPosition.None)
            {
                var role = member.Role ?? JobRole.None;
                pos = member.ResolvedPartyPosition != PartyPosition.None
                    ? member.ResolvedPartyPosition
                    : InferPartyPosition(role, ref tankSeen, ref healerSeen, ref meleeSeen);
            }
            _partyScratch[count] = EncounterActor.FromPartyMember(in member, count, pos);
            count++;
        }

        if (playerSlot < 0 && selfId != 0UL && count < MaxPartyMembers)
        {
            playerSlot = count;
            _partyScratch[count] = new EncounterActor
            {
                EntityId = playerActor.EntityId,
                DataId = playerActor.DataId,
                Category = playerActor.Category,
                PositionYalms = playerActor.PositionYalms,
                HitboxRadius = playerActor.HitboxRadius,
                FacingRad = playerActor.FacingRad,
                IsTargetable = playerActor.IsTargetable,
                IsHostile = false,
                IsDead = playerActor.IsDead,
                InCombat = playerActor.InCombat,
                CurrentHp = playerActor.CurrentHp,
                MaxHp = playerActor.MaxHp,
                TargetId = playerActor.TargetId,
                IsCasting = playerActor.IsCasting,
                CastActionId = playerActor.CastActionId,
                CastRemainingSec = playerActor.CastRemainingSec,
                CastLocationXZ = playerActor.CastLocationXZ,
                CastRotationRad = playerActor.CastRotationRad,
                IsPlayer = true,
                IsNpcBuddy = false,
                Role = playerActor.Role,
                PartyPosition = playerActor.PartyPosition,
                PartySlot = count
            };
            count++;
        }

        return count;
    }

    private void ResolvePartyMeta(
        ulong entityId,
        int partyCount,
        out int partySlot,
        out PartyPosition partyPosition,
        out bool isNpcBuddy)
    {
        for (var i = 0; i < partyCount; i++)
        {
            if (_partyScratch[i].EntityId == entityId)
            {
                partySlot = _partyScratch[i].PartySlot;
                partyPosition = _partyScratch[i].PartyPosition;
                isNpcBuddy = _partyScratch[i].IsNpcBuddy;
                return;
            }
        }

        partySlot = -1;
        partyPosition = PartyPosition.None;
        isNpcBuddy = false;
    }

    private void DiffAndTrackEntity(in EncounterActor actor, EncounterModule? activeModule, float nowSec)
    {
        var idx = FindTrackedIndex(actor.EntityId);
        if (idx < 0)
        {
            if (_trackedCount < MaxTrackedEntities)
            {
                _tracked[_trackedCount++] = new TrackedSlot
                {
                    EntityId = actor.EntityId,
                    LastSeenGeneration = _generation,
                    Actor = actor
                };
            }

            activeModule?.DispatchActorCreated(in actor, nowSec);
            return;
        }

        ref var slot = ref _tracked[idx];
        var prev = slot.Actor;
        slot.LastSeenGeneration = _generation;
        slot.Actor = actor;

        if (activeModule is null)
            return;

        if (!prev.IsDead && actor.IsDead)
            activeModule.DispatchActorDeath(in actor, nowSec);

        if (!prev.IsTargetable && actor.IsTargetable)
            activeModule.DispatchActorTargetable(in actor, nowSec);
        else if (prev.IsTargetable && !actor.IsTargetable)
            activeModule.DispatchActorUntargetable(in actor, nowSec);

        if (prev.RenderFlags != actor.RenderFlags)
            activeModule.DispatchActorRenderFlagsChanged(in actor, prev.RenderFlags, actor.RenderFlags, nowSec);

        if (prev.ModelState != actor.ModelState)
            activeModule.DispatchActorModelStateChanged(in actor, prev.ModelState, actor.ModelState, nowSec);

        if (prev.EventState != actor.EventState)
            activeModule.DispatchActorEventStateChanged(in actor, prev.EventState, actor.EventState, nowSec);
    }

    private void SweepDestroyedEntities(EncounterModule? activeModule, float nowSec)
    {
        var write = 0;
        for (var i = 0; i < _trackedCount; i++)
        {
            ref readonly var slot = ref _tracked[i];
            if (slot.LastSeenGeneration != _generation)
            {
                activeModule?.DispatchActorDestroyed(in slot.Actor, nowSec);
                continue;
            }

            if (write != i)
                _tracked[write] = slot;
            write++;
        }

        if (write < _trackedCount)
            Array.Clear(_tracked, write, _trackedCount - write);
        _trackedCount = write;
    }

    private void DispatchCombatEvent(
        in CombatEvent ev,
        EncounterModule module,
        in EncounterActor playerActor,
        int actorCount,
        int partyCount,
        int statusCount,
        float nowSec)
    {
        var evSec = ev.ObservedAtMs > 0L ? ev.ObservedAtMs * 0.001f : nowSec;

        switch (ev.Kind)
        {
            case CombatEventKind.CastStarted:
            {
                var caster = ResolveActorOrStub(ev.ActorObjectId, in playerActor, actorCount, partyCount);
                var cast = BuildCastInfo(in caster, in ev, evSec, isFinished: false);
                module.DispatchCastStarted(in caster, in cast, evSec);
                break;
            }

            case CombatEventKind.CastFinished:
            {
                var caster = ResolveActorOrStub(ev.ActorObjectId, in playerActor, actorCount, partyCount);
                var cast = BuildCastInfo(in caster, in ev, evSec, isFinished: true);
                module.DispatchCastFinished(in caster, in cast, evSec);
                break;
            }

            case CombatEventKind.ActionEffect:
            {
                var caster = ResolveActorOrStub(ev.ActorObjectId, in playerActor, actorCount, partyCount);
                var locXZ = ev.EffectPositionYalms is { } ep
                    ? new Vector2(ep.X, ep.Z)
                    : caster.PosXZ;
                var cast = new ActorCastInfo
                {
                    ActionId = ev.ActionId,
                    TargetEntityId = ev.TargetObjectId ?? 0UL,
                    LocationXZ = locXZ,
                    RotationRad = caster.FacingRad,
                    StartSec = evSec,
                    EndSec = evSec,
                    IsInterruptible = false
                };
                module.DispatchEventCast(in caster, in cast, evSec);
                break;
            }

            case CombatEventKind.StatusApplied:
            {
                var targetId = ev.TargetObjectId ?? ev.ActorObjectId;
                var target = ResolveActorOrStub(targetId, in playerActor, actorCount, partyCount);
                var status = BuildStatusEvent(targetId, ev.ActorObjectId, ev.ActionId, ev.AuxiliaryValue, statusCount);
                module.DispatchStatusGain(in target, in status, evSec);
                break;
            }

            case CombatEventKind.StatusRemoved:
            {
                var targetId = ev.TargetObjectId ?? ev.ActorObjectId;
                var target = ResolveActorOrStub(targetId, in playerActor, actorCount, partyCount);
                var status = BuildStatusEvent(targetId, ev.ActorObjectId, ev.ActionId, ev.AuxiliaryValue, statusCount);
                module.DispatchStatusLose(in target, in status, evSec);
                break;
            }

            case CombatEventKind.Headmarker:
            {
                var targetId = ev.TargetObjectId ?? ev.ActorObjectId;
                var actorId = ev.ActorObjectId != 0UL ? ev.ActorObjectId : targetId;
                var actor = ResolveActorOrStub(actorId, in playerActor, actorCount, partyCount);
                module.DispatchEventIcon(in actor, ev.ActionId, targetId, evSec);
                break;
            }

            case CombatEventKind.Tether:
            {
                var source = ResolveActorOrStub(ev.ActorObjectId, in playerActor, actorCount, partyCount);
                var tether = new ActorTetherEvent
                {
                    TargetEntityId = ev.TargetObjectId ?? 0UL,
                    TetherId = ev.ActionId
                };
                module.DispatchTethered(in source, in tether, evSec);
                break;
            }

            case CombatEventKind.TetherBroken:
            {
                var source = ResolveActorOrStub(ev.ActorObjectId, in playerActor, actorCount, partyCount);
                var tether = new ActorTetherEvent
                {
                    TargetEntityId = ev.TargetObjectId ?? 0UL,
                    TetherId = ev.ActionId
                };
                module.DispatchUntethered(in source, in tether, evSec);
                break;
            }

            case CombatEventKind.MapEffect:
            {
                var mapEffect = new MapEffectEvent
                {
                    Index = (byte)(ev.AuxiliaryValue & 0xFFu),
                    State = ev.ActionId,
                    Flags = (ushort)(ev.ActionId & 0xFFFFu),
                    ObservedAtSec = evSec
                };
                module.DispatchMapEffect(in mapEffect);
                break;
            }

            case CombatEventKind.LegacyMapEffect:
            {
                var sequence = (byte)(ev.ActionId & 0xFFu);
                var param = (byte)((ev.ActionId >> 8) & 0xFFu);
                Span<byte> data = stackalloc byte[4];
                data[0] = (byte)(ev.AuxiliaryValue & 0xFFu);
                data[1] = (byte)((ev.AuxiliaryValue >> 8) & 0xFFu);
                data[2] = (byte)((ev.AuxiliaryValue >> 16) & 0xFFu);
                data[3] = (byte)((ev.AuxiliaryValue >> 24) & 0xFFu);
                module.DispatchLegacyMapEffect(sequence, param, data, evSec);
                break;
            }

            case CombatEventKind.DirectorUpdate:
            {
                var dirUpdate = new DirectorUpdateEvent
                {
                    DirectorId = unchecked((uint)ev.ActorObjectId),
                    UpdateId = ev.ActionId,
                    Param1 = ev.AuxiliaryValue,
                    ObservedAtSec = evSec
                };
                module.DispatchDirectorUpdate(in dirUpdate);
                break;
            }

            case CombatEventKind.PlayActionTimeline:
            {
                var actor = ResolveActorOrStub(ev.ActorObjectId, in playerActor, actorCount, partyCount);
                module.DispatchActorPlayActionTimeline(in actor, (ushort)(ev.ActionId & 0xFFFFu), evSec);
                break;
            }

            case CombatEventKind.EventObjectState:
            {
                var actor = ResolveActorOrStub(ev.ActorObjectId, in playerActor, actorCount, partyCount);
                module.DispatchActorEState(in actor, (ushort)(ev.ActionId & 0xFFFFu), evSec);
                break;
            }

            case CombatEventKind.EventObjectAnimation:
            {
                var actor = ResolveActorOrStub(ev.ActorObjectId, in playerActor, actorCount, partyCount);
                var p1 = (ushort)((ev.ActionId >> 16) & 0xFFFFu);
                var p2 = (ushort)(ev.ActionId & 0xFFFFu);
                module.DispatchActorEAnim(in actor, p1, p2, evSec);
                break;
            }

            case CombatEventKind.NpcYell:
            {
                var actor = ResolveActorOrStub(ev.ActorObjectId, in playerActor, actorCount, partyCount);
                module.DispatchActorNpcYell(in actor, (ushort)(ev.ActionId & 0xFFFFu), evSec);
                break;
            }

            case CombatEventKind.EventVfx:
            {
                var targetId = ev.TargetObjectId ?? ev.ActorObjectId;
                var actorId = ev.ActorObjectId != 0UL ? ev.ActorObjectId : targetId;
                var actor = ResolveActorOrStub(actorId, in playerActor, actorCount, partyCount);
                module.DispatchEventVfx(in actor, ev.ActionId, targetId, evSec);
                break;
            }
        }
    }

    private ActorStatusEvent BuildStatusEvent(
        ulong targetId,
        ulong sourceId,
        uint statusId,
        uint auxiliaryValue,
        int statusCount)
    {
        for (var i = 0; i < statusCount; i++)
        {
            ref readonly var s = ref _statusesScratch[i];
            if (s.TargetEntityId == targetId && s.StatusId == statusId)
            {
                return new ActorStatusEvent
                {
                    StatusId = statusId,
                    SourceEntityId = s.SourceEntityId != 0UL ? s.SourceEntityId : sourceId,
                    RemainingSec = s.RemainingSec,
                    Stacks = s.Stacks,
                    ExtraParam = s.ExtraParam,
                    CanDispel = s.CanDispel
                };
            }
        }

        return new ActorStatusEvent
        {
            StatusId = statusId,
            SourceEntityId = sourceId,
            RemainingSec = 0f,
            Stacks = (byte)(auxiliaryValue & 0xFFu),
            ExtraParam = (ushort)(auxiliaryValue & 0xFFFFu),
            CanDispel = false
        };
    }

    private static ActorCastInfo BuildCastInfo(
        in EncounterActor caster,
        in CombatEvent ev,
        float evSec,
        bool isFinished)
    {
        var sameCast = caster.IsCasting && caster.CastActionId == ev.ActionId;
        var locXZ = ev.EffectPositionYalms is { } ep
            ? new Vector2(ep.X, ep.Z)
            : (sameCast ? caster.CastLocationXZ : caster.PosXZ);
        var durationSec = isFinished
            ? 0f
            : (sameCast && caster.CastRemainingSec > 0f
                ? caster.CastRemainingSec
                : (sameCast && caster.CastTotalSec > 0f ? caster.CastTotalSec : 3.0f));

        return new ActorCastInfo
        {
            ActionId = ev.ActionId,
            TargetEntityId = ev.TargetObjectId ?? (sameCast ? caster.CastTargetId : 0UL),
            LocationXZ = locXZ,
            RotationRad = sameCast ? caster.CastRotationRad : caster.FacingRad,
            StartSec = evSec,
            EndSec = evSec + durationSec,
            IsInterruptible = sameCast && caster.IsCastInterruptible
        };
    }

    private EncounterActor ResolveActorOrStub(
        ulong entityId,
        in EncounterActor playerActor,
        int actorCount,
        int partyCount)
    {
        if (entityId == 0UL)
            return default;

        if (playerActor.EntityId == entityId)
            return playerActor;

        for (var i = 0; i < actorCount; i++)
        {
            if (_actorsScratch[i].EntityId == entityId)
                return _actorsScratch[i];
        }

        for (var i = 0; i < partyCount; i++)
        {
            if (_partyScratch[i].EntityId == entityId)
                return _partyScratch[i];
        }

        return new EncounterActor { EntityId = entityId };
    }

    private int FindTrackedIndex(ulong entityId)
    {
        for (var i = 0; i < _trackedCount; i++)
        {
            if (_tracked[i].EntityId == entityId)
                return i;
        }
        return -1;
    }

    private static PartyPosition InferPartyPosition(JobRole role, ref int tankSeen, ref int healerSeen, ref int meleeSeen)
    {
        switch (role)
        {
            case JobRole.Tank:
                return (tankSeen++ == 0) ? PartyPosition.MT : PartyPosition.ST;
            case JobRole.Healer:
                return (healerSeen++ == 0) ? PartyPosition.H1 : PartyPosition.H2;
            case JobRole.MeleeDps:
                return (meleeSeen++ == 0) ? PartyPosition.D1 : PartyPosition.D2;
            case JobRole.RangedDps:
                return PartyPosition.D3;
            case JobRole.MagicDps:
                return PartyPosition.D4;
            default:
                return PartyPosition.None;
        }
    }
}
