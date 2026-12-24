using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D13paglthan;

/// <summary>
/// Generated from BossModReborn CFC 777 for duty 'd13paglthan' (Territory 938).
/// </summary>
public sealed class D13paglthanEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d13paglthan";
    public const uint MapTerritoryId = 938u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D13paglthanEncounterScript()
    {
        RegisterBoss(new D132MagitekFortressModule(), [0x32FEu]);
        RegisterBoss(new D131AmhulukModule(), [0x3169u]);
        RegisterBoss(new D133LunarBahamutModule(), [0x316Au]);
    }

    private sealed class D132MagitekFortressModule : EncounterModule
    {
        public D132MagitekFortressModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D13Paglthan/D132MagitekFortress.cs
            // TODO(BMR-CUSTOM): D132MagitekFortress: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): MagitekMissile: custom AddAIHints()
            // TODO(BMR-CUSTOM): GroundToGroundBallistic: custom AddAIHints()
            // TODO(BMR-CUSTOM): StableCannon: custom OnMapEffect()
            // TODO(BMR-CUSTOM): CorePlatform: custom OnMapEffect()
            ActivatePersistentComponent(new KnockbackComponent(this, 23703u, 10f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23701u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23705u, HazardShape.Rect, 40f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23708u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23710u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D131AmhulukModule : EncounterModule
    {
        public D131AmhulukModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D13Paglthan/D131Amhuluk.cs
            // TODO(BMR-CUSTOM): WideBlasterSpikeFlail: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Shock: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LightningBolt: custom AddAIHints()
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 23630u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23629u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D133LunarBahamutModule : EncounterModule
    {
        public D133LunarBahamutModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(796.65f, -97.55f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D13Paglthan/D133LunarBahamut.cs
            // TODO(BMR-CUSTOM): D133LunarBahamut: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): KanRhaiAOE: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): KanRhaiBait: untranslated component 'GenericBaitAway'
            // TODO(BMR-CUSTOM): AkhMorn: untranslated component 'UniformStackSpread'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23371u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23370u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23378u, HazardShape.Rect, 41f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 23373u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23374u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23385u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 23368u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 24667u, HazardShape.Circle, 2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 23384u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23367u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 23383u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
