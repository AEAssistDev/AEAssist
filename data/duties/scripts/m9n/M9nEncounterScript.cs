using System;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.M9n;

/// <summary>
/// Encounter script for M9N AAC Heavyweight M1 (CFC 1068, Territory 1320).
/// Covers arena changes (narrow rect, circle, and shrinking wall phases),
/// Half Moon left/right cleave sequencing, and Brutal Rain multi-hit stack.
/// </summary>
public sealed class M9nEncounterScript : EcsEncounterModule
{
    public const string Key = "m9n";
    public const uint MapTerritoryId = 1320u;

    private static readonly Vector2 DefaultCenter = new(100f, 100f);

    private const ushort TagNarrowRectOn = 10;
    private const ushort TagNarrowRectOff = 11;
    private const ushort TagCircleOn = 12;
    private const ushort TagCircleOff = 13;
    private const ushort TagShrink15 = 14;
    private const ushort TagShrink10 = 15;
    private const ushort TagShrink5 = 16;

    internal const ushort ModIdNarrowRect = 10;
    internal const short ModPrioNarrowRect = 20;
    internal const ushort ModIdCircle = 20;
    internal const short ModPrioCircle = 30;
    internal const ushort ModIdShrink15 = 30;
    internal const short ModPrioShrink15 = 40;
    internal const ushort ModIdShrink10 = 40;
    internal const short ModPrioShrink10 = 50;
    internal const ushort ModIdShrink5 = 50;
    internal const short ModPrioShrink5 = 60;

    public static readonly ArenaBoundsSpec DefaultArena = ArenaBoundsSpec.Rect(DefaultCenter, 20f, 20f);
    public static readonly ArenaBoundsSpec NarrowRectArena = ArenaBoundsSpec.Rect(DefaultCenter, 10f, 20f);
    public static readonly ArenaBoundsSpec CircleArena = ArenaBoundsSpec.Circle(DefaultCenter, 20f);
    public static readonly ArenaBoundsSpec Shrink15Arena = ArenaBoundsSpec.Rect(new Vector2(100f, 105f), 10f, 15f);
    public static readonly ArenaBoundsSpec Shrink10Arena = ArenaBoundsSpec.Rect(new Vector2(100f, 110f), 10f, 10f);
    public static readonly ArenaBoundsSpec Shrink5Arena = ArenaBoundsSpec.Rect(new Vector2(100f, 115f), 10f, 5f);

    // Observed M9N Action IDs (verified from T1320 combat log)
    private const uint AidSadisticScreech = 45875u;
    private const uint AidGravegrazerHorizontal = 45881u;
    private const uint AidGravegrazerVertical = 45882u;
    private const uint AidCrowdKillCast = 45886u;
    private const uint AidFinaleFataleCast = 45888u;
    private const uint AidFinaleFataleBigCast = 45889u;
    private const uint AidInsatiableThirstCast = 45892u;
    private const uint AidHalfMoon1A = 45906u;
    private const uint AidHalfMoon1B = 45907u;
    private const uint AidHalfMoon2A = 45908u;
    private const uint AidHalfMoon2B = 45909u;
    private const uint AidHalfMoon3A = 45910u;
    private const uint AidHalfMoon3B = 45911u;
    private const uint AidHalfMoon4A = 45912u;
    private const uint AidHalfMoon4B = 45913u;
    private const uint AidHalfMoonPreview1 = 48823u;
    private const uint AidHalfMoonPreview2 = 48824u;
    private const uint AidHalfMoonPreview3 = 48825u;
    private const uint AidHalfMoonPreview4 = 48826u;
    private const uint AidHardcoreCast = 45914u;
    private const uint AidBrutalRainCast = 45917u;
    private const uint AidBrutalRain = 45920u;
    private const uint AidKillerVoice = 45921u;
    private const uint AidSharpToneCast = 45924u;
    private const uint AidSharpTone = 45925u;

    // Headmarker Icon IDs
    private const uint IconShareMulti = 305u;
    private const uint IconLightPartyStack = 656u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public M9nEncounterScript()
        : base(DefaultArena)
    {
        RegisterComponents();
    }

