using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D05aitiascope;

/// <summary>
/// Generated from BossModReborn CFC 786 for duty 'd05aitiascope' (Territory 978).
/// </summary>
public sealed class D05aitiascopeEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d05aitiascope";
    public const uint MapTerritoryId = 978u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D05aitiascopeEncounterScript()
    {
        RegisterBoss(new D051LiviaModule(), [0x3469u]);
        RegisterBoss(new D052RhitahtynModule(), [0x346Bu]);
        RegisterBoss(new D053AmonModule(), [0x346Eu]);
    }

    private sealed class D051LiviaModule : EncounterModule
    {
        public D051LiviaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D05Aitiascope/D051Livia.cs
            // TODO(BMR-CUSTOM): AglaeaShot: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 9f, 1.047f, actionId: 25673u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25676u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 25677u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25674u, HazardShape.Cone, 40f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25668u, HazardShape.Cone, 20f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25672u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D052RhitahtynModule : EncounterModule
    {
        public D052RhitahtynModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(11f, 144f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D05Aitiascope/D052Rhitahtyn.cs
            // TODO(BMR-CUSTOM): D052Rhitahtyn: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Shrapnel: custom Update()
            // TODO(BMR-CUSTOM): ArenaChanges: custom OnMapEffect()
            // TODO(BMR-CUSTOM): ArenaChanges: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25687u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25679u, HazardShape.Rect, 14f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25680u, HazardShape.Rect, 40f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25685u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25686u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D053AmonModule : EncounterModule
    {
        public D053AmonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D05Aitiascope/D053Amon.cs
            // TODO(BMR-CUSTOM): D053Amon: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): CurtainCallArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25691u, HazardShape.Cone, 20f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25692u, HazardShape.Cone, 20f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25690u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25697u, HazardShape.Rect, 40f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25696u, HazardShape.Rect, 40f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25704u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25695u, HazardShape.Rect, 70f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 27756u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 25702u, 60f, [0x3470u], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25701u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25700u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
