using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DD2d21065;

/// <summary>
/// Generated from BossModReborn CFC 39 for duty 'd_d2d2_1065' (Territory 1065).
/// </summary>
public sealed class DD2d21065EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_d2d2_1065";
    public const uint MapTerritoryId = 1065u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DD2d21065EncounterScript()
    {
        RegisterBoss(new D031RangdaModule(), [0xEA6u]);
        RegisterBoss(new D032GyascutusModule(), [0x3970u]);
        RegisterBoss(new D033NidhoggModule(), [0x39CAu]);
    }

    private sealed class D031RangdaModule : EncounterModule
    {
        public D031RangdaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D03Aery/D031Rangda.cs
            // TODO(BMR-CUSTOM): D031Rangda: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Electrocution: untranslated component 'GenericBaitAway'
            // TODO(BMR-CUSTOM): IonosphericCharge: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3889u, HazardShape.Donut, 60f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 0u, iconId: 0u, tetherId: 6u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3893u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 3887u, HazardShape.Cone, 12.9f, 1.047f));
        }
    }

    private sealed class D032GyascutusModule : EncounterModule
    {
        public D032GyascutusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D03Aery/D032Gyascutus.cs
            // TODO(BMR-CUSTOM): D032Gyascutus: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): BodySlam: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new KnockbackComponent(this, 31234u, 10f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30190u, HazardShape.Donut, 20f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30184u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30191u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 30193u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31233u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D033NidhoggModule : EncounterModule
    {
        public D033NidhoggModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D03Aery/D033Nidhogg.cs
            // TODO(BMR-CUSTOM): D033Nidhogg: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Fetters: custom Update()
            // TODO(BMR-CUSTOM): Fetters: custom AddAIHints()
            // TODO(BMR-CUSTOM): Touchdown: untranslated component 'RaidwideInstant'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30209u, HazardShape.Rect, 30f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 30224u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30200u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 30202u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30198u, HazardShape.Rect, 80f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30195u, HazardShape.Rect, 30f, 34f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30197u, HazardShape.Rect, 68f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 30205u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30207u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30206u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
