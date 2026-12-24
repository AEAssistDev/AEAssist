using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D11antitower;

/// <summary>
/// Generated from BossModReborn CFC 141 for duty 'd11antitower' (Territory 1111).
/// </summary>
public sealed class D11antitowerEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d11antitower";
    public const uint MapTerritoryId = 1111u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D11antitowerEncounterScript()
    {
        RegisterBoss(new D111ZuroRoggoModule(), [0x14FCu]);
        RegisterBoss(new D112ZiggyModule(), [0x3D82u]);
        RegisterBoss(new D113CalcabrinaModule(), [0x1503u]);
    }

    private sealed class D111ZuroRoggoModule : EncounterModule
    {
        public D111ZuroRoggoModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D11Antitower/D111ZuroRoggo.cs
            // TODO(BMR-CUSTOM): D111ZuroRoggo: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): FrogSong: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): DiscordantHarmony: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): OdiousCroak: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): WaterBomb3: untranslated component 'WaterBomb'
            // TODO(BMR-CUSTOM): WaterBomb2: untranslated component 'WaterBomb'
            // TODO(BMR-CUSTOM): WaterBomb1: untranslated component 'WaterBomb'
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 3513u, Severity = 4, HintCode = "cleanse" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 5539u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D112ZiggyModule : EncounterModule
    {
        public D112ZiggyModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(185.8f, 137.5f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D11Antitower/D112Ziggy.cs
            // TODO(BMR-CUSTOM): D112Ziggy: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): JitteringJounceLOS: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): JitteringJounceBait: custom overrides on 'BaitAwayChargeTether'
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 3f, 0f, actionId: 31840u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31832u, HazardShape.Cone, 40f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31839u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31838u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 31837u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31835u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D113CalcabrinaModule : EncounterModule
    {
        public D113CalcabrinaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D11Antitower/D113Calcabrina.cs
            // TODO(BMR-CUSTOM): D113Calcabrina: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Slapstick: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): Brace: untranslated component 'DirectionalParry'
            // TODO(BMR-CUSTOM): TerrifyingGlanceGaze: untranslated component 'GenericGaze'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5551u, HazardShape.Cone, 19.9f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5552u, HazardShape.Donut, 10f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 42.25f, 1.065f, actionId: 5559u, iconId: 73u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 5556u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
