using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DS1d21041;

/// <summary>
/// Generated from BossModReborn CFC 8 for duty 'd_s1d2_1041' (Territory 1041).
/// </summary>
public sealed class DS1d21041EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_s1d2_1041";
    public const uint MapTerritoryId = 1041u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DS1d21041EncounterScript()
    {
        RegisterBoss(new D074AiatarModule(), [0x38C5u]);
        RegisterBoss(new D071GreatYellowPelicanModule(), [0x1A7u]);
        RegisterBoss(new D072InfernoDrakeModule(), [0x3DEu]);
        RegisterBoss(new D120HellbenderModule(), [0x1ABu]);
    }

    private sealed class D074AiatarModule : EncounterModule
    {
        public D074AiatarModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D07Brayflox/D074Aiatar.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28660u, HazardShape.Rect, 30f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28658u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28657u, HazardShape.Circle, 2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28659u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D071GreatYellowPelicanModule : EncounterModule
    {
        public D071GreatYellowPelicanModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D07Brayflox/D071GreatYellowPelican.cs
            // TODO(BMR-CUSTOM): D071GreatYellowPelican: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 505u, HazardShape.Cone, 7.2f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 508u, HazardShape.Cone, 7.2f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 506u, HazardShape.Cone, 9.2f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D072InfernoDrakeModule : EncounterModule
    {
        public D072InfernoDrakeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D07Brayflox/D072InfernoDrake.cs
            // TODO(BMR-CUSTOM): D072InfernoDrake: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 985u, HazardShape.Cone, 8.2f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 984u, HazardShape.Cone, 8.6f, 1.047f));
        }
    }

    private sealed class D120HellbenderModule : EncounterModule
    {
        public D120HellbenderModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D07Brayflox/D073Hellbender.cs
            // TODO(BMR-CUSTOM): D120Hellbender: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Touchdown: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): PlayerBound: custom 'BossComponent' subclass
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29618u, HazardShape.Rect, 30f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 448u, HazardShape.Cone, 8f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 982u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 980u, HazardShape.Circle, 6f, 0f));
        }
    }
}
