using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D09grandCosmos;

/// <summary>
/// Generated from BossModReborn CFC 692 for duty 'd09grand_cosmos' (Territory 884).
/// </summary>
public sealed class D09grandCosmosEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d09grand_cosmos";
    public const uint MapTerritoryId = 884u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D09grandCosmosEncounterScript()
    {
        RegisterBoss(new D091SeekerOfSolitudeModule(), [0x2C1Au]);
        RegisterBoss(new D092LeananSithModule(), [0x2C04u]);
        RegisterBoss(new D093LugusModule(), [0x2C13u]);
    }

    private sealed class D091SeekerOfSolitudeModule : EncounterModule
    {
        public D091SeekerOfSolitudeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 187f), 20.5f, 14.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D09GrandCosmos/D091SeekerOfSolitude.cs
            ActivatePersistentComponent(new VoidzoneComponent(this, 3.125f, entityDataId: 11291u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 18287u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 18285u, 5f));
            ActivatePersistentComponent(new StackWithCastComponent(this, 18282u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2010798u, dropActionId: 18852u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 18281u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 18851u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D092LeananSithModule : EncounterModule
    {
        public D092LeananSithModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, -60f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D09GrandCosmos/D092LeannanSith.cs
            // TODO(BMR-CUSTOM): D092LeananSith: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D092LeananSith: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): GreenTiles: custom OnMapEffect()
            // TODO(BMR-CUSTOM): GreenTiles: custom Update()
            // TODO(BMR-CUSTOM): GreenTiles: custom AddAIHints()
            // TODO(BMR-CUSTOM): GreenTiles: InteractWithTarget
            ActivatePersistentComponent(new KnockbackComponent(this, 18209u, 10f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 18768u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 18211u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 18212u, 5f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 18203u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 18204u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D093LugusModule : EncounterModule
    {
        public D093LugusModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, -340f), 24.5f, 24.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D09GrandCosmos/D093Lugus.cs
            // TODO(BMR-CUSTOM): MortalFlame: custom AddAIHints()
            // TODO(BMR-CUSTOM): BlackFlame: custom AddAIHints()
            // TODO(BMR-CUSTOM): FiresIreBait: custom AddAIHints()
            // TODO(BMR-CUSTOM): FiresDomain: custom Update()
            // TODO(BMR-CUSTOM): FiresDomainTether: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 18279u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 18268u, HazardShape.Cross, 10f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 18275u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 18274u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 18273u, HazardShape.Cone, 20f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 18277u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 18276u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