    protected override void BuildBlueprint(DutyEcsBuilder b)
    {
        b.BaseArena(DefaultArena);

        b.MapEffect(0x00, 0x00020001u, TagNarrowRectOn);
        b.MapEffect(0x00, 0x00080004u, TagNarrowRectOff);
        b.MapEffect(0x10, 0x00020001u, TagCircleOn);
        b.MapEffect(0x10, 0x00080004u, TagCircleOff);
        b.MapEffect(0x11, 0x00020001u, TagShrink15);
        b.MapEffect(0x11, 0x00200010u, TagShrink10);
        b.MapEffect(0x11, 0x00800040u, TagShrink5);

        b.On(MechEventKind.MapEffect, TagNarrowRectOn).ClearArenaModifier(ModIdCircle);
        b.On(MechEventKind.MapEffect, TagNarrowRectOn).ClearArenaModifier(ModIdShrink15);
        b.On(MechEventKind.MapEffect, TagNarrowRectOn).ClearArenaModifier(ModIdShrink10);
        b.On(MechEventKind.MapEffect, TagNarrowRectOn).ClearArenaModifier(ModIdShrink5);
        b.On(MechEventKind.MapEffect, TagNarrowRectOn)
            .SetArenaModifier(ModIdNarrowRect, ModPrioNarrowRect, ArenaModifierOp.ReplaceOuter, NarrowRectArena);
        b.On(MechEventKind.MapEffect, TagNarrowRectOff).ClearArenaModifier(ModIdNarrowRect);
        b.On(MechEventKind.MapEffect, TagNarrowRectOff).ClearArenaModifier(ModIdCircle);
        b.On(MechEventKind.MapEffect, TagNarrowRectOff).ClearArenaModifier(ModIdShrink15);
        b.On(MechEventKind.MapEffect, TagNarrowRectOff).ClearArenaModifier(ModIdShrink10);
        b.On(MechEventKind.MapEffect, TagNarrowRectOff).ClearArenaModifier(ModIdShrink5);

        b.On(MechEventKind.MapEffect, TagCircleOn).ClearArenaModifier(ModIdNarrowRect);
        b.On(MechEventKind.MapEffect, TagCircleOn).ClearArenaModifier(ModIdShrink15);
        b.On(MechEventKind.MapEffect, TagCircleOn).ClearArenaModifier(ModIdShrink10);
        b.On(MechEventKind.MapEffect, TagCircleOn).ClearArenaModifier(ModIdShrink5);
        b.On(MechEventKind.MapEffect, TagCircleOn)
            .SetArenaModifier(ModIdCircle, ModPrioCircle, ArenaModifierOp.ReplaceOuter, CircleArena);
        b.On(MechEventKind.MapEffect, TagCircleOff).ClearArenaModifier(ModIdCircle);
        b.On(MechEventKind.MapEffect, TagCircleOff).ClearArenaModifier(ModIdNarrowRect);
        b.On(MechEventKind.MapEffect, TagCircleOff).ClearArenaModifier(ModIdShrink15);
        b.On(MechEventKind.MapEffect, TagCircleOff).ClearArenaModifier(ModIdShrink10);
        b.On(MechEventKind.MapEffect, TagCircleOff).ClearArenaModifier(ModIdShrink5);

        b.On(MechEventKind.MapEffect, TagShrink15).ClearArenaModifier(ModIdShrink10);
        b.On(MechEventKind.MapEffect, TagShrink15).ClearArenaModifier(ModIdShrink5);
        b.On(MechEventKind.MapEffect, TagShrink15)
            .SetArenaModifier(ModIdShrink15, ModPrioShrink15, ArenaModifierOp.ReplaceOuter, Shrink15Arena);
        b.On(MechEventKind.MapEffect, TagShrink10).ClearArenaModifier(ModIdShrink5);
        b.On(MechEventKind.MapEffect, TagShrink10)
            .SetArenaModifier(ModIdShrink10, ModPrioShrink10, ArenaModifierOp.ReplaceOuter, Shrink10Arena);
        b.On(MechEventKind.MapEffect, TagShrink5)
            .SetArenaModifier(ModIdShrink5, ModPrioShrink5, ArenaModifierOp.ReplaceOuter, Shrink5Arena);

        b.CombatHint(CombatHintKind.Raidwide, actionId: AidSadisticScreech, severity: 3, hintCode: "sadistic_screech");
        b.CombatHint(CombatHintKind.Raidwide, actionId: AidCrowdKillCast, severity: 3, hintCode: "crowd_kill");
        b.CombatHint(CombatHintKind.Raidwide, actionId: AidFinaleFataleCast, severity: 4, hintCode: "finale_fatale");
        b.CombatHint(CombatHintKind.Raidwide, actionId: AidFinaleFataleBigCast, severity: 4, hintCode: "finale_fatale_big");
        b.CombatHint(CombatHintKind.Raidwide, actionId: AidInsatiableThirstCast, severity: 4, hintCode: "insatiable_thirst");
        b.CombatHint(CombatHintKind.TankBuster, actionId: AidHardcoreCast, severity: 4, hintCode: "hardcore_tb");
        b.CombatHint(CombatHintKind.Raidwide, actionId: AidBrutalRainCast, severity: 3, hintCode: "brutal_rain");
        b.CombatHint(CombatHintKind.Raidwide, actionId: AidKillerVoice, severity: 3, hintCode: "killer_voice");
    }

