using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D09cuttersCry;

/// <summary>
/// Generated from BossModReborn CFC 12 for duty 'd09cutters_cry' (Territory 1303).
/// </summary>
public sealed class D09cuttersCryEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d09cutters_cry";
    public const uint MapTerritoryId = 1303u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D09cuttersCryEncounterScript()
    {
        RegisterBoss(new D091MyrmidonPrincessModule(), [0x48FBu]);
        RegisterBoss(new D092GiantTunnelWormModule(), [0x48FFu]);
        RegisterBoss(new D093ChimeraModule(), [0x4900u]);
    }

    private sealed class D091MyrmidonPrincessModule : EncounterModule
    {
        public D091MyrmidonPrincessModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D09CuttersCry/D091MyrmidonPrincess.cs
            // TODO(BMR-CUSTOM): D091MyrmidonPrincess: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44229u, HazardShape.Cone, 9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44227u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 44228u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class D092GiantTunnelWormModule : EncounterModule
    {
        public D092GiantTunnelWormModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D09CuttersCry/D092GiantTunnelWorm.cs
            // TODO(BMR-CUSTOM): SandPillarEarthbreak: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 270u, Severity = 4, HintCode = "cleanse" },
            ]));
        }
    }

    private sealed class D093ChimeraModule : EncounterModule
    {
        public D093ChimeraModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D09CuttersCry/D093Chimera.cs
            // TODO(BMR-CUSTOM): Cacophony: custom Update()
            // TODO(BMR-CUSTOM): Cacophony: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44245u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44238u, HazardShape.Donut, 30f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44237u, HazardShape.Circle, 9.7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44242u, HazardShape.Cone, 9.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44243u, HazardShape.Cone, 9.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 44241u, HazardShape.Cone, 9.7f, 1.047f));
        }
    }
}
