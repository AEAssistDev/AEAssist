using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.T09whorleaterh;

/// <summary>
/// Encounter script for The Whorleater (Hard, t09whorleaterh, Territory 281 / CFC 72).
/// Verified against local Lumina Action tables (1854-1879), bg.lgb/planmap.lgb (o1fa_a1_stge1.pcb
/// at origin), and live combat-log-v1 captures. Strictly isolated from Whorleater Extreme/duplicate
/// IDs (2083-2203).
/// </summary>
public sealed class T09whorleaterhEncounterScript : EcsEncounterModule
{
    public const string Key = "t09whorleaterh";
    public const uint MapTerritoryId = 281u;

    private const uint OidBoss = 0xA67u;            // 2663 Leviathan (head)
    private const uint OidWavetooth = 2691u;        // Wavetooth Sahagin
    private const uint OidWavespine = 2692u;        // Wavespine Sahagin
    private const uint OidGyreSpume = 2693u;        // Gyre Spume
    private const uint OidTail = 2694u;             // Leviathan's Tail

    private const uint AidDrawIn = 1854u;           // Instant single-target (CT=1, R=40)
    private const uint AidScaleDarts = 1857u;       // Instant ranged (CT=1, R=50)
    private const uint AidWaterspoutShell = 1858u;  // Instant trigger (CT=1, R=50)
    private const uint AidBodySlam = 1860u;         // Instant slam line / deck tilt trigger (CT=4, ER=30, XA=10)
    private const uint AidSpinningDiveA = 1861u;    // Dive line (CT=4, ER=46, XA=16)
    private const uint AidAquaOrb = 1864u;          // Waterspout cast (2.5s, CT=2, ER=5, Omen=1, TA=true)
    private const uint AidDreadstorm = 1865u;       // Dreadstorm cast (3.0s, CT=2, ER=6, Omen=1, TA=true)
    private const uint AidDreadWash = 1866u;        // Sahagin raidwide cast (3.5s, CT=5, ER=40, Omen=0)
    private const uint AidTidalRoarShell = 1867u;   // Tidal Roar trigger (CT=1)
    private const uint AidTidalRoarHit = 1868u;     // Tidal Roar raidwide (CT=5, ER=60)
    private const uint AidSpinningDiveB = 1869u;    // Dive line (CT=4, ER=46, XA=16)
    private const uint AidDrainAether = 1870u;      // Gyre Spume drain (CT=1, R=50)
    private const uint AidSplash = 1871u;           // Gyre Spume death raidwide (CT=5, ER=50)
    private const uint AidTidalWave = 1872u;        // Ultimate raidwide (CT=5, ER=60)
    private const uint AidGrandFall = 1873u;        // Grand Fall circle (3.0s, CT=2, ER=8, Omen=44, TA=true)
    private const uint AidDarkness = 1875u;         // Wavetooth Sahagin cone (1.0s, CT=3, ER=6)
    private const uint AidDreadTideShell = 1876u;   // Dread Tide trigger (CT=1, R=50)
    private const uint AidDreadTideA = 1877u;       // Dread Tide splash (CT=2, ER=2, TA=true)
    private const uint AidDreadTideB = 1878u;       // Dread Tide splash (CT=2, ER=3, TA=true)
    private const uint AidDreadTideC = 1879u;       // Dread Tide splash (CT=2, ER=4, TA=true)
    private const uint AidBodySlamSlideResolve = 1938u; // Deck tilt slide resolve event

    private const ushort TimelineTidalWaveWarning = 2727; // Confirmed ~7.25s lead before 1872 Tidal Wave

    private const uint EobjAquaOrbPuddle = 2003504u;
    private const uint EobjDreadstormPuddle = 2003505u;

    private static readonly CombatHintRule[] HintRules =
    [
        new CombatHintRule
        {
            Kind = CombatHintKind.Raidwide,
            ActionId = AidDreadWash,
            StatusId = 0u,
            Severity = 3,
            HintCode = "raidwide_dreadwash"
        }
    ];

