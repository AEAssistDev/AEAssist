using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D15xelphatol;

/// <summary>
/// Generated from BossModReborn CFC 182 for duty 'd15xelphatol' (Territory 1113).
/// </summary>
public sealed class D15xelphatolEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d15xelphatol";
    public const uint MapTerritoryId = 1113u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D15xelphatolEncounterScript()
    {
        RegisterBoss(new D150ChasmHarpeiaModule(), [0x17AFu]);
        RegisterBoss(new D151NuzalHuelocModule(), [0x179Bu]);
        RegisterBoss(new D150SiegeGobbueModule(), [0x17B5u]);
        RegisterBoss(new D150XelphatolSwiftbeakModule(), [0x17BAu]);
        RegisterBoss(new D150XelphatolSkycallerModule(), [0x17B8u]);
        RegisterBoss(new D152DotoliCilocModule(), [0x179Fu]);
        RegisterBoss(new D153TozolHuatotlModule(), [0x17A2u]);
    }

    private sealed class D150ChasmHarpeiaModule : EncounterModule
    {
        public D150ChasmHarpeiaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D15Xelphatol/D150ChasmHarpeia.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1006u, HazardShape.Circle, 10.32f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 2478u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6852u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1656u, HazardShape.Cone, 8.16f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D151NuzalHuelocModule : EncounterModule
    {
        public D151NuzalHuelocModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D15Xelphatol/D151NuzalHueloc.cs
            // TODO(BMR-CUSTOM): D151NuzalHueloc: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): HotBlast: custom Update()
            // TODO(BMR-CUSTOM): Airstone: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): Invincibility: untranslated component 'InvincibleStatus'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6599u, HazardShape.Rect, 61.5f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D150SiegeGobbueModule : EncounterModule
    {
        public D150SiegeGobbueModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D15Xelphatol/D150SiegeGobbue.cs
            // TODO(BMR-CUSTOM): ArenaChange: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 720u, HazardShape.Cone, 7.08f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6625u, HazardShape.Cone, 20.85f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 6625u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class D150XelphatolSwiftbeakModule : EncounterModule
    {
        public D150XelphatolSwiftbeakModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D15Xelphatol/D150XelphatolSwiftbeak.cs
            // TODO(BMR-CUSTOM): D150XelphatolSwiftbeak: non-trivial state machine 'D150XelphatolSwiftbeakStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6627u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 720u, HazardShape.Cone, 7.08f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D150XelphatolSkycallerModule : EncounterModule
    {
        public D150XelphatolSkycallerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D15Xelphatol/D150XelphatolSkycaller.cs
            // TODO(BMR-CUSTOM): D150XelphatolSkycaller: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6627u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6628u, HazardShape.Rect, 41.8f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 6413u, 6f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 6629u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 6629u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 6413u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class D152DotoliCilocModule : EncounterModule
    {
        public D152DotoliCilocModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D15Xelphatol/D152DotoliCiloc.cs
            // TODO(BMR-CUSTOM): D152DotoliCiloc: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): OnHighHint: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): OnHigh: untranslated component 'GenericKnockback'
            // TODO(BMR-CUSTOM): OnLowHaste: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom Update()
            ActivatePersistentComponent(new CleaveComponent(this, 6609u, HazardShape.Cone, 10.98f, 1.047f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6606u, HazardShape.Cone, 10.98f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32557u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 6048u, dropActionId: 0u));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 139u, 6f, durationSec: 5.1f, clearActionId: 32556u));
        }
    }

    private sealed class D153TozolHuatotlModule : EncounterModule
    {
        public D153TozolHuatotlModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(317.8f, -416.19f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D15Xelphatol/D153TozolHuatotl.cs
            // TODO(BMR-CUSTOM): D153TozolHuatotl: dynamic Arena.Bounds changes
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6620u, HazardShape.Cone, 32.89f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6621u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6619u, HazardShape.Donut, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithIconComponent(this, 62u, 6617u, 5f, durationSec: 5.5f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 6618u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 6612u, HazardShape.Rect, 43f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 6613u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 6622u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
