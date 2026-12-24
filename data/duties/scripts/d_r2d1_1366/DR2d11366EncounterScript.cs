using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DR2d11366;

/// <summary>
/// Generated from BossModReborn CFC 36 for duty 'd_r2d1_1366' (Territory 1366).
/// </summary>
public sealed class DR2d11366EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_r2d1_1366";
    public const uint MapTerritoryId = 1366u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DR2d11366EncounterScript()
    {
        RegisterBoss(new D011ToweringOliphantModule(), [0xE89u]);
        RegisterBoss(new D012SerYuhelmericModule(), [0xE8Au]);
        RegisterBoss(new D013OpinicusModule(), [0xE8Du]);
    }

    private sealed class D011ToweringOliphantModule : EncounterModule
    {
        public D011ToweringOliphantModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 0f), 20.5f, 20.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D01DuskVigil/D011ToweringOliphant.cs
            // TODO(BMR-CUSTOM): TuskButt: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3672u, HazardShape.Cone, 68f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3675u, HazardShape.Circle, 14f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 5f, actionId: 3674u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 1u, 5f, durationSec: 3.4f, clearActionId: 3671u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3676u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 3670u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D012SerYuhelmericModule : EncounterModule
    {
        public D012SerYuhelmericModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D01DuskVigil/D012SerYuhelmeric.cs
            // TODO(BMR-CUSTOM): BuffCircles: custom 'BossComponent' subclass
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xE8Bu, 0xE8Cu], priority: 10));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4833u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3688u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3685u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3682u, HazardShape.Cone, 20.9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3681u, HazardShape.Cone, 6.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3680u, HazardShape.Donut, 30f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3679u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3678u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3691u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 3677u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D013OpinicusModule : EncounterModule
    {
        public D013OpinicusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D01DuskVigil/D013Opinicus.cs
            // TODO(BMR-CUSTOM): Imprison: untranslated component 'GenericLineOfSightAOE'
            // TODO(BMR-CUSTOM): WindsOfWinter: CastLineOfSightAOE blocker OIDs could not be resolved statically
            // TODO(BMR-CUSTOM): WhirlingGaol: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Freefall: custom AddAIHints()
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 3696u, 60f, [], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3700u, HazardShape.Circle, 4.5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3694u, HazardShape.Rect, 64.6f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 3693u, 8f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 3692u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
