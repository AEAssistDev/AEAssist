using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DW1d41043;

/// <summary>
/// Generated from BossModReborn CFC 15 for duty 'd_w1d4_1043' (Territory 1043).
/// </summary>
public sealed class DW1d41043EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_w1d4_1043";
    public const uint MapTerritoryId = 1043u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DW1d41043EncounterScript()
    {
        RegisterBoss(new D131BlackEftModule(), [0x38CAu]);
        RegisterBoss(new D132MagitekVanguardF1Module(), [0x38CDu]);
        RegisterBoss(new D133LiviaModule(), [0x38CEu]);
    }

    private sealed class D131BlackEftModule : EncounterModule
    {
        public D131BlackEftModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D13CastrumMeridianum/D131BlackEft.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28775u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28773u, HazardShape.Rect, 50f, 2f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29268u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D132MagitekVanguardF1Module : EncounterModule
    {
        public D132MagitekVanguardF1Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D13CastrumMeridianum/D132MagitekVanguardF1.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29146u, HazardShape.Cone, 11f, 1.047f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28784u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28782u, HazardShape.Donut, 30f, 12f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28781u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28779u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28785u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D133LiviaModule : EncounterModule
    {
        private static readonly ArenaCutout[] DoorCutouts =
        [
            ArenaCutout.Rect(new Vector2(-78.187f, -36.886f), 20f, 1.25f, -79f * (MathF.PI / 180f)),
        ];

        public D133LiviaModule()
            : base(ArenaBoundsSpec.CustomMultiDiff(new Vector2(-98f, -33f), 19.426f, 0f, DoorCutouts))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D13CastrumMeridianum/D133Livia.cs
            ActivatePersistentComponent(new ArtificialPlasmaBoostRestComponent(this));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28793u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28787u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false, gateWhileCastingActionIds: [29163u]));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29163u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28794u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29356u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false, gateWhileCastingActionIds: [28790u]));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28790u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29164u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28797u, HazardShape.Cross, 20f, 2f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28033u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29352u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28798u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }

        private sealed class ArtificialPlasmaBoostRestComponent(EncounterModule module) : EncounterComponent(module)
        {
            private const uint FirstActionId = 29352u;
            private const uint RestActionId = 29353u;

            private int _remaining;
            private float _nextAtSec;
            private ulong _sourceEntityId;

            public override void Reset()
            {
                _remaining = 0;
                _nextAtSec = 0f;
                _sourceEntityId = 0UL;
            }

            public override void RegisterOwnedIds(IMechanicSink sink)
            {
                sink.RegisterOwnedActionId(RestActionId);
            }

            public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
            {
                if (cast.ActionId == FirstActionId)
                {
                    _remaining = 3;
                    _sourceEntityId = caster.EntityId;
                    _nextAtSec = nowSec + 1.85f;
                }
                else if (cast.ActionId == RestActionId && _remaining > 0)
                {
                    _remaining--;
                    _nextAtSec = _remaining > 0 ? nowSec + 1.8f : 0f;
                    if (_remaining <= 0)
                        _sourceEntityId = 0UL;
                }
            }

            public override void Update(in EncounterWorldView world)
            {
                if (_remaining > 0 && world.NowSec > _nextAtSec + 3f)
                    Reset();
            }

            public override void Emit(in EncounterWorldView world, IMechanicSink sink)
            {
                if (_remaining <= 0 || _nextAtSec <= 0f)
                    return;

                sink.SubmitCombatHint(new CombatHintSpec
                {
                    Kind = CombatHintKind.Raidwide,
                    SourceEntityId = _sourceEntityId,
                    TargetPartyMask = PartyBitMask.All8,
                    ActionOrStatusId = RestActionId,
                    TriggerAtSec = _nextAtSec,
                    Severity = 3,
                    HintCode = "artificial_plasma_boost_rest"
                });
            }
        }
    }
}
