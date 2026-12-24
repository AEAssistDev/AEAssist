using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D01towerOfZot;

/// <summary>
/// Generated from BossModReborn CFC 783 for duty 'd01tower_of_zot' (Territory 952).
/// </summary>
public sealed class D01towerOfZotEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d01tower_of_zot";
    public const uint MapTerritoryId = 952u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D01towerOfZotEncounterScript()
    {
        RegisterBoss(new D011MinduruvaModule(), [0x33EEu]);
        RegisterBoss(new D012SanduruvaModule(), [0x33EFu]);
        RegisterBoss(new D013MagusSistersModule(), [0x33F1u]);
    }

    private sealed class D011MinduruvaModule : EncounterModule
    {
        public D011MinduruvaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D01TowerOfZot/D011Minduruva.cs
            // TODO(BMR-CUSTOM): Dhrupad: custom 'BossComponent' subclass
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25238u, HazardShape.Cone, 40.5f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25240u, HazardShape.Cone, 40.5f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25237u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25239u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 18u, Severity = 4, HintCode = "cleanse" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25248u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D012SanduruvaModule : EncounterModule
    {
        public D012SanduruvaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D01TowerOfZot/D012Sanduruva.cs
            // TODO(BMR-CUSTOM): D012Sanduruva: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): SphereShatter: custom Update()
            // TODO(BMR-CUSTOM): ManusyaStop: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): ManusyaConfuse: untranslated component 'CastHint'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25256u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25251u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25257u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D013MagusSistersModule : EncounterModule
    {
        public D013MagusSistersModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D01TowerOfZot/D013MagusSisters.cs
            // TODO(BMR-CUSTOM): D013MagusSisters: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Dhrupad: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): SphereShatter: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25268u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25267u, HazardShape.Rect, 44f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25266u, HazardShape.Cone, 40.5f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 25272u, 5f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25271u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25270u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25269u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 25265u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25264u, HazardShape.Rect, 44f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25263u, HazardShape.Donut, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25275u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25278u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25286u, HazardShape.Cone, 40.5f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25273u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 18u, Severity = 4, HintCode = "cleanse" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25290u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25280u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
