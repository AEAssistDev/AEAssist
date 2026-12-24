using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D16greatGubalLibraryHard;

/// <summary>
/// Generated from BossModReborn CFC 196 for duty 'd16great_gubal_library_hard' (Territory 578).
/// </summary>
public sealed class D16greatGubalLibraryHardEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d16great_gubal_library_hard";
    public const uint MapTerritoryId = 578u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D16greatGubalLibraryHardEncounterScript()
    {
        RegisterBoss(new D161DemonOfTheTomeModule(), [0x1767u]);
        RegisterBoss(new D162LiquidFlameModule(), [0x176Bu]);
        RegisterBoss(new D163StrixModule(), [0x176Eu]);
    }

    private sealed class D161DemonOfTheTomeModule : EncounterModule
    {
        public D161DemonOfTheTomeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 0f), 19.6f, 9.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D16GreatGubalLibraryHard/D161DemonOfTheTome.cs
            // TODO(BMR-CUSTOM): IssueTopPush: custom Update()
            // TODO(BMR-CUSTOM): IssueTopPush: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6466u, HazardShape.Rect, 20.5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6465u, HazardShape.Rect, 2.5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6464u, HazardShape.Rect, 18.5f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6463u, HazardShape.Rect, 3.5f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6461u, HazardShape.Rect, 21.5f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6459u, HazardShape.Circle, 7.7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D162LiquidFlameModule : EncounterModule
    {
        public D162LiquidFlameModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D16GreatGubalLibraryHard/D162LiquidFlame.cs
            // TODO(BMR-CUSTOM): Ferrofluid: custom Update()
            // TODO(BMR-CUSTOM): Ferrofluid: custom AddAIHints()
            // TODO(BMR-CUSTOM): VortexFire: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Slosh: custom AddAIHints()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 2f, actionId: 6471u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6504u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 6472u, HazardShape.Cone, 13f, 0.524f));
            ActivatePersistentComponent(new CleaveComponent(this, 6468u, HazardShape.Cone, 11f, 0.524f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 6469u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D163StrixModule : EncounterModule
    {
        public D163StrixModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D16GreatGubalLibraryHard/D163Strix.cs
            // TODO(BMR-CUSTOM): EclipticMeteor: untranslated component 'GenericLineOfSightAOE'
            // TODO(BMR-CUSTOM): TornadosSpread: untranslated component 'GenericStackSpread'
            // TODO(BMR-CUSTOM): WaterCircles: custom AddAIHints()
            // TODO(BMR-CUSTOM): Tornados: untranslated component 'PropertyCircles'
            // TODO(BMR-CUSTOM): Quakes: untranslated component 'PropertyCircles'
            // TODO(BMR-CUSTOM): Imps: untranslated component 'CastHint'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6505u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6494u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6480u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6479u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 24u, 3f, durationSec: 7f, clearActionId: 6491u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 6485u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
