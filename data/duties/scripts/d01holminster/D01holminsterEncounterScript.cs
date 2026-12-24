using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D01holminster;

/// <summary>
/// Generated from BossModReborn CFC 676 for duty 'd01holminster' (Territory 837).
/// </summary>
public sealed class D01holminsterEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d01holminster";
    public const uint MapTerritoryId = 837u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D01holminsterEncounterScript()
    {
        RegisterBoss(new D011ForgivenDissonanceModule(), [0x278Au]);
        RegisterBoss(new D012TesleentheForgivenModule(), [0x278Bu]);
        RegisterBoss(new D013PhiliaModule(), [0x278Cu]);
    }

    private sealed class D011ForgivenDissonanceModule : EncounterModule
    {
        public D011ForgivenDissonanceModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D01Holminster/D011ForgivenDissonance.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15815u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15819u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15822u, HazardShape.Cross, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15816u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15814u, HazardShape.Rect, 20f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15812u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15813u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D012TesleentheForgivenModule : EncounterModule
    {
        public D012TesleentheForgivenModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D01Holminster/D012TesleentheForgiven.cs
            // TODO(BMR-CUSTOM): FeveredFlagellation: custom Update()
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2010105u, dropActionId: 15828u));
            ActivatePersistentComponent(new StackWithIconComponent(this, 62u, 15827u, 6f, durationSec: 5.1f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15824u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15823u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D013PhiliaModule : EncounterModule
    {
        public D013PhiliaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D01Holminster/D013Philia.cs
            // TODO(BMR-CUSTOM): FierceBeating: custom Update()
            // TODO(BMR-CUSTOM): CatONineTails: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): Fetters: custom Update()
            // TODO(BMR-CUSTOM): Fetters: custom AddAIHints()
            // TODO(BMR-CUSTOM): Aethersup: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): PendulumFlare: custom AddAIHints()
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 15845u, lengthYalms: 50f, halfWidthYalms: 2.5f, durationSec: 5.3f, castActionId: 15844u));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 16769u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15847u, HazardShape.Cone, 24f, 1.833f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15846u, HazardShape.Cone, 24f, 1.833f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 9f, entityDataId: 2010106u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 16778u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 20f, 0f, actionId: 16790u, iconId: 87u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15831u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15832u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
