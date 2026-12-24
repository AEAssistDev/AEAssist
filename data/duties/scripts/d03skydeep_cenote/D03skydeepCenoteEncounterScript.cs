using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D03skydeepCenote;

/// <summary>
/// Generated from BossModReborn CFC 829 for duty 'd03skydeep_cenote' (Territory 1194).
/// </summary>
public sealed class D03skydeepCenoteEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d03skydeep_cenote";
    public const uint MapTerritoryId = 1194u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D03skydeepCenoteEncounterScript()
    {
        RegisterBoss(new D033MaulskullModule(), [0x41C7u]);
        RegisterBoss(new D031FeatherRayModule(), [0x41D3u]);
        RegisterBoss(new D032FirearmsModule(), [0x4184u]);
    }

    private sealed class D033MaulskullModule : EncounterModule
    {
        public D033MaulskullModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(100f, -430f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D03SkydeepCenote/D033Maulskull.cs
            // TODO(BMR-CUSTOM): DeepThunder2: untranslated component 'DeepThunder'
            // TODO(BMR-CUSTOM): DeepThunder1: untranslated component 'DeepThunder'
            // TODO(BMR-CUSTOM): Shatter: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): DestructiveHeat: custom AddAIHints()
            // TODO(BMR-CUSTOM): Impact3: untranslated component 'Impact'
            // TODO(BMR-CUSTOM): Impact2: untranslated component 'Impact'
            // TODO(BMR-CUSTOM): Impact1: untranslated component 'Impact'
            // TODO(BMR-CUSTOM): Stonecarver: custom AddAIHints()
            ActivatePersistentComponent(new StackWithCastComponent(this, 36710u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 39122u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36683u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36709u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36706u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36676u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36666u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36711u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D031FeatherRayModule : EncounterModule
    {
        public D031FeatherRayModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-105f, -160f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D03SkydeepCenote/D031FeatherRay.cs
            // TODO(BMR-CUSTOM): D031FeatherRay: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): WorrisomeWavePlayer: custom AddAIHints()
            // TODO(BMR-CUSTOM): HydroRing: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Burst: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): AiryBubble: custom AddAIHints()
            // TODO(BMR-CUSTOM): AiryBubble: TemporaryObstacles
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36728u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36727u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36739u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D032FirearmsModule : EncounterModule
    {
        public D032FirearmsModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-85f, -155f), 24.5f, 24.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D03SkydeepCenote/D032Firearms.cs
            // TODO(BMR-CUSTOM): D032Firearms: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): ThunderlightBurst4: untranslated component 'ThunderlightBurst'
            // TODO(BMR-CUSTOM): ThunderlightBurst3: untranslated component 'ThunderlightBurst'
            // TODO(BMR-CUSTOM): ThunderlightBurst2: untranslated component 'ThunderlightBurst'
            // TODO(BMR-CUSTOM): ThunderlightBurst1: untranslated component 'ThunderlightBurst'
            // TODO(BMR-CUSTOM): DynamicDominanceArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36450u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38660u, HazardShape.Rect, 10f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38661u, HazardShape.Rect, 10f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38662u, HazardShape.Rect, 10f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38663u, HazardShape.Rect, 10f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36445u, HazardShape.Circle, 35f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 36447u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36448u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
