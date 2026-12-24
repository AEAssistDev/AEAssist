using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D02towerOfBabil;

/// <summary>
/// Generated from BossModReborn CFC 785 for duty 'd02tower_of_babil' (Territory 969).
/// </summary>
public sealed class D02towerOfBabilEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d02tower_of_babil";
    public const uint MapTerritoryId = 969u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D02towerOfBabilEncounterScript()
    {
        RegisterBoss(new D021BarnabasModule(), [0x33F7u]);
        RegisterBoss(new D022LugaeModule(), [0x33FAu]);
        RegisterBoss(new D023AnimaModule(), [0x33FDu]);
    }

    private sealed class D021BarnabasModule : EncounterModule
    {
        public D021BarnabasModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-300f, 71f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D02TowerOfBabil/D021Barnabas.cs
            // TODO(BMR-CUSTOM): D021Barnabas: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Magnetism: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new StackWithCastComponent(this, 25324u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25329u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25158u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25328u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25323u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25330u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25327u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25159u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25322u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25157u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25326u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D022LugaeModule : EncounterModule
    {
        public D022LugaeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(221f, 306f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D02TowerOfBabil/D022Lugae.cs
            // TODO(BMR-CUSTOM): D022Lugae: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): DownpourMagitekChakram: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25335u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25337u, HazardShape.Cross, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25340u, HazardShape.Rect, 50f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25338u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D023AnimaModule : EncounterModule
    {
        public D023AnimaModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, -180f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D02TowerOfBabil/D023Anima.cs
            // TODO(BMR-CUSTOM): D023Anima: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): CoffinScratch: custom AddAIHints()
            // TODO(BMR-CUSTOM): BoundlessPain: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25356u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 25352u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25357u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24168u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TetherComponent(this, 33u, TetherMechanicKind.StretchTether, distanceYalms: 7.9f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25343u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 1f, entityDataId: 13311u, dropActionId: 0u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25344u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25359u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
