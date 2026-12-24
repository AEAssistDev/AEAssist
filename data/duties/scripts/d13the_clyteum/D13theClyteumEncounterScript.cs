using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D13theClyteum;

/// <summary>
/// Generated from BossModReborn CFC 1011 for duty 'd13the_clyteum' (Territory 1345).
/// </summary>
public sealed class D13theClyteumEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d13the_clyteum";
    public const uint MapTerritoryId = 1345u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D13theClyteumEncounterScript()
    {
        RegisterBoss(new D131EyeOfTheScorpionModule(), [0x4C2Cu]);
        RegisterBoss(new D132ChortModule(), [0x4C3Fu]);
        RegisterBoss(new D133MalphasModule(), [0x4C28u]);
    }

    private sealed class D131EyeOfTheScorpionModule : EncounterModule
    {
        public D131EyeOfTheScorpionModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-615f, 575f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D13TheClyteum/D131EyeoftheScorpion.cs
            // TODO(BMR-CUSTOM): MotionTracker: custom Update()
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 5191u));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 48899u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48898u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 48901u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50177u, HazardShape.Cone, 70f, 0.873f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50178u, HazardShape.Cone, 70f, 0.873f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 48896u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D132ChortModule : EncounterModule
    {
        public D132ChortModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(660f, -141f), 15f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D13TheClyteum/D132Chort.cs
            // TODO(BMR-CUSTOM): BodyWeightExorcism1: custom AddAIHints()
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 558u, 5f, durationSec: 5f, clearActionId: 48885u));
            ActivatePersistentComponent(new StackWithCastComponent(this, 48887u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new TowerComponent(this, 48882u, defaultRadiusYalms: 4f, defaultMinSoakers: 4, defaultMaxSoakers: 4));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50361u, HazardShape.Cone, 50f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 48878u, 8f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50400u, HazardShape.Rect, 40f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48876u, HazardShape.Rect, 40f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48871u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 50408u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D133MalphasModule : EncounterModule
    {
        public D133MalphasModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(760f, -803f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D13TheClyteum/D133Malphas.cs
            // TODO(BMR-CUSTOM): StringUp: untranslated component 'StayMove'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 48928u, 5f));
            ActivatePersistentComponent(new StackWithCastComponent(this, 48930u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 50314u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48935u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48940u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48937u, HazardShape.Cone, 60f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48943u, HazardShape.Cone, 60f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 48933u, HazardShape.Rect, 80f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 50313u, HazardShape.Cone, 30f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 48920u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
