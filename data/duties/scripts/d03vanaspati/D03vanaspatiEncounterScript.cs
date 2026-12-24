using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D03vanaspati;

/// <summary>
/// Generated from BossModReborn CFC 789 for duty 'd03vanaspati' (Territory 970).
/// </summary>
public sealed class D03vanaspatiEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d03vanaspati";
    public const uint MapTerritoryId = 970u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D03vanaspatiEncounterScript()
    {
        RegisterBoss(new D031SnatcherModule(), [0x33E8u]);
        RegisterBoss(new D032WreckerModule(), [0x33E9u]);
        RegisterBoss(new D033SvarbhanuModule(), [0x33EBu]);
    }

    private sealed class D031SnatcherModule : EncounterModule
    {
        public D031SnatcherModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D03Vanaspati/D031Snatcher.cs
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 25142u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25138u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new MisdirectionComponent(this, 25143u));
            ActivatePersistentComponent(new CleaveComponent(this, 25139u, HazardShape.Circle, 5f, 0f));
            ActivatePersistentComponent(new CleaveComponent(this, 25140u, HazardShape.Circle, 5f, 0f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25141u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25144u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D032WreckerModule : EncounterModule
    {
        public D032WreckerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D03Vanaspati/D032Wrecker.cs
            // TODO(BMR-CUSTOM): D032Wrecker: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): AetherSprayWaterKB: custom AddAIHints()
            // TODO(BMR-CUSTOM): QueerBubble: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new StackWithCastComponent(this, 27851u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new KnockbackComponent(this, 25148u, 13f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25153u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25154u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25148u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25147u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D033SvarbhanuModule : EncounterModule
    {
        public D033SvarbhanuModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(300f, -157f), 24.5f, 24.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D03Vanaspati/D033Svarbhanu.cs
            // TODO(BMR-CUSTOM): D033Svarbhanu: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): CosmicKissKnockback: custom AddAIHints()
            // TODO(BMR-CUSTOM): CosmicKissRect: custom OnMapEffect()
            // TODO(BMR-CUSTOM): ChaoticUndercurrent: custom OnMapEffect()
            // TODO(BMR-CUSTOM): ChaoticUndercurrent: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new KnockbackComponent(this, 25169u, 13f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25167u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 25168u, 6f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25171u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25170u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25169u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
