using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D10stoneVigil;

/// <summary>
/// Generated from BossModReborn CFC 11 for duty 'd10stone_vigil' (Territory 1042).
/// </summary>
public sealed class D10stoneVigilEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d10stone_vigil";
    public const uint MapTerritoryId = 1042u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D10stoneVigilEncounterScript()
    {
        RegisterBoss(new D101ChudoYudoModule(), [0x5B5u]);
        RegisterBoss(new D102KoshcheiModule(), [0x38C7u]);
        RegisterBoss(new D103IsgebindModule(), [0x5AFu]);
    }

    private sealed class D101ChudoYudoModule : EncounterModule
    {
        public D101ChudoYudoModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D10StoneVigil/D101ChudoYudo.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 903u, HazardShape.Cone, 44.24f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 902u, HazardShape.Cone, 10.24f, 1.047f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 902u, HazardShape.Cone, 10.24f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D102KoshcheiModule : EncounterModule
    {
        public D102KoshcheiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D10StoneVigil/D102Koshchei.cs
            // TODO(BMR-CUSTOM): Typhoon: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29053u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28732u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D103IsgebindModule : EncounterModule
    {
        public D103IsgebindModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D10StoneVigil/D103Isgebind.cs
            // TODO(BMR-CUSTOM): Touchdown: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1026u, HazardShape.Rect, 48f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1024u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1023u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 1022u, HazardShape.Circle, 5f, 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1022u, HazardShape.Cone, 27f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 1025u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
