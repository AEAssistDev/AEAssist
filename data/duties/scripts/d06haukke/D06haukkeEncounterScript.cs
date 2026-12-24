using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D06haukke;

/// <summary>
/// Generated from BossModReborn CFC 6 for duty 'd06haukke' (Territory 1040).
/// </summary>
public sealed class D06haukkeEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d06haukke";
    public const uint MapTerritoryId = 1040u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D06haukkeEncounterScript()
    {
        RegisterBoss(new D063LadyAmandineModule(), [0x38A8u]);
        RegisterBoss(new D061ManorClavigerModule(), [0x110u]);
        RegisterBoss(new D062ManorStewardModule(), [0x112u]);
    }

    private sealed class D063LadyAmandineModule : EncounterModule
    {
        public D063LadyAmandineModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D06Haukke/D063LadyAmandine.cs
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x38AAu], priority: 20, reasonCode: "handmaiden"));
            ActivatePersistentComponent(new Gaze(this, 28648u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28646u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 28645u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28645u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28649u, StatusId = 0u, Severity = 3, HintCode = "forced_move_boss" },
            ]));
        }
    }

    private sealed class D061ManorClavigerModule : EncounterModule
    {
        public D061ManorClavigerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D06Haukke/D061ManorClaviger.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 705u, HazardShape.Circle, 9.4f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 855u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 489u, HazardShape.Cone, 7.4f, 1.047f));
        }
    }

    private sealed class D062ManorStewardModule : EncounterModule
    {
        public D062ManorStewardModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D06Haukke/D062ManorSteward.cs
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x111u], priority: 20, reasonCode: "manor_jester"));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 860u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.CastLocation, isChargeRect: false));
        }
    }
}
