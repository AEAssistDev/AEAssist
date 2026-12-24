using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.T01caduceus;

/// <summary>
/// Generated from BossModReborn CFC 93 for duty 't01caduceus' (Territory 241).
/// </summary>
public sealed class T01caduceusEncounterScript : MultiBossEncounterScript
{
    public const string Key = "t01caduceus";
    public const uint MapTerritoryId = 241u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public T01caduceusEncounterScript()
    {
        RegisterBoss(new T01ADSModule(), [0x887u]);
        RegisterBoss(new T01CaduceusModule(), [0x7D7u]);
    }

    private sealed class T01ADSModule : EncounterModule
    {
        public T01ADSModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-3f, 27f), 7f, 28f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Raid/T01Caduceus/T01ADS.cs
            // TODO(BMR-CUSTOM): T01ADS: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): HighVoltage: untranslated component 'CastHint'
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 2000680u, dropActionId: 1220u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1378u, HazardShape.Circle, 5.15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1450u, HazardShape.Rect, 32.3f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1448u, HazardShape.Circle, 8.3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class T01CaduceusModule : EncounterModule
    {
        public T01CaduceusModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-26f, -407f), 35f, 43f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Raid/T01Caduceus/T01Caduceus.cs
            // TODO(BMR-CUSTOM): T01Caduceus: non-trivial state machine 'T01CaduceusStates'
            // TODO(BMR-CUSTOM): T01Caduceus: custom Raw.Update in 'T01CaduceusStates'
            // TODO(BMR-CUSTOM): T01AI: custom AddAIHints()
            // TODO(BMR-CUSTOM): CloneMerge: custom Update()
            // TODO(BMR-CUSTOM): HoodSwing: custom overrides on 'Cleave'
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 2001137u, dropActionId: 1214u));
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 2001696u, dropActionId: 1210u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1209u, HazardShape.Cone, 9f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 1208u, HazardShape.Cone, 11f, 1.047f));
        }
    }
}
