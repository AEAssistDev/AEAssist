using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D02worqorZormor;

/// <summary>
/// Generated from BossModReborn CFC 824 for duty 'd02worqor_zormor' (Territory 1193).
/// </summary>
public sealed class D02worqorZormorEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d02worqor_zormor";
    public const uint MapTerritoryId = 1193u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D02worqorZormorEncounterScript()
    {
        RegisterBoss(new D021RyoqorTertehModule(), [0x4159u]);
        RegisterBoss(new D022KahderyorModule(), [0x415Du]);
        RegisterBoss(new D023GurfurlurModule(), [0x415Fu]);
    }

    private sealed class D021RyoqorTertehModule : EncounterModule
    {
        public D021RyoqorTertehModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-108f, 119f), 22.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D02WorqorZormor/D021RyoqorTerteh.cs
            // TODO(BMR-CUSTOM): D021RyoqorTerteh: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): IceScreamFrozenSwirl: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36281u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36278u, HazardShape.Rect, 50f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36280u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D022KahderyorModule : EncounterModule
    {
        public D022KahderyorModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-53f, -57f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D02WorqorZormor/D022Kahderyor.cs
            // TODO(BMR-CUSTOM): D022Kahderyor: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D022Kahderyor: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): WindShotStack: custom AddAIHints()
            // TODO(BMR-CUSTOM): WindEarthShot: custom OnMapEffect()
            // TODO(BMR-CUSTOM): WindEarthShot: custom AddAIHints()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36298u, 6f));
            ActivatePersistentComponent(new Gaze(this, 36297u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36294u, HazardShape.Donut, 40f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36293u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36295u, 6f));
            ActivatePersistentComponent(new TowerComponent(this, 36153u, defaultRadiusYalms: 6f, defaultMinSoakers: 4, defaultMaxSoakers: 4));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36290u, HazardShape.Rect, 50f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 36296u, 6f, isDonutStack: true, donutInnerRadiusYalms: 5f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36282u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D023GurfurlurModule : EncounterModule
    {
        public D023GurfurlurModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-54f, -195f), 24.5f, 24.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D02WorqorZormor/D023Gurfurlur.cs
            // TODO(BMR-CUSTOM): D023Gurfurlur: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Windswrath2: custom AddAIHints()
            // TODO(BMR-CUSTOM): Windswrath1: custom AddAIHints()
            // TODO(BMR-CUSTOM): GreatFlood: custom AddAIHints()
            // TODO(BMR-CUSTOM): Allfire: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): AuraSphere: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 39260u, lengthYalms: 50f, halfWidthYalms: 2.5f, durationSec: 4.9f, castActionId: 36315u));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36306u, 6f));
            ActivatePersistentComponent(new KnockbackComponent(this, 36307u, 25f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36302u, HazardShape.Rect, 4f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 16736u, dropActionId: 0u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36320u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36307u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36310u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 39074u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36375u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
