using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D13lunarSubterrane;

/// <summary>
/// Generated from BossModReborn CFC 823 for duty 'd13lunar_subterrane' (Territory 1164).
/// </summary>
public sealed class D13lunarSubterraneEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d13lunar_subterrane";
    public const uint MapTerritoryId = 1164u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D13lunarSubterraneEncounterScript()
    {
        RegisterBoss(new D132DamcyanAntlionModule(), [0x4022u]);
        RegisterBoss(new D131DarkElfModule(), [0x3FE2u]);
        RegisterBoss(new D133DuranteModule(), [0x4042u]);
    }

    private sealed class D132DamcyanAntlionModule : EncounterModule
    {
        public D132DamcyanAntlionModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 60f), 19.5f, 25f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D13LunarSubterrane/D132DamcyanAntlion.cs
            // TODO(BMR-CUSTOM): D132DamcyanAntlion: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Towerfall: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Towerfall: custom AddAIHints()
            // TODO(BMR-CUSTOM): AntlionMarch: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Landslip: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34443u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 10f, entityDataId: 2013454u, dropActionId: 0u));
            ActivatePersistentComponent(new StackWithCastComponent(this, 34822u, 10f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 34813u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D131DarkElfModule : EncounterModule
    {
        public D131DarkElfModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-401f, -231f), 15.5f, 15.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D13LunarSubterrane/D131DarkElf.cs
            // TODO(BMR-CUSTOM): HexingStaves: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 34788u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34787u, HazardShape.Rect, 8f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 3364u, Severity = 4, HintCode = "cleanse" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 34782u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 35204u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D133DuranteModule : EncounterModule
    {
        public D133DuranteModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, -422f), 22.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D13LunarSubterrane/D133Durante.cs
            // TODO(BMR-CUSTOM): D133Durante: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): DuplicitousBattery: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34996u, HazardShape.Cone, 30f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34995u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35002u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36056u, HazardShape.Rect, 60f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35009u, HazardShape.Cone, 50f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 35008u, lengthYalms: 50f, halfWidthYalms: 2.5f, durationSec: 5.4f, castActionId: 14588u));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 35882u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35005u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35006u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35011u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35010u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35905u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
