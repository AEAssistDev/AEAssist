using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D06alexandria;

/// <summary>
/// Generated from BossModReborn CFC 827 for duty 'd06alexandria' (Territory 1199).
/// </summary>
public sealed class D06alexandriaEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d06alexandria";
    public const uint MapTerritoryId = 1199u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D06alexandriaEncounterScript()
    {
        RegisterBoss(new D063EliminatorModule(), [0x41CEu]);
        RegisterBoss(new D061AntivirusXModule(), [0x4173u]);
        RegisterBoss(new D062AmalgamModule(), [0x416Au]);
    }

    private sealed class D063EliminatorModule : EncounterModule
    {
        public D063EliminatorModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-759f, -648f), 15.5f, 15.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D06Alexandria/D063Eliminator.cs
            // TODO(BMR-CUSTOM): D063Eliminator: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): LightOfSalvation: custom OnMapEffect()
            // TODO(BMR-CUSTOM): LightOfSalvation: custom AddAIHints()
            // TODO(BMR-CUSTOM): LightOfDevotion: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Impact: custom AddAIHints()
            // TODO(BMR-CUSTOM): Electray: custom AddAIHints()
            // TODO(BMR-CUSTOM): DisruptionArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 36780u, lengthYalms: 40f, halfWidthYalms: 3f, durationSec: 5f, castActionId: 36778u));
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 36787u, lengthYalms: 40f, halfWidthYalms: 3f, durationSec: 5.5f, castActionId: 36786u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36793u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 36794u, 15f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39239u, HazardShape.Rect, 50f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 39243u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39616u, HazardShape.Donut, 40f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39615u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39007u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39238u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39249u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39008u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36765u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D061AntivirusXModule : EncounterModule
    {
        public D061AntivirusXModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(852f, 823f), 22.5f, 17.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D06Alexandria/D061AntivirusX.cs
            // TODO(BMR-CUSTOM): D061AntivirusX: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Disinfection: custom AddAIHints()
            // TODO(BMR-CUSTOM): PathoCircuitCrossPurge: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ImmuneResponseArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 36385u, iconId: 344u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new StackWithIconComponent(this, 62u, 36386u, 6f, durationSec: 5.1f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36387u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D062AmalgamModule : EncounterModule
    {
        public D062AmalgamModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-533f, -373f), 23f, 23f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D06Alexandria/D062Amalgam.cs
            // TODO(BMR-CUSTOM): D062Amalgam: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): TernaryCharge: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): ElectrowaveArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new StackWithCastComponent(this, 36333u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36336u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36334u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39138u, HazardShape.Rect, 55f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 39136u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36331u, HazardShape.Rect, 90f, 12.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36330u, HazardShape.Rect, 90f, 12.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36327u, HazardShape.Rect, 90f, 7.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 36339u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36338u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36323u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
