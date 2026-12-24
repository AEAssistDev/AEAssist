using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D14praetorium;

/// <summary>
/// Generated from BossModReborn CFC 16 for duty 'd14praetorium' (Territory 1044).
/// </summary>
public sealed class D14praetoriumEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d14praetorium";
    public const uint MapTerritoryId = 1044u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D14praetoriumEncounterScript()
    {
        RegisterBoss(new D141ColossusModule(), [0x3872u]);
        RegisterBoss(new D142NeroModule(), [0x3873u]);
        RegisterBoss(new D143GaiusModule(), [0x3875u]);
    }

    private sealed class D141ColossusModule : EncounterModule
    {
        public D141ColossusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D14Praetorium/D141Colossus.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28473u, HazardShape.Cone, 25f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 28472u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28470u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28469u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28474u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D142NeroModule : EncounterModule
    {
        public D142NeroModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D14Praetorium/D142Nero.cs
            // TODO(BMR-CUSTOM): D142Nero: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D142Nero: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): AugmentedSuffering: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            // TODO(BMR-CUSTOM): ArenaChange: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28481u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28478u, HazardShape.Cone, 45f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 28477u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new KnockbackComponent(this, 28476u, 12f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28482u, HazardShape.Cone, 7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28483u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D143GaiusModule : EncounterModule
    {
        public D143GaiusModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-562f, 220f), 14.5f, 19.5f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D14Praetorium/D143Gaius.cs
            // TODO(BMR-CUSTOM): AddEnrage: custom Update()
            // TODO(BMR-CUSTOM): TerminusEst: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29052u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 28493u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 28492u, 5f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28494u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28495u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
