using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.T02multiads;

/// <summary>
/// Generated from BossModReborn CFC 94 for duty 't02multiads' (Territory 242).
/// </summary>
public sealed class T02multiadsEncounterScript : MultiBossEncounterScript
{
    public const string Key = "t02multiads";
    public const uint MapTerritoryId = 242u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public T02multiadsEncounterScript()
    {
        RegisterBoss(new T02ADSModule(), [0x7D9u]);
        RegisterBoss(new T02QuarantineNodeModule(), [0x7DAu]);
        RegisterBoss(new T02AttackNodeModule(), [0x7DBu]);
        RegisterBoss(new T02SanitaryNodeModule(), [0x7DCu]);
        RegisterBoss(new T02MonitoringNodeModule(), [0x7DDu]);
        RegisterBoss(new T02DefenseNodeModule(), [0x7DEu]);
        RegisterBoss(new T02DisposalNodeModule(), [0x7DFu]);
    }

    private sealed class T02ADSModule : EncounterModule
    {
        public T02ADSModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 77f), 18f, 13f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Raid/T02MultiADS/T02MultiADS.cs
            // TODO(BMR-CUSTOM): T02AI: custom AddAIHints()
            // TODO(BMR-CUSTOM): AllaganRot: custom AddAIHints()
            // TODO(BMR-CUSTOM): CleaveADS: untranslated component 'CleaveCommon'
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2000680u, dropActionId: 1220u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1223u, HazardShape.DonutSector, 15.5f, 2.356f, 10.5f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1222u, HazardShape.DonutSector, 10.5f, 2.356f, 5.5f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1343u, HazardShape.Cone, 5.5f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 675u, HazardShape.Rect, 35.5f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1227u, HazardShape.Rect, 32.3f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1217u, HazardShape.Circle, 8.3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 1216u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class T02QuarantineNodeModule : EncounterModule
    {
        public T02QuarantineNodeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 112f), 14f, 13f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Raid/T02MultiADS/T02MultiADS.cs
            // TODO(BMR-CUSTOM): T02AI: custom AddAIHints()
            // TODO(BMR-CUSTOM): AllaganRot: custom AddAIHints()
            // TODO(BMR-CUSTOM): CleaveNode: untranslated component 'CleaveCommon'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1217u, HazardShape.Circle, 8.3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 1216u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class T02AttackNodeModule : EncounterModule
    {
        public T02AttackNodeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-44f, 94f), 17f, 17f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Raid/T02MultiADS/T02MultiADS.cs
            // TODO(BMR-CUSTOM): T02AI: custom AddAIHints()
            // TODO(BMR-CUSTOM): CleaveNode: untranslated component 'CleaveCommon'
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2000680u, dropActionId: 1220u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1217u, HazardShape.Circle, 8.3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 1216u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class T02SanitaryNodeModule : EncounterModule
    {
        public T02SanitaryNodeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-43f, 52f), 18f, 15f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Raid/T02MultiADS/T02MultiADS.cs
            // TODO(BMR-CUSTOM): T02AI: custom AddAIHints()
            // TODO(BMR-CUSTOM): CleaveNode: untranslated component 'CleaveCommon'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1223u, HazardShape.DonutSector, 15.5f, 2.356f, 10.5f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1222u, HazardShape.DonutSector, 10.5f, 2.356f, 5.5f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1343u, HazardShape.Cone, 5.5f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1217u, HazardShape.Circle, 8.3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 1216u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class T02MonitoringNodeModule : EncounterModule
    {
        public T02MonitoringNodeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 39f), 17f, 15f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Raid/T02MultiADS/T02MultiADS.cs
            // TODO(BMR-CUSTOM): T02AI: custom AddAIHints()
            // TODO(BMR-CUSTOM): CleaveNode: untranslated component 'CleaveCommon'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1217u, HazardShape.Circle, 8.3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 1216u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class T02DefenseNodeModule : EncounterModule
    {
        public T02DefenseNodeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(46f, 52f), 17f, 14f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Raid/T02MultiADS/T02MultiADS.cs
            // TODO(BMR-CUSTOM): T02AI: custom AddAIHints()
            // TODO(BMR-CUSTOM): CleaveNode: untranslated component 'CleaveCommon'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1217u, HazardShape.Circle, 8.3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 1216u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class T02DisposalNodeModule : EncounterModule
    {
        public T02DisposalNodeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(41f, 94f), 14f, 20f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Raid/T02MultiADS/T02MultiADS.cs
            // TODO(BMR-CUSTOM): T02AI: custom AddAIHints()
            // TODO(BMR-CUSTOM): CleaveNode: untranslated component 'CleaveCommon'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 675u, HazardShape.Rect, 35.5f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1217u, HazardShape.Circle, 8.3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 1216u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }
}
