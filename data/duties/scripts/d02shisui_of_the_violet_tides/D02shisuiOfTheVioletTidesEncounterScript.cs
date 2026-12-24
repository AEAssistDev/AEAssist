using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D02shisuiOfTheVioletTides;

/// <summary>
/// Generated from BossModReborn CFC 235 for duty 'd02shisui_of_the_violet_tides' (Territory 1367).
/// </summary>
public sealed class D02shisuiOfTheVioletTidesEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d02shisui_of_the_violet_tides";
    public const uint MapTerritoryId = 1367u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D02shisuiOfTheVioletTidesEncounterScript()
    {
        RegisterBoss(new D021AmikiriModule(), [0x1B0Cu]);
        RegisterBoss(new D022RubyPrincessModule(), [0x1B0Eu]);
        RegisterBoss(new D023ShisuiYohiModule(), [0x1B0Fu]);
    }

    private sealed class D021AmikiriModule : EncounterModule
    {
        public D021AmikiriModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D02ShisuiOfTheVioletTides/D021Amikiri.cs
            // TODO(BMR-CUSTOM): D021Amikiri: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): DigestiveFluidBait: custom AddAIHints()
            // TODO(BMR-CUSTOM): DigestiveFluidBait: custom Update()
            // TODO(BMR-CUSTOM): BindBait: untranslated component 'GenericBaitAway'
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 2004237u, dropActionId: 8057u));
            ActivatePersistentComponent(new VoidzoneComponent(this, 3f, entityDataId: 2007255u, dropActionId: 0u));
        }
    }

    private sealed class D022RubyPrincessModule : EncounterModule
    {
        public D022RubyPrincessModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-0.046f, -208.362f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D02ShisuiOfTheVioletTides/D022RubyPrincess.cs
            // TODO(BMR-CUSTOM): D022RubyPrincess: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Tornadogenesis: custom AddAIHints()
            // TODO(BMR-CUSTOM): GeothermalFlatulence: custom AddAIHints()
            // TODO(BMR-CUSTOM): SeduceCoriolisKick: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SeduceOld: custom Update()
            ActivatePersistentComponent(new CleaveComponent(this, 8063u, HazardShape.Cone, 9.6f, 1.047f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8060u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D023ShisuiYohiModule : EncounterModule
    {
        public D023ShisuiYohiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D02ShisuiOfTheVioletTides/D023ShisuiYohi.cs
            // TODO(BMR-CUSTOM): D023ShisuiYohi: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): BlackTide: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new Gaze(this, 8066u, invertLookAt: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 2.5f, actionId: 8070u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 2.5f, actionId: 8069u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8064u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
