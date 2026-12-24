using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DW1d21245;

/// <summary>
/// Generated from BossModReborn CFC 7 for duty 'd_w1d2_1245' (Territory 1245).
/// </summary>
public sealed class DW1d21245EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_w1d2_1245";
    public const uint MapTerritoryId = 1245u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DW1d21245EncounterScript()
    {
        RegisterBoss(new D041FiremaneModule(), [0x4643u]);
        RegisterBoss(new D043TangataModule(), [0x4645u]);
        RegisterBoss(new D042ThunderclapGuivreModule(), [0x4644u]);
    }

    private sealed class D041FiremaneModule : EncounterModule
    {
        public D041FiremaneModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D04Halatali/D041Firemane.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40592u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40588u, HazardShape.Cone, 60f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40589u, HazardShape.Cone, 60f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 40591u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D043TangataModule : EncounterModule
    {
        public D043TangataModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D04Halatali/D043Tangata.cs
            // TODO(BMR-CUSTOM): D043Tangata: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): PlainPound: untranslated component 'ConcentricAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 41123u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 40602u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D042ThunderclapGuivreModule : EncounterModule
    {
        public D042ThunderclapGuivreModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D04Halatali/D042ThunderclapGuivre.cs
            // TODO(BMR-CUSTOM): D042ThunderclapGuivre: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): HydroelectricShock: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 40595u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 40594u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
