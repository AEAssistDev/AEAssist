using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D12aurumVale;

/// <summary>
/// Generated from BossModReborn CFC 5 for duty 'd12aurum_vale' (Territory 1331).
/// </summary>
public sealed class D12aurumValeEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d12aurum_vale";
    public const uint MapTerritoryId = 1331u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D12aurumValeEncounterScript()
    {
        RegisterBoss(new D121LocksmithModule(), [0x4B0Cu]);
        RegisterBoss(new D122CoincounterModule(), [0x4B0Du]);
        RegisterBoss(new D123MisersMistressModule(), [0x4B0Eu]);
    }

    private sealed class D121LocksmithModule : EncounterModule
    {
        public D121LocksmithModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D12AurumVale/D121Locksmith.cs
            // TODO(BMR-CUSTOM): MorbolFruit: custom AddAIHints()
            // TODO(BMR-CUSTOM): MorbolFruit: InteractWithTarget
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45741u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 45742u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D122CoincounterModule : EncounterModule
    {
        public D122CoincounterModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D12AurumVale/D122Coincounter.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45747u, HazardShape.DonutSector, 19f, 2.356f, 8f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45743u, HazardShape.Rect, 21f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45746u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45745u, HazardShape.Cone, 10f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45744u, HazardShape.Cone, 10f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 3779u, Severity = 4, HintCode = "cleanse" },
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 3463u, Severity = 4, HintCode = "cleanse" },
            ]));
        }
    }

    private sealed class D123MisersMistressModule : EncounterModule
    {
        public D123MisersMistressModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D12AurumVale/D123MisersMistress.cs
            // TODO(BMR-CUSTOM): D123MisersMistress: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): MorbolFruit: custom AddAIHints()
            // TODO(BMR-CUSTOM): MorbolFruit: InteractWithTarget
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45996u, HazardShape.Cone, 15.85f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 45997u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 45998u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