    internal void SetArenaModifierSynced(ushort modifierId, short priority, ArenaModifierOp op, in ArenaBoundsSpec bounds, float requiredPlayerYBelow = float.NaN)
    {
        SetArenaModifier(modifierId, priority, op, in bounds, requiredPlayerYBelow);
        TriggerRuleSystem.UpsertArenaModifier(MechWorld, modifierId, priority, op, in bounds, requiredPlayerYBelow);
        MechWorld.FlushDestroyQueue();
        ArenaCompositionSystem.Run(MechWorld, Blueprint);
        CurrentBounds = MechWorld.EffectiveArenaBounds;
    }

    internal void ClearArenaModifierSynced(ushort modifierId)
    {
        ClearArenaModifier(modifierId);
        var idx = MechWorld.ArenaModifiers.FindByModifierId(modifierId);
        if (idx >= 0)
        {
            MechWorld.MarkDestroyBySlot(MechWorld.ArenaModifiers.DenseToSlot[idx]);
            MechWorld.FlushDestroyQueue();
        }
        ArenaCompositionSystem.Run(MechWorld, Blueprint);
        CurrentBounds = MechWorld.EffectiveArenaBounds;
    }

    internal void ClearAllArenaModifiersSynced(ushort keepModifierId = 0)
    {
        if (keepModifierId != ModIdNarrowRect) ClearArenaModifierSynced(ModIdNarrowRect);
        if (keepModifierId != ModIdCircle) ClearArenaModifierSynced(ModIdCircle);
        if (keepModifierId != ModIdShrink15) ClearArenaModifierSynced(ModIdShrink15);
        if (keepModifierId != ModIdShrink10) ClearArenaModifierSynced(ModIdShrink10);
        if (keepModifierId != ModIdShrink5) ClearArenaModifierSynced(ModIdShrink5);
    }

    protected override void OnInitializeComponents()
    {
        base.OnInitializeComponents();
        RegisterComponents();
    }

    private void RegisterComponents()
    {
        var arena = ActivatePersistentComponent(new ArenaChangesComponent(this));
        ActivatePersistentComponent(new HalfMoonComponent(this));
        ActivatePersistentComponent(new BrutalRainComponent(this));
        ActivatePersistentComponent(new GravegrazerComponent(this, arena));
        ActivatePersistentComponent(new SharpToneComponent(this));
    }

    private sealed class ArenaChangesComponent : EncounterComponent
    {
        private readonly M9nEncounterScript _script;
        private bool _showSideWarning;
        private float _warningStartSec;