    // Only register verified trigger shells / non-hazard auxiliary IDs; instant uncasted hits
    // (1855/1856/1859/1862/1863) are omitted so they do not misclassify as script_owned_not_active,
    // and raidwides (1868/1871/1872) are emitted as CombatHintKind.Raidwide hints.
    private static readonly uint[] VerifiedAuxiliaryActionIds =
    [
        AidDrawIn,
        AidScaleDarts,
        AidWaterspoutShell,
        AidTidalRoarShell,
        AidDrainAether,
        AidDreadTideShell,
        AidDreadTideA,
        AidDreadTideB,
        AidDreadTideC
    ];

    // Confirmed real origin-centered barge deck: bg.lgb o1fa_a1_stge1.pcb at (0,0,0), 29y x 39y deck.
    private static ArenaBoundsSpec CreateArenaBounds() =>
        ArenaBoundsSpec.Rect(new Vector2(0f, 0f), 14.5f, 19.5f, 0f);

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public T09whorleaterhEncounterScript()
        : base(CreateArenaBounds())
    {
        RegisterComponents();
    }

    protected override void BuildBlueprint(DutyEcsBuilder b)
    {
        b.BaseArena(CreateArenaBounds());
        b.Oid(OidBoss, 10, isBoss: true);
        b.Oid(OidTail, 11, isBoss: true);
        b.Oid(OidWavespine, 12, isBoss: false);
        b.Oid(OidWavetooth, 13, isBoss: false);
        b.Oid(OidGyreSpume, 14, isBoss: false);
    }

    protected override void OnInitializeComponents()
    {
        base.OnInitializeComponents();
        RegisterComponents();
    }

    private void RegisterComponents()
    {
        // Grand Fall (Lumina cast=3.0s, ER=8, Omen=44, TA=true) - fixes default 4.0s inflation.
        ActivatePersistentComponent(new SimpleAoeComponent(
            this, AidGrandFall, HazardShape.Circle, 8f, originSource: AoeOriginSource.CastLocation, defaultDurationSec: 3.0f));

        // Darkness (Lumina cast=1.0s, CT=3, ER=6) cone from Wavetooth Sahagin.
        ActivatePersistentComponent(new SimpleAoeComponent(
            this, AidDarkness, HazardShape.Cone, 6f, MathF.PI / 3f, originSource: AoeOriginSource.SourceActor, defaultDurationSec: 1.0f));

        // Spinning Dive line charges (Lumina CT=4, ER=46, XA=16 => half-width 8f).
        ActivatePersistentComponent(new SimpleAoeComponent(
            this, AidSpinningDiveA, HazardShape.Rect, 46f, 8f, originSource: AoeOriginSource.SourceActor, defaultDurationSec: 2.5f));
        ActivatePersistentComponent(new SimpleAoeComponent(
            this, AidSpinningDiveB, HazardShape.Rect, 46f, 8f, originSource: AoeOriginSource.SourceActor, defaultDurationSec: 2.5f));

        // Incoming cast telegraphs paired with VoidzoneComponent (dropActionId suppresses AutoHazardSensor,
        // so explicit SimpleAoeComponent restores both pre-impact telegraphs and fixes 1865 radius 5->6f).
        ActivatePersistentComponent(new SimpleAoeComponent(
            this, AidAquaOrb, HazardShape.Circle, 5f, originSource: AoeOriginSource.CastLocation, defaultDurationSec: 2.5f));
        ActivatePersistentComponent(new VoidzoneComponent(
            this, 5f, entityDataId: EobjAquaOrbPuddle, dropActionId: AidAquaOrb));

        ActivatePersistentComponent(new SimpleAoeComponent(
            this, AidDreadstorm, HazardShape.Circle, 6f, originSource: AoeOriginSource.CastLocation, defaultDurationSec: 3.0f));
        ActivatePersistentComponent(new VoidzoneComponent(
            this, 6f, entityDataId: EobjDreadstormPuddle, dropActionId: AidDreadstorm));

        // Body Slam deck tilt slide knockback (north emergence pushes -Z / PI, south pushes +Z / 0).
        ActivatePersistentComponent(new BodySlamTiltComponent(this));

        // Dread Wash (1866u, 3.5s, CT=5, ER=40, Omen=0) raidwide hint.
        ActivatePersistentComponent(new CombatHintsComponent(this, HintRules));

        // Tidal Wave (1872), Tidal Roar (1868), and Splash (1871) raidwide hints.
        ActivatePersistentComponent(new TidalWaveAndRaidwideComponent(this));

        // Register verified trigger shells / non-hazard T09W actions so AutoHazardSensor does not misfire.
        ActivatePersistentComponent(new WhorleaterOwnershipComponent(this, VerifiedAuxiliaryActionIds));
    }

