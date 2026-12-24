using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D06deadEnds;

/// <summary>
/// Generated from BossModReborn CFC 792 for duty 'd06dead_ends' (Territory 973).
/// </summary>
public sealed class D06deadEndsEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d06dead_ends";
    public const uint MapTerritoryId = 973u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D06deadEndsEncounterScript()
    {
        RegisterBoss(new D061CausticGrebuloffModule(), [0x34C4u]);
        RegisterBoss(new D062PeacekeeperModule(), [0x34C6u]);
        RegisterBoss(new D063RalaModule(), [0x34C7u]);
    }

    private sealed class D061CausticGrebuloffModule : EncounterModule
    {
        public D061CausticGrebuloffModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D06DeadEnds/D061CausticGrebuloff.cs
            // TODO(BMR-CUSTOM): D061CausticGrebuloff: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): CertainSolitude: custom Update()
            // TODO(BMR-CUSTOM): WaveOfNausea: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): NecroticFluidMist: custom OnMapEffect()
            // TODO(BMR-CUSTOM): NecroticFluidMist: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25918u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 25922u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 25924u, 6f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25916u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25920u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 2965u, Severity = 4, HintCode = "cleanse" },
            ]));
        }
    }

    private sealed class D062PeacekeeperModule : EncounterModule
    {
        public D062PeacekeeperModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D06DeadEnds/D062Peacekeeper.cs
            // TODO(BMR-CUSTOM): D062Peacekeeper: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): EclipsingExhaustKnockback: custom AddAIHints()
            // TODO(BMR-CUSTOM): DecimationArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new KnockbackComponent(this, 25931u, 11f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 46f, 5f, actionId: 25935u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28352u, HazardShape.Rect, 20f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25934u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25927u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 25928u, 6f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 28359u, 6f));
            ActivatePersistentComponent(new VoidzoneComponent(this, 9f, entityDataId: 2012663u, dropActionId: 28360u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25931u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25936u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D063RalaModule : EncounterModule
    {
        public D063RalaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Dungeon/D06DeadEnds/D063Rala.cs
            // TODO(BMR-CUSTOM): LovingEmbraceRight: untranslated component 'LovingEmbrace'
            // TODO(BMR-CUSTOM): LovingEmbraceLeft: untranslated component 'LovingEmbrace'
            // TODO(BMR-CUSTOM): Doom: custom 'BossComponent' subclass
            ActivatePersistentComponent(new StackWithCastComponent(this, 25946u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 25948u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25940u, HazardShape.Rect, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25951u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 25939u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 25950u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 25949u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
