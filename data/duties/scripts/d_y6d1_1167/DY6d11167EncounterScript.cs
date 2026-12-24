using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DY6d11167;

/// <summary>
/// Generated from BossModReborn CFC 826 for duty 'd_y6d1_1167' (Territory 1167).
/// </summary>
public sealed class DY6d11167EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_y6d1_1167";
    public const uint MapTerritoryId = 1167u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DY6d11167EncounterScript()
    {
        RegisterBoss(new D013ApollyonModule(), [0x4165u]);
        RegisterBoss(new D012DrowsieModule(), [0x4195u]);
        RegisterBoss(new D011PrimePunutiyModule(), [0x4190u]);
    }

    private sealed class D013ApollyonModule : EncounterModule
    {
        public D013ApollyonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-107f, 265f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D01Ihuykatumu/D013Apollyon.cs
            // TODO(BMR-CUSTOM): D013Apollyon: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): CuttingWind: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new VoidzoneComponent(this, 4.5f, entityDataId: 16748u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36355u, HazardShape.Rect, 40f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36358u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 36357u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36353u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36351u, HazardShape.Cone, 40f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 2013729u, dropActionId: 36349u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36350u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36340u, HazardShape.Rect, 50f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36346u, HazardShape.Rect, 50f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36341u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 36347u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D012DrowsieModule : EncounterModule
    {
        public D012DrowsieModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(80f, 53f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D01Ihuykatumu/D012Drowsie.cs
            // TODO(BMR-CUSTOM): D012Drowsie: dynamic Arena.Bounds changes
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36485u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36522u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36475u, HazardShape.Cone, 60f, 1.309f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36482u, HazardShape.Rect, 40f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36479u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36478u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 39132u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D011PrimePunutiyModule : EncounterModule
    {
        public D011PrimePunutiyModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(35f, -95f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D01Ihuykatumu/D011PrimePunutiy.cs
            // TODO(BMR-CUSTOM): ShoreShaker: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): BuryDecay: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): HydrowaveBait: custom AddAIHints()
            // TODO(BMR-CUSTOM): Inhale: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36513u, 6f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 36508u, 14f));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 60f, 0.262f, actionId: 36512u, iconId: 0u, tetherId: 17u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36493u, HazardShape.Cone, 60f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36494u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 36492u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
