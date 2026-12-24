using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D04ktisisHyperboreia;

/// <summary>
/// Generated from BossModReborn CFC 787 for duty 'd04ktisis_hyperboreia' (Territory 974).
/// </summary>
public sealed class D04ktisisHyperboreiaEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d04ktisis_hyperboreia";
    public const uint MapTerritoryId = 974u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D04ktisisHyperboreiaEncounterScript()
    {
        RegisterBoss(new D043HermesModule(), [0x348Au]);
        RegisterBoss(new D041LyssaModule(), [0x3323u]);
        RegisterBoss(new D042LadonLordModule(), [0x3425u]);
    }

    private sealed class D043HermesModule : EncounterModule
    {
        public D043HermesModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, -50f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D04KtisisHyperboreia/D043Hermes.cs
            // TODO(BMR-CUSTOM): D043Hermes: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): TrueAeroIVLOS: custom AddAIHints()
            // TODO(BMR-CUSTOM): TrueAeroFirst: untranslated component 'GenericBaitAway'
            // TODO(BMR-CUSTOM): TrismegistosArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25906u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 4f, 0f, actionId: 25905u, iconId: 218u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 27837u, HazardShape.Rect, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 27836u, 50f, [0x348Cu], mode: LineOfSightMode.Rect));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25889u, HazardShape.Rect, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25898u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 25897u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25901u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25891u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25886u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 25907u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class D041LyssaModule : EncounterModule
    {
        public D041LyssaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D04KtisisHyperboreia/D041Lyssa.cs
            // TODO(BMR-CUSTOM): D041Lyssa: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): HeavySmash: custom AddAIHints()
            // TODO(BMR-CUSTOM): PunishingSlice: custom OnMapEffect()
            // TODO(BMR-CUSTOM): PillarPierceAOE: custom overrides on 'SimpleAOEs'
            ActivatePersistentComponent(new StackWithCastComponent(this, 25180u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25179u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25375u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25181u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25182u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D042LadonLordModule : EncounterModule
    {
        public D042LadonLordModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 48f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D04KtisisHyperboreia/D042LadonLord.cs
            // TODO(BMR-CUSTOM): PyricBreath: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new StackWithCastComponent(this, 25742u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25745u, HazardShape.Cross, 50f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25741u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25743u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
