using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D10anamnesisAnyder;

/// <summary>
/// Generated from BossModReborn CFC 714 for duty 'd10anamnesis_anyder' (Territory 898).
/// </summary>
public sealed class D10anamnesisAnyderEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d10anamnesis_anyder";
    public const uint MapTerritoryId = 898u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D10anamnesisAnyderEncounterScript()
    {
        RegisterBoss(new D102KyklopsModule(), [0x2CFEu]);
        RegisterBoss(new D103RukshsDheemModule(), [0x2CFFu]);
        RegisterBoss(new D101UnknownModule(), [0x2CD9u]);
    }

    private sealed class D102KyklopsModule : EncounterModule
    {
        public D102KyklopsModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(20f, -80.1f), 14.5f, 14.4f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D10AnamnesisAnyder/D102Kyklops.cs
            // TODO(BMR-CUSTOM): D102Kyklops: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): TerribleBladeHammer: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19284u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19285u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19286u, HazardShape.Rect, 45f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19287u, HazardShape.Donut, 25f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 19296u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 19295u, 5f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 19288u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D103RukshsDheemModule : EncounterModule
    {
        public D103RukshsDheemModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, -450f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D10AnamnesisAnyder/D103RukshsDheem.cs
            // TODO(BMR-CUSTOM): D103RukshsDheem: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D103RukshsDheem: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Drains: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Drains: custom AddAIHints()
            // TODO(BMR-CUSTOM): Wavebreaker: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChanges: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19339u, HazardShape.Cross, 50f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19337u, HazardShape.Cone, 6f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19330u, HazardShape.Cone, 40f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 19328u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 19326u, 8f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 19340u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 19336u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 19324u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D101UnknownModule : EncounterModule
    {
        public D101UnknownModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D10AnamnesisAnyder/D101Unknown.cs
            // TODO(BMR-CUSTOM): D101Unknown: custom Raw.Update in 'D101UnknownStates'
            // TODO(BMR-CUSTOM): EctoplasmicRay2: untranslated component 'EctoplasmicRay'
            // TODO(BMR-CUSTOM): EctoplasmicRay1: untranslated component 'EctoplasmicRay'
            // TODO(BMR-CUSTOM): Reflection: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20006u, HazardShape.Rect, 50f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20007u, HazardShape.Rect, 50f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19310u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19308u, HazardShape.Cone, 9f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19317u, HazardShape.Cone, 9f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19316u, HazardShape.Cone, 9f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 19307u, HazardShape.Cone, 9f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 19305u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 19314u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 19306u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 19315u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
