using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DO3d11142;

/// <summary>
/// Generated from BossModReborn CFC 238 for duty 'd_o3d1_1142' (Territory 1142).
/// </summary>
public sealed class DO3d11142EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_o3d1_1142";
    public const uint MapTerritoryId = 1142u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DO3d11142EncounterScript()
    {
        RegisterBoss(new D011LugatModule(), [0x1AFBu]);
        RegisterBoss(new DO12TheGovernorModule(), [0x1AFCu]);
        RegisterBoss(new D013LoreleiModule(), [0x1AFEu]);
    }

    private sealed class D011LugatModule : EncounterModule
    {
        public D011LugatModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-2.7f, -217f), 21.55f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D01SirensongSea/D011Lugat.cs
            // TODO(BMR-CUSTOM): D011Lugat: dynamic Arena.Bounds changes
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8026u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8027u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8022u, HazardShape.Cone, 24.5f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithIconComponent(this, 62u, 8023u, 5f, durationSec: 5f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8024u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8025u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class DO12TheGovernorModule : EncounterModule
    {
        public DO12TheGovernorModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-8f, 79f), 19.25f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D01SirensongSea/D012TheGovernor.cs
            // TODO(BMR-CUSTOM): DO12TheGovernor: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): EnterNightPull: custom AddAIHints()
            // TODO(BMR-CUSTOM): ShadowFlow: custom Update()
            ActivatePersistentComponent(new TetherComponent(this, 61u, TetherMechanicKind.StretchTether, distanceYalms: 16f));
        }
    }

    private sealed class D013LoreleiModule : EncounterModule
    {
        public D013LoreleiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-44.5f, 465f), 21.554f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D01SirensongSea/D013Lorelei.cs
            // TODO(BMR-CUSTOM): D013Lorelei: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): MorbidRetreat: custom AddAIHints()
            // TODO(BMR-CUSTOM): MorbidAdvance: custom AddAIHints()
            // TODO(BMR-CUSTOM): VirginTearsArenaChange: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8040u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 7f, entityDataId: 2007808u, dropActionId: 0u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8039u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
