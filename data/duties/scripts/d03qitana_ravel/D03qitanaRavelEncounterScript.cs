using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D03qitanaRavel;

/// <summary>
/// Generated from BossModReborn CFC 651 for duty 'd03qitana_ravel' (Territory 823).
/// </summary>
public sealed class D03qitanaRavelEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d03qitana_ravel";
    public const uint MapTerritoryId = 823u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D03qitanaRavelEncounterScript()
    {
        RegisterBoss(new D031LozatlModule(), [0x27AFu]);
        RegisterBoss(new D032BatsquatchModule(), [0x27B0u]);
        RegisterBoss(new D033ErosModule(), [0x27B1u]);
        RegisterBoss(new D030RonkanDreamerModule(), [0x2A40u]);
    }

    private sealed class D031LozatlModule : EncounterModule
    {
        public D031LozatlModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D03QitanaRavel/D031Lozatl.cs
            // TODO(BMR-CUSTOM): RonkanLight: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15498u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15504u, HazardShape.Rect, 60f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15503u, HazardShape.Rect, 60f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15499u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15497u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D032BatsquatchModule : EncounterModule
    {
        public D032BatsquatchModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D03QitanaRavel/D032Batsquatch.cs
            // TODO(BMR-CUSTOM): Towerfall: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15509u, HazardShape.Circle, 2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15510u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15511u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15505u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15507u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15506u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D033ErosModule : EncounterModule
    {
        public D033ErosModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(17f, -538f), 14.5f, 19.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D03QitanaRavel/D033Eros.cs
            // TODO(BMR-CUSTOM): Inhale: custom AddAIHints()
            // TODO(BMR-CUSTOM): HeavingBreath: custom AddAIHints()
            // TODO(BMR-CUSTOM): ConfessionOfFaithLeft: untranslated component 'Breath'
            // TODO(BMR-CUSTOM): ConfessionOfFaithRight: untranslated component 'Breath'
            // TODO(BMR-CUSTOM): ConfessionOfFaithCenter: untranslated component 'Breath'
            // TODO(BMR-CUSTOM): ViperPoisonBait: custom AddAIHints()
            ActivatePersistentComponent(new KnockbackComponent(this, 17168u, 50f, isRadial: true, ignoreImmunity: false, isDrawIn: true));
            ActivatePersistentComponent(new KnockbackComponent(this, 15520u, 35f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 15525u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 15523u, 5f));
            ActivatePersistentComponent(new TetherComponent(this, 19u, TetherMechanicKind.StretchTether, distanceYalms: 5.2f));
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2004780u, dropActionId: 15518u));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 15517u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15515u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15513u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D030RonkanDreamerModule : EncounterModule
    {
        public D030RonkanDreamerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D03QitanaRavel/D030RonkanDreamer.cs
            // TODO(BMR-CUSTOM): WrathOfTheRonka: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15923u, HazardShape.Rect, 15f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 17387u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 17433u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
