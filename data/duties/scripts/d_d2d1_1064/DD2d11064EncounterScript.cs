using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DD2d11064;

/// <summary>
/// Generated from BossModReborn CFC 37 for duty 'd_d2d1_1064' (Territory 1064).
/// </summary>
public sealed class DD2d11064EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_d2d1_1064";
    public const uint MapTerritoryId = 1064u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DD2d11064EncounterScript()
    {
        RegisterBoss(new D021RaskovnikModule(), [0xE8Fu]);
        RegisterBoss(new D022MyathModule(), [0xE91u]);
        RegisterBoss(new D023TiomanModule(), [0xE96u]);
    }

    private sealed class D021RaskovnikModule : EncounterModule
    {
        public D021RaskovnikModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D02SohmAl/D021Raskovnik.cs
            // TODO(BMR-CUSTOM): D021Raskovnik: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5010u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 48.68f, 0.393f, actionId: 5009u, iconId: 46u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3799u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 3793u, HazardShape.Cone, 11.68f, 1.047f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3797u, HazardShape.Rect, 48.68f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3798u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D022MyathModule : EncounterModule
    {
        public D022MyathModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D02SohmAl/D022Myath.cs
            // TODO(BMR-CUSTOM): D022Myath: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): ThirdLegForward: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3804u, HazardShape.Cone, 64.9f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 4994u, HazardShape.Cone, 10.9f, 1.047f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 3808u, 6f));
            ActivatePersistentComponent(new StackWithCastComponent(this, 3809u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3810u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 4995u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D023TiomanModule : EncounterModule
    {
        public D023TiomanModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D02SohmAl/D023Tioman.cs
            // TODO(BMR-CUSTOM): D023Tioman: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): HeavensfallBait: custom AddAIHints()
            // TODO(BMR-CUSTOM): MeteorImpact: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Meteor: custom AddAIHints()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 3817u, iconId: 10u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3818u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3816u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3819u, HazardShape.Rect, 50.5f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3813u, HazardShape.Circle, 2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 3811u, HazardShape.Cone, 31.84f, 0.785f));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 20f, 0f, actionId: 4999u, iconId: 7u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3812u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
