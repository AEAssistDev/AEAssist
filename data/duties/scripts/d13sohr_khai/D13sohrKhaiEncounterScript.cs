using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D13sohrKhai;

/// <summary>
/// Generated from BossModReborn CFC 171 for duty 'd13sohr_khai' (Territory 1112).
/// </summary>
public sealed class D13sohrKhaiEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d13sohr_khai";
    public const uint MapTerritoryId = 1112u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D13sohrKhaiEncounterScript()
    {
        RegisterBoss(new D130CloudGardenerModule(), [0x1604u]);
        RegisterBoss(new D131ChieftainMoglinModule(), [0x15FBu]);
        RegisterBoss(new D130KargasModule(), [0x160Eu]);
        RegisterBoss(new D132PoqhirajModule(), [0x155Cu]);
        RegisterBoss(new D130BlizzardDragonModule(), [0x1612u]);
        RegisterBoss(new D133HraesvelgrModule(), [0x3D17u]);
    }

    private sealed class D130CloudGardenerModule : EncounterModule
    {
        public D130CloudGardenerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D13SohrKhai/D0130CloudGardener.cs
            // TODO(BMR-CUSTOM): D130CloudGardener: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new CleaveComponent(this, 1911u, HazardShape.Cone, 10.9f, 1.047f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6236u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6237u, HazardShape.Rect, 18f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4700u, HazardShape.Cone, 9f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D131ChieftainMoglinModule : EncounterModule
    {
        public D131ChieftainMoglinModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D13SohrKhai/D131ChieftainMoglin.cs
            // TODO(BMR-CUSTOM): D131ChieftainMoglin: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): PomPraise: custom Update()
            // TODO(BMR-CUSTOM): PomPraise: custom AddAIHints()
            // TODO(BMR-CUSTOM): ThousandKuponzeCharge: custom AddAIHints()
            // TODO(BMR-CUSTOM): PomBom: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4425u, HazardShape.Circle, 6.9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4428u, HazardShape.Circle, 20.9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4429u, HazardShape.Cone, 20.9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 6019u, HazardShape.Cone, 9.8f, 1.047f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 6020u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D130KargasModule : EncounterModule
    {
        public D130KargasModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D13SohrKhai/D0130Kargas.cs
            // TODO(BMR-CUSTOM): D130Kargas: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 2478u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 6107u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D132PoqhirajModule : EncounterModule
    {
        public D132PoqhirajModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(400f, 104.166f), 4.5f, 19.75f, 0f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D13SohrKhai/D132Poqhiraj.cs
            // TODO(BMR-CUSTOM): RearHoof: custom Update()
            // TODO(BMR-CUSTOM): LightningBolt: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): CloudCall: custom AddAIHints()
            // TODO(BMR-CUSTOM): BurningBright: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChanges: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): GallopKBHint: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): GallopKB: untranslated component 'GenericKnockback'
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 28.5f, 3f, actionId: 6011u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6240u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5778u, HazardShape.Rect, 40.5f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D130BlizzardDragonModule : EncounterModule
    {
        public D130BlizzardDragonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D13SohrKhai/D0130BlizzardDragon.cs
            // TODO(BMR-CUSTOM): D130BlizzardDragon: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): D130BlizzardDragon: custom Raw.Update in 'D130BlizzardDragonStates'
            // TODO(BMR-CUSTOM): Touchdown: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): BridgeCreation: custom 'BossComponent' subclass
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4794u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4724u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6241u, HazardShape.Rect, 53f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D133HraesvelgrModule : EncounterModule
    {
        public D133HraesvelgrModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D13SohrKhai/D133Hraesvelgr.cs
            // TODO(BMR-CUSTOM): ThinIce: untranslated component 'ThinIce'
            // TODO(BMR-CUSTOM): HolyOrb: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): AkhMorn: untranslated component 'UniformStackSpread'
            // TODO(BMR-CUSTOM): FrigidDive: untranslated component 'Dive'
            // TODO(BMR-CUSTOM): HallowedDive: untranslated component 'Dive'
            // TODO(BMR-CUSTOM): HallowedWings2: untranslated component 'HallowedWings'
            // TODO(BMR-CUSTOM): HallowedWings1: untranslated component 'HallowedWings'
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 311u, 6f, durationSec: 6f, clearActionId: 32139u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32135u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 32128u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 32127u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 32141u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
