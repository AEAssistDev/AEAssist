using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D18copperbellMinesHard;

/// <summary>
/// Generated from BossModReborn CFC 18 for duty 'd18copperbell_mines_hard' (Territory 349).
/// </summary>
public sealed class D18copperbellMinesHardEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d18copperbell_mines_hard";
    public const uint MapTerritoryId = 349u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D18copperbellMinesHardEncounterScript()
    {
        RegisterBoss(new D181HecatoncheirMastermindModule(), [0x947u]);
        RegisterBoss(new D182GogmagolemModule(), [0x94Du]);
        RegisterBoss(new D183OuranosModule(), [0x952u]);
    }

    private sealed class D181HecatoncheirMastermindModule : EncounterModule
    {
        public D181HecatoncheirMastermindModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D18CopperbellMinesHard/D181HecatoncheirMastermind.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 720u, HazardShape.Cone, 7.71f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1680u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1679u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 989u, HazardShape.Cone, 7.9f, 0.524f));
        }
    }

    private sealed class D182GogmagolemModule : EncounterModule
    {
        public D182GogmagolemModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D18CopperbellMinesHard/D182Gogmagolem.cs
            // TODO(BMR-CUSTOM): D182Gogmagolem: non-trivial state machine 'D182GogmagolemStates'
            // TODO(BMR-CUSTOM): D182Gogmagolem: custom Raw.Update in 'D182GogmagolemStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1693u, HazardShape.Circle, 6.6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1684u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1683u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1682u, HazardShape.Circle, 8.2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 399u, HazardShape.Cone, 6.6f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 1681u, HazardShape.Rect, 47.2f, 4f));
        }
    }

    private sealed class D183OuranosModule : EncounterModule
    {
        public D183OuranosModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D18CopperbellMinesHard/D183Ouranos.cs
            // TODO(BMR-CUSTOM): SandPillar: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1687u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1686u, HazardShape.Circle, 9.42f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 989u, HazardShape.Cone, 9.42f, 0.524f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 1688u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
