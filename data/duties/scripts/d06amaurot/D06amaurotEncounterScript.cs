using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D06amaurot;

/// <summary>
/// Generated from BossModReborn CFC 652 for duty 'd06amaurot' (Territory 838).
/// </summary>
public sealed class D06amaurotEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d06amaurot";
    public const uint MapTerritoryId = 838u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D06amaurotEncounterScript()
    {
        RegisterBoss(new D061FirstBeastModule(), [0x27B6u]);
        RegisterBoss(new D062BellwetherModule(), [0x27B8u]);
        RegisterBoss(new D063TherionModule(), [0x27C1u]);
    }

    private sealed class D061FirstBeastModule : EncounterModule
    {
        public D061FirstBeastModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-80f, 82f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D06Amaurot/D061TheFirstBeast.cs
            // TODO(BMR-CUSTOM): Meteors: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15566u, HazardShape.Cone, 9f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15564u, HazardShape.Rect, 35f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15562u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 17108u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15565u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15558u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 13642u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 15560u, 6f));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 15563u, 70f, [0x29DCu], mode: LineOfSightMode.Radial));
        }
    }

    private sealed class D062BellwetherModule : EncounterModule
    {
        public D062BellwetherModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D06Amaurot/D062Bellwether.cs
            // TODO(BMR-CUSTOM): Burst: untranslated component 'CastHint'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 16765u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15572u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15571u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15567u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D063TherionModule : EncounterModule
    {
        public D063TherionModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D06Amaurot/D063Therion.cs
            // TODO(BMR-CUSTOM): Apokalypsis: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Border: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): DeathlyRayThereion: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): DeathlyRayFaces: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15586u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15578u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15587u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
