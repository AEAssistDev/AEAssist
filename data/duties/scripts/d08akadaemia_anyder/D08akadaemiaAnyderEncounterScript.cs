using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D08akadaemiaAnyder;

/// <summary>
/// Generated from BossModReborn CFC 661 for duty 'd08akadaemia_anyder' (Territory 841).
/// </summary>
public sealed class D08akadaemiaAnyderEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d08akadaemia_anyder";
    public const uint MapTerritoryId = 841u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D08akadaemiaAnyderEncounterScript()
    {
        RegisterBoss(new D081CladoselacheModule(), [0x27ABu]);
        RegisterBoss(new D082MorbolMarquisModule(), [0x249Eu]);
        RegisterBoss(new D083QuetzalcoatlModule(), [0x28DAu]);
    }

    private sealed class D081CladoselacheModule : EncounterModule
    {
        public D081CladoselacheModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D08AkadaemiaAnyder/D081Cladoselache.cs
            // TODO(BMR-CUSTOM): D081Cladoselache: custom Raw.Update in 'D081CladoselacheStates'
            ActivatePersistentComponent(new VoidzoneComponent(this, 8f, entityDataId: 2003103u, dropActionId: 0u));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 15877u, 8f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15880u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15882u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15883u, HazardShape.Cone, 50f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15881u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15876u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15878u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D082MorbolMarquisModule : EncounterModule
    {
        public D082MorbolMarquisModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D08AkadaemiaAnyder/D082MorbolMarquis.cs
            // TODO(BMR-CUSTOM): ExtensibleTendrilsPutridBreath: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LeashPutridBreath: untranslated component 'Leash'
            // TODO(BMR-CUSTOM): LeashSapShower: untranslated component 'Leash'
            // TODO(BMR-CUSTOM): BlossomArenaChanges: custom 'BossComponent' subclass
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 15893u, 8f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15895u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D083QuetzalcoatlModule : EncounterModule
    {
        public D083QuetzalcoatlModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D08AkadaemiaAnyder/D083Quetzalcoatl.cs
            // TODO(BMR-CUSTOM): ExpandingOrb: custom Update()
            // TODO(BMR-CUSTOM): OrbCollecting: custom AddAIHints()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 15899u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15900u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15903u, HazardShape.Donut, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15906u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 15907u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 15908u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
