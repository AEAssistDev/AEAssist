using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DG3d11145;

/// <summary>
/// Generated from BossModReborn CFC 242 for duty 'd_g3d1_1145' (Territory 1145).
/// </summary>
public sealed class DG3d11145EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_g3d1_1145";
    public const uint MapTerritoryId = 1145u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DG3d11145EncounterScript()
    {
        RegisterBoss(new D051MagnaRoaderModule(), [0x1AA9u]);
        RegisterBoss(new D053InfernoModule(), [0x1AAEu]);
        RegisterBoss(new D052SubjectNumberXXIVModule(), [0x3F3Bu]);
    }

    private sealed class D051MagnaRoaderModule : EncounterModule
    {
        public D051MagnaRoaderModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-212.99f, 186.99f), 19.55f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D05CastrumAbania/D051MagnaRoader.cs
            // TODO(BMR-CUSTOM): D051MagnaRoader: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D051MagnaRoader: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): MagitekPulsePlayer: custom AddAIHints()
            // TODO(BMR-CUSTOM): MagitekPulsePlayer: InteractWithTarget
            // TODO(BMR-CUSTOM): WildSpeedHaywire: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8336u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7957u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7958u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D053InfernoModule : EncounterModule
    {
        public D053InfernoModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(282.5f, -27.25f), 19.51f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D05CastrumAbania/D053Inferno.cs
            // TODO(BMR-CUSTOM): D053Inferno: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D053Inferno: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): RahuCometKB2: untranslated component 'RahuCometKB'
            // TODO(BMR-CUSTOM): RahuCometKB1: untranslated component 'RahuCometKB'
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 74u, 10f, durationSec: 4.1f, clearActionId: 7978u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7975u, HazardShape.Cone, 20.5f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7977u, HazardShape.Rect, 44.5f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8334u, HazardShape.Rect, 44.5f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8335u, HazardShape.Rect, 44.5f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7979u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8328u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8329u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TetherComponent(this, 1u, TetherMechanicKind.StretchTether, distanceYalms: 10f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7976u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 7974u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 8331u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 8332u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D052SubjectNumberXXIVModule : EncounterModule
    {
        public D052SubjectNumberXXIVModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(10.5f, 186.5f), 19.55f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D05CastrumAbania/D052SubjectNumberXXIV.cs
            // TODO(BMR-CUSTOM): D052SubjectNumberXXIV: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): SparkingCurrent: untranslated component 'GenericBaitAway'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 33461u, 5f));
            ActivatePersistentComponent(new StackWithCastComponent(this, 33462u, 5f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33463u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33460u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TowerComponent(this, 33464u, defaultRadiusYalms: 5f, defaultMinSoakers: 1, defaultMaxSoakers: 1));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33450u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33452u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33451u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33453u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33448u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33449u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
