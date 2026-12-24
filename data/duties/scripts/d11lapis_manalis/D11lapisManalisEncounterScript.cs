using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D11lapisManalis;

/// <summary>
/// Generated from BossModReborn CFC 896 for duty 'd11lapis_manalis' (Territory 1097).
/// </summary>
public sealed class D11lapisManalisEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d11lapis_manalis";
    public const uint MapTerritoryId = 1097u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D11lapisManalisEncounterScript()
    {
        RegisterBoss(new D110AlbusGriffinModule(), [0x3D56u]);
        RegisterBoss(new D111AlbionModule(), [0x3CFEu]);
        RegisterBoss(new D112GalateaMagnaModule(), [0x3971u]);
        RegisterBoss(new D113CagnazzoModule(), [0x3AE2u]);
    }

    private sealed class D110AlbusGriffinModule : EncounterModule
    {
        public D110AlbusGriffinModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(47f, -570.5f), 8.5f, 11.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D11LapisManalis/D110AlbusGriffin.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32535u, HazardShape.Cone, 9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32787u, HazardShape.Cone, 8f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32786u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 32785u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 32785u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D111AlbionModule : EncounterModule
    {
        public D111AlbionModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(24f, -744f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D11LapisManalis/D111Albion.cs
            // TODO(BMR-CUSTOM): D111Albion: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): WildlifeCrossing: custom OnMapEffect()
            // TODO(BMR-CUSTOM): WildlifeCrossing: custom Update()
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 31364u, 60f, [0x3D04u], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 31363u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32783u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32697u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31359u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31361u, HazardShape.Circle, 17f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32813u, HazardShape.Rect, 80f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32814u, HazardShape.Rect, 80f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 31365u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D112GalateaMagnaModule : EncounterModule
    {
        public D112GalateaMagnaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D11LapisManalis/D112GalateaMagna.cs
            // TODO(BMR-CUSTOM): D112GalateaMagna: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): ScarecrowChase: custom Update()
            // TODO(BMR-CUSTOM): GlassyEyed: untranslated component 'GenericGaze'
            // TODO(BMR-CUSTOM): WaxingCycle: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): WaningCycle: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): TenebrismTowers: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31386u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 3364u, Severity = 4, HintCode = "cleanse" },
            ]));
        }
    }

    private sealed class D113CagnazzoModule : EncounterModule
    {
        public D113CagnazzoModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-250f, 130f), 29.5f, 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D11LapisManalis/D113Cagnazzo.cs
            // TODO(BMR-CUSTOM): D113Cagnazzo: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Tsunami: untranslated component 'RaidwideAfterNPCYell'
            // TODO(BMR-CUSTOM): SpringTideHydroFall: untranslated component 'UniformStackSpread'
            // TODO(BMR-CUSTOM): Hydrobomb: custom Update()
            // TODO(BMR-CUSTOM): HydraulicRam: custom Update()
            // TODO(BMR-CUSTOM): BodySlamKB: custom AddAIHints()
            // TODO(BMR-CUSTOM): Antediluvian: custom overrides on 'SimpleAOEs'
            // TODO(BMR-CUSTOM): StygianDelugeArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 60f, 4f, actionId: 31118u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31136u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 139u, 6f, durationSec: 5f, clearActionId: 31134u));
            ActivatePersistentComponent(new KnockbackComponent(this, 31122u, 10f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31123u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31120u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 50f, 0.262f, actionId: 0u, iconId: 0u, tetherId: 1u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32691u, HazardShape.Cone, 50f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31113u, HazardShape.Cone, 50f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31139u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31110u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
