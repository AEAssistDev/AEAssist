using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D10underkeep;

/// <summary>
/// Generated from BossModReborn CFC 1027 for duty 'd10underkeep' (Territory 1266).
/// </summary>
public sealed class D10underkeepEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d10underkeep";
    public const uint MapTerritoryId = 1266u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D10underkeepEncounterScript()
    {
        RegisterBoss(new D103ValiaPiraModule(), [0x478Eu]);
        RegisterBoss(new D101GargantModule(), [0x4791u]);
        RegisterBoss(new D102SoldierS0Module(), [0x47ADu]);
    }

    private sealed class D103ValiaPiraModule : EncounterModule
    {
        public D103ValiaPiraModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, -331f), 17.5f, 17.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D10Underkeep/D103ValiaPira.cs
            // TODO(BMR-CUSTOM): EnforcementRay: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new LineStackComponent(this, 525u, 42540u, lengthYalms: 40f, halfWidthYalms: 4f, durationSec: 5.3f, castActionId: 525u));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 42524u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42738u, HazardShape.Cone, 30f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 26f, 0.436f, actionId: 43261u, iconId: 586u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42521u, HazardShape.Cone, 26f, 0.436f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43130u, HazardShape.Rect, 40f, 4.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42525u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D101GargantModule : EncounterModule
    {
        public D101GargantModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-248f, 122f), 14.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D10Underkeep/D101Gargant.cs
            // TODO(BMR-CUSTOM): D101Gargant: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): SphereShatter: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 43160u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43161u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42546u, HazardShape.Rect, 30f, 15f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42543u, HazardShape.Rect, 30f, 7.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 42548u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42544u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42547u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D102SoldierS0Module : EncounterModule
    {
        public D102SoldierS0Module()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, -182f), 15.5f, 15.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D10Underkeep/D102SoldierS0.cs
            // TODO(BMR-CUSTOM): SectorBisector: custom Update()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 60f, 0.262f, actionId: 42575u, iconId: 591u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 43139u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42573u, HazardShape.Rect, 55f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43136u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42579u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