        public bool NarrowActive { get; private set; }

        public ArenaChangesComponent(M9nEncounterScript module) : base(module)
        {
            _script = module;
        }

        public override void Reset()
        {
            _showSideWarning = false;
            _warningStartSec = 0f;
            NarrowActive = false;
            _script.ClearAllArenaModifiersSynced();
        }

        public override void OnMapEffect(in MapEffectEvent mapEffect)
        {
            switch (mapEffect.Index)
            {
                case 0x00:
                    if (mapEffect.State == 0x00020001u)
                    {
                        _showSideWarning = false;
                        NarrowActive = true;
                        _script.ClearAllArenaModifiersSynced(ModIdNarrowRect);
                        _script.SetArenaModifierSynced(ModIdNarrowRect, ModPrioNarrowRect, ArenaModifierOp.ReplaceOuter, in NarrowRectArena);
                    }
                    else if (mapEffect.State == 0x00080004u)
                    {
                        _showSideWarning = false;
                        NarrowActive = false;
                        _script.ClearAllArenaModifiersSynced();
                    }
                    break;

                case 0x0F:
                    if (mapEffect.State == 0x00020001u)
                    {
                        _showSideWarning = true;
                        _warningStartSec = mapEffect.ObservedAtSec;
                    }
                    else if (mapEffect.State == 0x00080004u)
                    {
                        _showSideWarning = false;
                    }
                    break;

                case 0x10:
                    if (mapEffect.State == 0x00020001u)
                    {
                        _script.ClearAllArenaModifiersSynced(ModIdCircle);
                        _script.SetArenaModifierSynced(ModIdCircle, ModPrioCircle, ArenaModifierOp.ReplaceOuter, in CircleArena);
                    }
                    else if (mapEffect.State == 0x00080004u)
                    {
                        _script.ClearAllArenaModifiersSynced();
                    }
                    break;

                case 0x11:
                    if (mapEffect.State == 0x00020001u)
                    {
                        _script.ClearAllArenaModifiersSynced(ModIdShrink15);
                        _script.SetArenaModifierSynced(ModIdShrink15, ModPrioShrink15, ArenaModifierOp.ReplaceOuter, in Shrink15Arena);
                    }
                    else if (mapEffect.State == 0x00200010u)
                    {
                        _script.ClearAllArenaModifiersSynced(ModIdShrink10);
                        _script.SetArenaModifierSynced(ModIdShrink10, ModPrioShrink10, ArenaModifierOp.ReplaceOuter, in Shrink10Arena);
                    }
                    else if (mapEffect.State == 0x00800040u)
                    {
                        _script.ClearAllArenaModifiersSynced(ModIdShrink5);
                        _script.SetArenaModifierSynced(ModIdShrink5, ModPrioShrink5, ArenaModifierOp.ReplaceOuter, in Shrink5Arena);
                    }
                    else if (mapEffect.State == 0x00080004u)
                    {
                        _script.ClearArenaModifierSynced(ModIdShrink15);
                        _script.ClearArenaModifierSynced(ModIdShrink10);
                        _script.ClearArenaModifierSynced(ModIdShrink5);
                    }
                    break;
            }
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (!_showSideWarning)
                return;

            var start = _warningStartSec > 0f ? _warningStartSec : world.NowSec;
            var end = world.NowSec + 5f;
            var left = HazardSpec.Rect(new Vector2(85f, 100f), 0f, 20f, 5f, start, end, backLengthYalms: 20f, id: 0x0F0001u, dangerWeight: 2f);
            var right = HazardSpec.Rect(new Vector2(115f, 100f), 0f, 20f, 5f, start, end, backLengthYalms: 20f, id: 0x0F0002u, dangerWeight: 2f);
            sink.SubmitHazard(in left);
            sink.SubmitHazard(in right);
        }
    }

    private sealed class HalfMoonComponent : EncounterComponent
    {
        private const float HalfAngle = MathF.PI * 0.5f;
        private const float ConeRadius = 60f;
        private const float LargeConeRadius = 64f;