    /// <summary>Models Body Slam (1860) barge tilt as a directional wall-stopping knockback.</summary>
    private sealed class BodySlamTiltComponent : EncounterComponent
    {
        private bool _active;
        private float _startSec;
        private float _endSec;
        private float _expireSec;
        private float _dirRad;

        public BodySlamTiltComponent(EncounterModule module)
            : base(module)
        {
        }

        public override void Reset()
        {
            _active = false;
            _startSec = 0f;
            _endSec = 0f;
            _expireSec = 0f;
            _dirRad = 0f;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidBodySlam);
            sink.RegisterOwnedActionId(AidBodySlamSlideResolve);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId != AidBodySlam)
                return;
            Activate(caster.PosXZ, nowSec);
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == AidBodySlam)
            {
                Activate(caster.PosXZ, nowSec);
                return;
            }

            if (_active && cast.ActionId == AidBodySlamSlideResolve)
            {
                var capped = nowSec + 0.15f;
                if (capped < _expireSec)
                    _expireSec = capped;
            }
        }

        public override void Update(in EncounterWorldView world)
        {
            if (_active && world.NowSec > _expireSec)
                _active = false;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (!_active || world.NowSec > _expireSec)
                return;

            sink.SubmitKinematicsOverride(new KinematicsSpec
            {
                Kind = KinematicsKind.Knockback,
                ActionId = AidBodySlam,
                OriginXZ = Vector2.Zero,
                DirectionRad = _dirRad,
                DistanceYalms = 18f,
                StartSec = _startSec,
                EndSec = _endSec,
                IsRadial = false,
                ImmuneCanNegate = true,
                StopAtWall = true,
                TargetPartyMask = PartyBitMask.All8
            });
        }

        private void Activate(Vector2 casterPosXZ, float nowSec)
        {
            _active = true;
            _dirRad = casterPosXZ.Y < 0f ? MathF.PI : 0f;
            _startSec = nowSec;
            _endSec = nowSec + 2.15f;
            _expireSec = nowSec + 3.4f;
        }
    }

    /// <summary>Emits Raidwide hints for Tidal Wave (PAT 2727 / 1872), Tidal Roar (1867 -> 1868), and Splash (1871).</summary>
    private sealed class TidalWaveAndRaidwideComponent : EncounterComponent
    {
        private bool _tidalWaveActive;
        private float _tidalWaveTriggerSec;
        private float _tidalWaveExpireSec;
        private ulong _tidalWaveSourceId;

        private bool _tidalRoarActive;
        private float _tidalRoarTriggerSec;
        private float _tidalRoarExpireSec;
        private ulong _tidalRoarSourceId;

        private bool _splashActive;
        private float _splashTriggerSec;
        private float _splashExpireSec;
        private ulong _splashSourceId;

        public TidalWaveAndRaidwideComponent(EncounterModule module)
            : base(module)
        {
        }

        public override void Reset()
        {
            _tidalWaveActive = false;
            _tidalWaveTriggerSec = 0f;
            _tidalWaveExpireSec = 0f;
            _tidalWaveSourceId = 0UL;

            _tidalRoarActive = false;
            _tidalRoarTriggerSec = 0f;
            _tidalRoarExpireSec = 0f;
            _tidalRoarSourceId = 0UL;

            _splashActive = false;
            _splashTriggerSec = 0f;
            _splashExpireSec = 0f;
            _splashSourceId = 0UL;
        }

        public override void OnActorPlayActionTimeline(in EncounterActor actor, ushort timelineId, float nowSec)
        {
            if (timelineId != TimelineTidalWaveWarning || actor.DataId != OidBoss)
                return;

            _tidalWaveActive = true;
            _tidalWaveSourceId = actor.EntityId;
            _tidalWaveTriggerSec = nowSec + 7.25f;
            _tidalWaveExpireSec = nowSec + 8.5f;
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            switch (cast.ActionId)
            {
                case AidTidalWave:
                    if (_tidalWaveActive)
                    {
                        var capped = nowSec + 0.5f;
                        if (capped < _tidalWaveExpireSec)
                            _tidalWaveExpireSec = capped;
                    }
                    else
                    {
                        _tidalWaveActive = true;
                        _tidalWaveSourceId = caster.EntityId;
                        _tidalWaveTriggerSec = nowSec;
                        _tidalWaveExpireSec = nowSec + 0.5f;
                    }
                    break;

                case AidTidalRoarShell:
                    _tidalRoarActive = true;
                    _tidalRoarSourceId = caster.EntityId;
                    _tidalRoarTriggerSec = nowSec + 0.5f;
                    _tidalRoarExpireSec = nowSec + 1.5f;
                    break;

                case AidSplash:
                    _splashActive = true;
                    _splashSourceId = caster.EntityId;
                    _splashTriggerSec = nowSec;
                    _splashExpireSec = nowSec + 1.5f;
                    break;
            }
        }

        public override void Update(in EncounterWorldView world)
        {
            if (_tidalWaveActive && world.NowSec > _tidalWaveExpireSec)
                _tidalWaveActive = false;
            if (_tidalRoarActive && world.NowSec > _tidalRoarExpireSec)
                _tidalRoarActive = false;
            if (_splashActive && world.NowSec > _splashExpireSec)
                _splashActive = false;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (_tidalWaveActive && world.NowSec <= _tidalWaveExpireSec)
            {
                sink.SubmitCombatHint(new CombatHintSpec
                {
                    Kind = CombatHintKind.Raidwide,
                    SourceEntityId = _tidalWaveSourceId,
                    ActionOrStatusId = AidTidalWave,
                    TriggerAtSec = _tidalWaveTriggerSec,
                    Severity = 5,
                    HintCode = "raidwide_tidal_wave"
                });
            }

            if (_tidalRoarActive && world.NowSec <= _tidalRoarExpireSec)
            {
                sink.SubmitCombatHint(new CombatHintSpec
                {
                    Kind = CombatHintKind.Raidwide,
                    SourceEntityId = _tidalRoarSourceId,
                    ActionOrStatusId = AidTidalRoarHit,
                    TriggerAtSec = _tidalRoarTriggerSec,
                    Severity = 3,
                    HintCode = "raidwide_tidal_roar"
                });
            }

            if (_splashActive && world.NowSec <= _splashExpireSec)
            {
                sink.SubmitCombatHint(new CombatHintSpec
                {
                    Kind = CombatHintKind.Raidwide,
                    SourceEntityId = _splashSourceId,
                    ActionOrStatusId = AidSplash,
                    TriggerAtSec = _splashTriggerSec,
                    Severity = 2,
                    HintCode = "raidwide_splash"
                });
            }
        }
    }

    /// <summary>Registers verified T09W trigger shells and non-hazard action IDs in the sink ownership bucket.</summary>
    private sealed class WhorleaterOwnershipComponent : EncounterComponent
    {
        private readonly uint[] _actionIds;

        public WhorleaterOwnershipComponent(EncounterModule module, uint[] actionIds)
            : base(module)
        {
            _actionIds = actionIds;
        }

        public override void Reset()
        {
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            for (var i = 0; i < _actionIds.Length; i++)
                sink.RegisterOwnedActionId(_actionIds[i]);
        }
    }
}
