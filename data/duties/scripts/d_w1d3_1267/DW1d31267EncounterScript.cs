using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DW1d31267;

/// <summary>
/// Generated from BossModReborn CFC 9 for duty 'd_w1d3_1267' (Territory 1267).
/// </summary>
public sealed class DW1d31267EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_w1d3_1267";
    public const uint MapTerritoryId = 1267u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DW1d31267EncounterScript()
    {
        RegisterBoss(new D082TempleGuardianModule(), [0x477Cu]);
        RegisterBoss(new D083AdjudicatorModule(), [0x477Eu]);
        RegisterBoss(new D081TeratotaurModule(), [0x477Au]);
    }

    private sealed class D082TempleGuardianModule : EncounterModule
    {
        public D082TempleGuardianModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D08Qarn/D082TempleGuardian.cs
            // TODO(BMR-CUSTOM): D082TempleGuardian: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42236u, HazardShape.Rect, 16.2f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42234u, HazardShape.Cone, 14.2f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42235u, HazardShape.Cone, 14.2f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42238u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D083AdjudicatorModule : EncounterModule
    {
        public D083AdjudicatorModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(236f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D08Qarn/D083Adjudicator.cs
            // TODO(BMR-CUSTOM): D083Adjudicator: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42244u, HazardShape.Rect, 60.6f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42241u, HazardShape.Rect, 60.6f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42246u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42248u, HazardShape.Cone, 40f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42247u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 42242u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 42245u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D081TeratotaurModule : EncounterModule
    {
        public D081TeratotaurModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D08Qarn/D081Teratotaur.cs
            // TODO(BMR-CUSTOM): D081Teratotaur: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): MortalRay: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42233u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 42232u, HazardShape.Cone, 8.25f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 42229u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 42231u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
