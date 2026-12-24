using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DR2d21066;

/// <summary>
/// Generated from BossModReborn CFC 34 for duty 'd_r2d2_1066' (Territory 1066).
/// </summary>
public sealed class DR2d21066EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_r2d2_1066";
    public const uint MapTerritoryId = 1066u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DR2d21066EncounterScript()
    {
        RegisterBoss(new D041SerAdelphelModule(), [0x1051u]);
        RegisterBoss(new D042SerGrinnauxModule(), [0x1054u]);
        RegisterBoss(new D043SerCharibertModule(), [0x1056u]);
    }

    private sealed class D041SerAdelphelModule : EncounterModule
    {
        public D041SerAdelphelModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, -100f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D04TheVault/D041SerAdelphel.cs
            // TODO(BMR-CUSTOM): ShiningBlade: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): BrightSphere: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1099u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 4131u, iconId: 32u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CleaveComponent(this, 4125u, HazardShape.Cone, 10.2f, 0.785f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 4126u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 4127u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D042SerGrinnauxModule : EncounterModule
    {
        public D042SerGrinnauxModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D04TheVault/D042SerGrinnaux.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4134u, HazardShape.Rect, 47.2f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4139u, HazardShape.DonutSector, 17.5f, 1.571f, 12.5f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4138u, HazardShape.DonutSector, 12.5f, 1.571f, 7.5f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4137u, HazardShape.DonutSector, 7.5f, 1.571f, 2.5f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1135u, HazardShape.Rect, 30.5f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 4135u, 20f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 7f, entityDataId: 4181u, dropActionId: 0u));
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 2003393u, dropActionId: 4140u));
            ActivatePersistentComponent(new CleaveComponent(this, 4133u, HazardShape.Cone, 6.5f, 0.785f));
            ActivatePersistentComponent(new CleaveComponent(this, 2188u, HazardShape.Cone, 10.2f, 0.785f));
        }
    }

    private sealed class D043SerCharibertModule : EncounterModule
    {
        public D043SerCharibertModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 4.1f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D04TheVault/D043SerCharibert.cs
            ActivatePersistentComponent(new VoidzoneComponent(this, 2f, entityDataId: 0u, dropActionId: 0u));
            ActivatePersistentComponent(new VoidzoneComponent(this, 2f, entityDataId: 0u, dropActionId: 0u));
            ActivatePersistentComponent(new TetherComponent(this, 9u, TetherMechanicKind.Chains, distanceYalms: 20f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4146u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4152u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4153u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 4149u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
