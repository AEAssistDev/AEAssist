using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D02dohnMheg;

/// <summary>
/// Generated from BossModReborn CFC 649 for duty 'd02dohn_mheg' (Territory 821).
/// </summary>
public sealed class D02dohnMhegEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d02dohn_mheg";
    public const uint MapTerritoryId = 821u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D02dohnMhegEncounterScript()
    {
        RegisterBoss(new D021AencThonModule(), [0x3F2u]);
        RegisterBoss(new D022GriauleModule(), [0x98Eu]);
        RegisterBoss(new D033AencThonModule(), [0xF14u]);
    }

    private sealed class D021AencThonModule : EncounterModule
    {
        public D021AencThonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 30f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D02DohnMheg/D021AencThon.cs
            // TODO(BMR-CUSTOM): D021AencThon: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Geyser: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new StackWithIconComponent(this, 62u, 8840u, 4f, durationSec: 5.1f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8852u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8893u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7822u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 8857u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D022GriauleModule : EncounterModule
    {
        public D022GriauleModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(7.156f, -339.132f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D02DohnMheg/D022Griaule.cs
            // TODO(BMR-CUSTOM): D022Griaule: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D022Griaule: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Swinge: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): FeedingTime: custom AddAIHints()
            ActivatePersistentComponent(new TetherComponent(this, 8899u, TetherMechanicKind.InterceptTether, distanceYalms: 20f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8915u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D033AencThonModule : EncounterModule
    {
        public D033AencThonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D02DohnMheg/D023AencThon.cs
            // TODO(BMR-CUSTOM): D033AencThon: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D033AencThon: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Finale: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): FunambulistsFantasia: custom AddAIHints()
            // TODO(BMR-CUSTOM): FlailingTentacles: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): CorrosiveBile: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 13550u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 13551u, HazardShape.Cone, 19.5f, 1.309f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 13552u, invertLookAt: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 13732u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 13708u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
