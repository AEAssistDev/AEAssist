using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D09alzadaalsLegacy;

/// <summary>
/// Generated from BossModReborn CFC 844 for duty 'd09alzadaals_legacy' (Territory 1050).
/// </summary>
public sealed class D09alzadaalsLegacyEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d09alzadaals_legacy";
    public const uint MapTerritoryId = 1050u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D09alzadaalsLegacyEncounterScript()
    {
        RegisterBoss(new D093KapikuluModule(), [0x36C1u]);
        RegisterBoss(new D092ArmoredChariotModule(), [0x386Cu]);
        RegisterBoss(new D091AmbujamModule(), [0x3879u]);
    }

    private sealed class D093KapikuluModule : EncounterModule
    {
        public D093KapikuluModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(110f, -68f), 19.5f, 24.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D09AlzadaalsLegacy/D093Kapikulu.cs
            // TODO(BMR-CUSTOM): D093Kapikulu: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): SpikeTraps: custom OnMapEffect()
            // TODO(BMR-CUSTOM): ManaExplosion: custom Update()
            // TODO(BMR-CUSTOM): ManaExplosion: custom OnMapEffect()
            // TODO(BMR-CUSTOM): BillowingBoltsArenaChange: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): SpinningHints: custom AddAIHints()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 28525u, 5f));
            ActivatePersistentComponent(new StackWithCastComponent(this, 28527u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28529u, HazardShape.Rect, 5f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28520u, HazardShape.Rect, 60f, 7.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28528u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28530u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D092ArmoredChariotModule : EncounterModule
    {
        public D092ArmoredChariotModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, -182f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D09AlzadaalsLegacy/D092ArmoredChariot.cs
            // TODO(BMR-CUSTOM): Voidzone: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): AssaultCannon: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 29555u, 6f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28446u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28447u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D091AmbujamModule : EncounterModule
    {
        public D091AmbujamModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D09AlzadaalsLegacy/D091Ambujam.cs
            // TODO(BMR-CUSTOM): D091Ambujam: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): ToxinShowerCorrosiveVenom: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29467u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29556u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28512u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
