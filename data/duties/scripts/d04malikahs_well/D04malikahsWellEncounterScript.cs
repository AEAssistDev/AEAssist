using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D04malikahsWell;

/// <summary>
/// Generated from BossModReborn CFC 656 for duty 'd04malikahs_well' (Territory 836).
/// </summary>
public sealed class D04malikahsWellEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d04malikahs_well";
    public const uint MapTerritoryId = 836u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D04malikahsWellEncounterScript()
    {
        RegisterBoss(new D043StorgeModule(), [0x267Bu]);
        RegisterBoss(new D042AmphibiousTalosModule(), [0x267Au]);
        RegisterBoss(new D041GreaterArmadilloModule(), [0x2679u]);
    }

    private sealed class D043StorgeModule : EncounterModule
    {
        public D043StorgeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D04MalikahsWell/D043Storge.cs
            // TODO(BMR-CUSTOM): HereticsForkBreakingWheelStreak: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15605u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15602u, HazardShape.Cross, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15607u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15601u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D042AmphibiousTalosModule : EncounterModule
    {
        public D042AmphibiousTalosModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D04MalikahsWell/D042AmphibiousTalos.cs
            // TODO(BMR-CUSTOM): SwiftSpillRotation: untranslated component 'GenericRotatingAOE'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15597u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 2009801u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15598u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 15596u, 20f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15596u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15595u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D041GreaterArmadilloModule : EncounterModule
    {
        public D041GreaterArmadilloModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D04MalikahsWell/D041GreaterArmadillo.cs
            // TODO(BMR-CUSTOM): D041GreaterArmadillo: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): RightRound: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15929u, HazardShape.Donut, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 15590u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15593u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15594u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 16776u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15589u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
