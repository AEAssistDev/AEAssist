using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D12aetherfont;

/// <summary>
/// Generated from BossModReborn CFC 822 for duty 'd12aetherfont' (Territory 1126).
/// </summary>
public sealed class D12aetherfontEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d12aetherfont";
    public const uint MapTerritoryId = 1126u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D12aetherfontEncounterScript()
    {
        RegisterBoss(new D120HaamOtodusModule(), [0x3EC7u]);
        RegisterBoss(new D120HaamHalonidModule(), [0x3EC9u]);
        RegisterBoss(new D121LyngbakrModule(), [0x3EEBu]);
        RegisterBoss(new D120HaamTrollModule(), [0x3ECBu]);
        RegisterBoss(new D120HaamCrystalModule(), [0x3ECDu]);
        RegisterBoss(new D122ArkasModule(), [0x3EEAu]);
        RegisterBoss(new D120HaamForlornModule(), [0x3ED1u]);
        RegisterBoss(new D123OctomammothModule(), [0x3EAAu]);
    }

    private sealed class D120HaamOtodusModule : EncounterModule
    {
        public D120HaamOtodusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D12Aetherfont/D120HaamOtodus.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33991u, HazardShape.Cone, 16f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33992u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D120HaamHalonidModule : EncounterModule
    {
        public D120HaamHalonidModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D12Aetherfont/D120HaamHalonid.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33991u, HazardShape.Cone, 16f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D121LyngbakrModule : EncounterModule
    {
        public D121LyngbakrModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D12Aetherfont/D121Lyngbakr.cs
            // TODO(BMR-CUSTOM): ExplosiveResonantFrequency: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 33342u, 5f));
            ActivatePersistentComponent(new StackWithCastComponent(this, 33343u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33344u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33338u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33335u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 33345u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D120HaamTrollModule : EncounterModule
    {
        public D120HaamTrollModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D12Aetherfont/D120HaamTroll.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33994u, HazardShape.Cone, 11f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D120HaamCrystalModule : EncounterModule
    {
        public D120HaamCrystalModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D12Aetherfont/D120HaamCrystal.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33993u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33995u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D122ArkasModule : EncounterModule
    {
        public D122ArkasModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D12Aetherfont/D122Arkas.cs
            // TODO(BMR-CUSTOM): D122Arkas: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): ForkedFissures: custom OnMapEffect()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33365u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33367u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33360u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34713u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34321u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34714u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33362u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33363u, HazardShape.Rect, 30f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithIconComponent(this, 161u, 34712u, 6f, durationSec: 5.2f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 34605u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33364u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33615u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 33368u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D120HaamForlornModule : EncounterModule
    {
        public D120HaamForlornModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D12Aetherfont/D120HaamForlorn.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33996u, HazardShape.Rect, 12f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D123OctomammothModule : EncounterModule
    {
        public D123OctomammothModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D12Aetherfont/D123Octomammoth.cs
            // TODO(BMR-CUSTOM): D123Octomammoth: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33353u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33351u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33354u, HazardShape.Cone, 35f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34551u, HazardShape.Cone, 35f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 34436u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33355u, HazardShape.Donut, 26f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33348u, HazardShape.Cone, 16f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33346u, HazardShape.Rect, 22f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33356u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
