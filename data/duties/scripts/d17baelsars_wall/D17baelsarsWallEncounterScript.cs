using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D17baelsarsWall;

/// <summary>
/// Generated from BossModReborn CFC 219 for duty 'd17baelsars_wall' (Territory 1114).
/// </summary>
public sealed class D17baelsarsWallEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d17baelsars_wall";
    public const uint MapTerritoryId = 1114u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D17baelsarsWallEncounterScript()
    {
        RegisterBoss(new D171MagitekPredatorModule(), [0x1938u]);
        RegisterBoss(new D172ArmoredWeaponModule(), [0x193Au]);
        RegisterBoss(new D173TheGriffinModule(), [0x193Du]);
    }

    private sealed class D171MagitekPredatorModule : EncounterModule
    {
        public D171MagitekPredatorModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-174f, 73f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D17BaelsarsWall/D171MagitekPredator.cs
            // TODO(BMR-CUSTOM): D171MagitekPredator: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): MagitekMissile: untranslated component 'SingleTargetInstant'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7347u, HazardShape.Rect, 42.94f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 7346u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D172ArmoredWeaponModule : EncounterModule
    {
        public D172ArmoredWeaponModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(116f, 0f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D17BaelsarsWall/D172ArmoredWeapon.cs
            // TODO(BMR-CUSTOM): DynamicSensoryJammer: custom overrides on 'StayMove'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7360u, HazardShape.Rect, 40.94f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31469u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7355u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31352u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 1132u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7356u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D173TheGriffinModule : EncounterModule
    {
        public D173TheGriffinModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D17BaelsarsWall/D173TheGriffin.cs
            // TODO(BMR-CUSTOM): D173TheGriffin: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Corrosion: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): BigBoot: untranslated component 'GenericKnockback'
            // TODO(BMR-CUSTOM): RestraintCollar: custom Update()
            // TODO(BMR-CUSTOM): RestraintCollar: custom AddAIHints()
            ActivatePersistentComponent(new Gaze(this, 7364u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7365u, HazardShape.Cone, 41.5f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7370u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7363u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 7362u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