        private static float GetHalfMoonRadius(uint actionId) => actionId is
            AidHalfMoon2A or AidHalfMoon2B or AidHalfMoon4A or AidHalfMoon4B
            ? LargeConeRadius
            : ConeRadius;

        private struct ConeCast
        {
            public ulong CasterId;
            public uint ActionId;
            public Vector2 OriginXZ;
            public float FacingRad;
            public float StartSec;
            public float EndSec;
        }

        private readonly ConeCast[] _casts = new ConeCast[8];
        private int _count;

        public HalfMoonComponent(EncounterModule module) : base(module) { }

        public override void Reset()
        {
            Array.Clear(_casts, 0, _count);
            _count = 0;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidHalfMoon1A);
            sink.RegisterOwnedActionId(AidHalfMoon1B);
            sink.RegisterOwnedActionId(AidHalfMoon2A);
            sink.RegisterOwnedActionId(AidHalfMoon2B);
            sink.RegisterOwnedActionId(AidHalfMoon3A);
            sink.RegisterOwnedActionId(AidHalfMoon3B);
            sink.RegisterOwnedActionId(AidHalfMoon4A);
            sink.RegisterOwnedActionId(AidHalfMoon4B);
            sink.RegisterOwnedActionId(AidHalfMoonPreview1);
            sink.RegisterOwnedActionId(AidHalfMoonPreview2);
            sink.RegisterOwnedActionId(AidHalfMoonPreview3);
            sink.RegisterOwnedActionId(AidHalfMoonPreview4);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (!IsHalfMoon(cast.ActionId) || _count >= _casts.Length)
                return;

            _casts[_count++] = new ConeCast
            {
                CasterId = caster.EntityId,
                ActionId = cast.ActionId,
                OriginXZ = cast.HasLocation ? cast.LocationXZ : caster.PosXZ,
                FacingRad = cast.RotationRad,
                StartSec = nowSec,
                EndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5f
            };
            SortByEnd();
        }

        public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (!IsHalfMoon(cast.ActionId))
                return;

