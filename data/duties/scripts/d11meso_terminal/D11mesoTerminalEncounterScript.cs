using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D11mesoTerminal;

/// <summary>
/// Generated from BossModReborn CFC 1028 for duty 'd11meso_terminal' (Territory 1292).
/// </summary>
public sealed class D11mesoTerminalEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d11meso_terminal";
    public const uint MapTerritoryId = 1292u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D11mesoTerminalEncounterScript()
    {
        RegisterBoss(new D111ChirurgeonGeneralModule(), [0x488Fu]);
        RegisterBoss(new D112FourHeadsmenModule(), [0x4891u]);
        RegisterBoss(new D113ImmortalRemainsModule(), [0x48BEu]);
    }

    private sealed class D111ChirurgeonGeneralModule : EncounterModule
    {
        public D111ChirurgeonGeneralModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(270f, 12f), 21.5f, 21.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D11MesoTerminal/D111ChirurgeonGeneral.cs
            // TODO(BMR-CUSTOM): D111ChirurgeonGeneral: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): PungentAerosol: custom AddAIHints()
            // TODO(BMR-CUSTOM): SterileSphere: custom OnMapEffect()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new KnockbackComponent(this, 43807u, 24f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43802u, HazardShape.Rect, 40f, 32.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 2104u, Severity = 4, HintCode = "cleanse" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43799u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43798u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43807u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D112FourHeadsmenModule : EncounterModule
    {
        public D112FourHeadsmenModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D11MesoTerminal/D112FourHeadsmen.cs
            // TODO(BMR-CUSTOM): D112FourHeadsmen: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): D112FourHeadsmen: custom Raw.Update in 'D112FourHeadsmenStates'
            // TODO(BMR-CUSTOM): PealOfJudgment: custom AddAIHints()
            // TODO(BMR-CUSTOM): PealOfJudgment: TemporaryObstacles
            // TODO(BMR-CUSTOM): RelentlessTorment: custom Update()
            // TODO(BMR-CUSTOM): DismembermentExecutionWheelFlayingFlailChoppingBlock: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Prisons: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): CellBlock: custom OnMapEffect()
            // TODO(BMR-CUSTOM): CellBlock: custom AddAIHints()
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43589u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 44856u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 4594u, Severity = 4, HintCode = "cleanse" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43588u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43579u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D113ImmortalRemainsModule : EncounterModule
    {
        public D113ImmortalRemainsModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 0f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Dungeon/D11MesoTerminal/D113ImmortalRemains.cs
            // TODO(BMR-CUSTOM): Keraunography: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Turmoil: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Impression: custom AddAIHints()
            // TODO(BMR-CUSTOM): ImpressionKB: custom AddAIHints()
            // TODO(BMR-CUSTOM): ImpressionKB: custom Update()
            // TODO(BMR-CUSTOM): Bombardment: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43818u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 43818u, 11f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new LineStackComponent(this, 525u, 43822u, lengthYalms: 60f, halfWidthYalms: 3f, durationSec: 5.2f, castActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43810u, HazardShape.Rect, 45f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43824u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43825u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43819u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