            for (var i = _count - 1; i >= 0; i--)
            {
                if (_casts[i].CasterId == caster.EntityId && _casts[i].ActionId == cast.ActionId)
                    RemoveAt(i);
            }
        }

        public override void Update(in EncounterWorldView world)
        {
            for (var i = _count - 1; i >= 0; i--)
            {
                if (world.NowSec > _casts[i].EndSec + 0.25f)
                    RemoveAt(i);
            }
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (_count == 0)
                return;

            ref readonly var first = ref _casts[0];
            var firstStart = MathF.Max(world.NowSec, first.EndSec - 0.35f);
            var firstHazard = HazardSpec.Cone(
                first.OriginXZ,
                first.FacingRad,
                GetHalfMoonRadius(first.ActionId),
                HalfAngle,
                firstStart,
                first.EndSec,
                ownerEntityId: first.CasterId,
                id: first.ActionId ^ unchecked((uint)first.CasterId),
                actionId: first.ActionId,
                dangerWeight: 2.5f);
            sink.SubmitHazard(in firstHazard);

            if (_count > 1)
            {
                ref readonly var second = ref _casts[1];
                var secondStart = MathF.Max(world.NowSec, second.EndSec - 0.35f);
                var secondHazard = HazardSpec.Cone(
                    second.OriginXZ,
                    second.FacingRad,
                    GetHalfMoonRadius(second.ActionId),
                    HalfAngle,
                    secondStart,
                    second.EndSec,
                    ownerEntityId: second.CasterId,
                    id: second.ActionId ^ unchecked((uint)second.CasterId),
                    actionId: second.ActionId,
                    dangerWeight: 1.5f);
                sink.SubmitFutureHazard(in secondHazard);
            }
        }

        private static bool IsHalfMoon(uint actionId) => actionId is
            AidHalfMoon1A or AidHalfMoon1B or AidHalfMoon2A or AidHalfMoon2B or
            AidHalfMoon3A or AidHalfMoon3B or AidHalfMoon4A or AidHalfMoon4B;

        private void SortByEnd()
        {
            for (var i = 1; i < _count; i++)
            {
                var key = _casts[i];
                var j = i - 1;
                while (j >= 0 && _casts[j].EndSec > key.EndSec)
                {
                    _casts[j + 1] = _casts[j];
                    j--;
                }
                _casts[j + 1] = key;
            }
        }

        private void RemoveAt(int index)
        {
            var remaining = _count - index - 1;
            if (remaining > 0)
                Array.Copy(_casts, index + 1, _casts, index, remaining);
            _casts[--_count] = default;
        }
    }

    private sealed class BrutalRainComponent : EncounterComponent
    {
        private bool _active;
        private ulong _targetId;
        private float _startSec;
        private float _endSec;
        private int _castCount;

        public BrutalRainComponent(EncounterModule module) : base(module) { }

        public override void Reset()
        {
            _active = false;
            _targetId = 0UL;
            _startSec = 0f;
            _endSec = 0f;
            _castCount = 0;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedHeadmarkerId(IconShareMulti);
            sink.RegisterOwnedActionId(AidBrutalRain);
        }

        public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
        {
            if (iconId != IconShareMulti || targetEntityId == 0UL)
                return;

            _active = true;
            _targetId = targetEntityId;
            _startSec = nowSec;
            _endSec = nowSec + 5.5f;
            _castCount = 0;
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (!_active || cast.ActionId != AidBrutalRain)
                return;

            _castCount++;
            if (_castCount >= 5)
            {
                _active = false;
                _castCount = 0;
            }
            else
            {
                _endSec = nowSec + 1.5f;
            }
        }

        public override void Update(in EncounterWorldView world)
        {
            if (_active && world.NowSec > _endSec + 1.5f)
            {
                _active = false;
                _castCount = 0;
            }
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (!_active || _targetId == 0UL)
                return;
            if (!world.TryFindActor(_targetId, out var target) || target.IsDead)
                return;

            sink.SubmitCombatHint(new CombatHintSpec
            {
                Kind = CombatHintKind.Mitigation,
                SourceEntityId = world.HasPrimaryBoss ? world.PrimaryBoss.EntityId : 0UL,
                TargetEntityId = _targetId,
                ActionOrStatusId = AidBrutalRain,
                TriggerAtSec = _endSec,
                Severity = 3,
                HintCode = "brutal_rain_stack"
            });

            if (_targetId == world.Player.EntityId)
                return;

            sink.SubmitGoal(new GoalHintSpec
            {
                Kind = GoalHintKind.StackOnAlly,
                TargetXZ = target.PosXZ,
                RadiusYalms = 4.8f,
                TargetEntityId = _targetId,
                TargetPartyMask = PartyBitMask.All8,
                Weight = 5f,
                StartSec = _startSec,
                EndSec = _endSec,
                IsMandatory = true
            });
        }
    }

    private sealed class GravegrazerComponent : EncounterComponent
    {
        private const float ForwardLength = 10f;
        private const float BackLength = 2.5f;
        private const float HalfWidth = 2.5f;
        private const float StaleTimeoutSec = 2.5f;

        private struct SawEntry
        {
            public ulong EntityId;
            public uint ActionId;
            public Vector2 LastPosXZ;
            public float LastFacingRad;
            public float LastSeenSec;
        }

        private readonly ArenaChangesComponent _arena;
        private readonly SawEntry[] _saws = new SawEntry[8];
        private int _count;

        public GravegrazerComponent(EncounterModule module, ArenaChangesComponent arena) : base(module)
        {
            _arena = arena;
        }

        public override void Reset()
        {
            Array.Clear(_saws, 0, _count);
            _count = 0;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidGravegrazerHorizontal);
            sink.RegisterOwnedActionId(AidGravegrazerVertical);
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId != AidGravegrazerHorizontal && cast.ActionId != AidGravegrazerVertical)
                return;
            if (caster.EntityId == 0UL)
                return;

            for (var i = 0; i < _count; i++)
            {
                if (_saws[i].EntityId != caster.EntityId)
                    continue;
                _saws[i].ActionId = cast.ActionId;
                _saws[i].LastPosXZ = caster.PosXZ;
                _saws[i].LastFacingRad = caster.FacingRad;
                _saws[i].LastSeenSec = nowSec;
                return;
            }

            if (_count < _saws.Length)
            {
                _saws[_count++] = new SawEntry
                {
                    EntityId = caster.EntityId,
                    ActionId = cast.ActionId,
                    LastPosXZ = caster.PosXZ,
                    LastFacingRad = caster.FacingRad,
                    LastSeenSec = nowSec
                };
            }
        }

        public override void Update(in EncounterWorldView world)
        {
            if (!_arena.NarrowActive && _count > 0)
            {
                Reset();
                return;
            }

            for (var i = _count - 1; i >= 0; i--)
            {
                if (world.NowSec - _saws[i].LastSeenSec > StaleTimeoutSec)
                    RemoveAt(i);
            }
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (!_arena.NarrowActive || _count == 0)
                return;

            var end = world.NowSec + 1f;
            for (var i = 0; i < _count; i++)
            {
                ref readonly var saw = ref _saws[i];
                var pos = saw.LastPosXZ;
                var facing = saw.LastFacingRad;
                if (world.TryFindActor(saw.EntityId, out var actor) && !actor.IsDead)
                {
                    pos = actor.PosXZ;
                    facing = actor.FacingRad;
                }

                var id = saw.ActionId ^ unchecked((uint)saw.EntityId);
                var hazard = HazardSpec.Rect(
                    pos,
                    facing,
                    ForwardLength,
                    HalfWidth,
                    world.NowSec,
                    end,
                    backLengthYalms: BackLength,
                    ownerEntityId: saw.EntityId,
                    id: id,
                    actionId: saw.ActionId,
                    dangerWeight: 2f);
                sink.SubmitHazard(in hazard);
            }
        }

        private void RemoveAt(int index)
        {
            var remaining = _count - index - 1;
            if (remaining > 0)
                Array.Copy(_saws, index + 1, _saws, index, remaining);
            _saws[--_count] = default;
        }
    }

    private sealed class SharpToneComponent : EncounterComponent
    {
        private const float CountRadiusSq = 8f * 8f;
        private const int RebalanceDiffThreshold = 2;

        private struct StackEntry
        {
            public ulong TargetId;
            public float StartSec;
            public float EndSec;
        }

        private readonly StackEntry[] _stacks = new StackEntry[4];
        private readonly Vector2[] _positions = new Vector2[4];
        private readonly int[] _allyCounts = new int[4];
        private readonly bool[] _alive = new bool[4];
        private int _count;
        private ulong _chosenTargetId;

        public SharpToneComponent(EncounterModule module) : base(module) { }

        public override void Reset()
        {
            Array.Clear(_stacks, 0, _count);
            _count = 0;
            _chosenTargetId = 0UL;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedHeadmarkerId(IconLightPartyStack);
            sink.RegisterOwnedActionId(AidSharpToneCast);
            sink.RegisterOwnedActionId(AidSharpTone);
        }

        public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
        {
            if (iconId != IconLightPartyStack || targetEntityId == 0UL)
                return;
            Upsert(targetEntityId, nowSec, nowSec + 7f);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId != AidSharpTone)
                return;
            var targetId = cast.TargetEntityId != 0UL ? cast.TargetEntityId : caster.CastTargetId;
            if (targetId == 0UL)
                return;
            var end = cast.EndSec > nowSec ? cast.EndSec : nowSec + 6.7f;
            Upsert(targetId, nowSec, end);
        }

        public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId != AidSharpTone)
                return;
            var targetId = cast.TargetEntityId != 0UL ? cast.TargetEntityId : caster.CastTargetId;
            if (targetId != 0UL)
            {
                for (var i = _count - 1; i >= 0; i--)
                {
                    if (_stacks[i].TargetId == targetId)
                        RemoveAt(i);
                }
                if (_chosenTargetId == targetId)
                    _chosenTargetId = 0UL;
            }
            else
            {
                Reset();
            }
        }

        public override void Update(in EncounterWorldView world)
        {
            for (var i = _count - 1; i >= 0; i--)
            {
                if (world.NowSec > _stacks[i].EndSec + 0.5f)
                {
                    if (_chosenTargetId == _stacks[i].TargetId)
                        _chosenTargetId = 0UL;
                    RemoveAt(i);
                }
            }
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (_count == 0)
                return;

            var selfId = world.Player.EntityId;
            var selfPos = world.Player.PosXZ;
            var aliveCount = 0;

            for (var i = 0; i < _count; i++)
            {
                var targetId = _stacks[i].TargetId;
                if (targetId == selfId)
                {
                    _chosenTargetId = 0UL;
                    return;
                }

                _allyCounts[i] = 0;
                if (world.TryFindActor(targetId, out var target) && !target.IsDead)
                {
                    _alive[i] = true;
                    _positions[i] = target.PosXZ;
                    aliveCount++;
                }
                else
                {
                    _alive[i] = false;
                }
            }

            if (aliveCount == 0)
                return;

            for (var p = 0; p < world.Party.Length; p++)
            {
                ref readonly var member = ref world.Party[p];
                if (member.IsDead || member.EntityId == selfId)
                    continue;

                var closestIdx = -1;
                var closestDistSq = CountRadiusSq;
                for (var i = 0; i < _count; i++)
                {
                    if (!_alive[i])
                        continue;
                    var distSq = Vector2.DistanceSquared(member.PosXZ, _positions[i]);
                    if (distSq <= closestDistSq)
                    {
                        closestDistSq = distSq;
                        closestIdx = i;
                    }
                }

                if (closestIdx >= 0)
                    _allyCounts[closestIdx]++;
            }

            var bestIdx = -1;
            var bestCount = int.MaxValue;
            var bestDistSq = float.PositiveInfinity;
            var chosenIdx = -1;

            for (var i = 0; i < _count; i++)
            {
                if (!_alive[i])
                    continue;
                if (_stacks[i].TargetId == _chosenTargetId)
                    chosenIdx = i;

                var distSq = Vector2.DistanceSquared(selfPos, _positions[i]);
                if (_allyCounts[i] < bestCount || (_allyCounts[i] == bestCount && distSq < bestDistSq))
                {
                    bestCount = _allyCounts[i];
                    bestDistSq = distSq;
                    bestIdx = i;
                }
            }

            if (chosenIdx >= 0 && _allyCounts[chosenIdx] - bestCount < RebalanceDiffThreshold)
                bestIdx = chosenIdx;

            if (bestIdx < 0)
                return;

            ref readonly var s = ref _stacks[bestIdx];
            _chosenTargetId = s.TargetId;
            sink.SubmitGoal(new GoalHintSpec
            {
                Kind = GoalHintKind.StackOnAlly,
                TargetXZ = _positions[bestIdx],
                RadiusYalms = 4.5f,
                TargetEntityId = s.TargetId,
                TargetPartyMask = PartyBitMask.FromSlot(world.PlayerSlot),
                Weight = 5f,
                StartSec = s.StartSec,
                EndSec = s.EndSec,
                IsMandatory = true
            });
        }

        private void Upsert(ulong targetId, float startSec, float endSec)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_stacks[i].TargetId == targetId)
                {
                    _stacks[i].EndSec = endSec;
                    return;
                }
            }
            if (_count < _stacks.Length)
            {
                _stacks[_count++] = new StackEntry
                {
                    TargetId = targetId,
                    StartSec = startSec,
                    EndSec = endSec
                };
            }
        }

        private void RemoveAt(int index)
        {
            var remaining = _count - index - 1;
            if (remaining > 0)
                Array.Copy(_stacks, index + 1, _stacks, index, remaining);
            _stacks[--_count] = default;
        }
    }
}
