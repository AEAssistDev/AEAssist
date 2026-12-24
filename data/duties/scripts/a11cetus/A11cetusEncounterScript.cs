using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.A11cetus;

/// <summary>
/// Generated from BossModReborn CFC 120 for duty 'a11cetus' (Territory 508).
/// </summary>
public sealed class A11cetusEncounterScript : MultiBossEncounterScript
{
    public const string Key = "a11cetus";
    public const uint MapTerritoryId = 508u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public A11cetusEncounterScript()
    {
        RegisterBoss(new A11CetusModule(), [0x13F7u]);
        RegisterBoss(new A12IrminsulSawtoothModule(), [0x13F1u]);
        RegisterBoss(new A13CuchulainnModule(), [0x1413u]);
        RegisterBoss(new A14EchidnaModule(), [0x13F3u]);
    }

    private sealed class A11CetusModule : EncounterModule
    {
        public A11CetusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-288f, 0f), 30f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Alliance/A11Cetus/A11Cetus.cs
            // TODO(BMR-CUSTOM): A11Cetus: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): HydrosphereTether: custom Update()
            // TODO(BMR-CUSTOM): HydrobombAOE: custom Update()
            // TODO(BMR-CUSTOM): HydrobombBait: custom Update()
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x13FAu, 0xEEEu, 0x13F8u, 0x13F9u], priority: 10));
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 2006589u, dropActionId: 0u));
            ActivatePersistentComponent(new CleaveComponent(this, 5155u, HazardShape.Rect, 30f, 3f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5166u, HazardShape.Rect, 20f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new KnockbackComponent(this, 5160u, 18f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5160u, HazardShape.Circle, 14f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5161u, HazardShape.Donut, 60f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5158u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5156u, HazardShape.Cone, 25f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 5159u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class A12IrminsulSawtoothModule : EncounterModule
    {
        public A12IrminsulSawtoothModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 130f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Alliance/A12IrminsulSawtooth/A12IrminsulSawtooth.cs
            // TODO(BMR-CUSTOM): A12IrminsulSawtooth: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): A12IrminsulSawtooth: custom Raw.Update in 'A12IrminsulSawtoothStates'
            // TODO(BMR-CUSTOM): ResistanceHint: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): MucusSpray: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): MucusBombTether: custom Update()
            // TODO(BMR-CUSTOM): MucusBombTether: custom AddAIHints()
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x13F2u], priority: 10));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 60u, 12f, durationSec: 3.7f, clearActionId: 5205u));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 5213u, 70f, [0x13F1u], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5172u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 5207u, HazardShape.Cone, 12f, 1.047f));
            ActivatePersistentComponent(new KnockbackComponent(this, 5209u, 10f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5209u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5208u, HazardShape.Cone, 28f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 5212u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class A13CuchulainnModule : EncounterModule
    {
        public A13CuchulainnModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(288f, 138.5f), 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Alliance/A13Cuchulainn/A13Cuchulainn.cs
            // TODO(BMR-CUSTOM): A13Cuchulainn: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): BlackPhlegm: custom Update()
            // TODO(BMR-CUSTOM): BlackPhlegm: custom AddAIHints()
            // TODO(BMR-CUSTOM): BileBelow: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Devour: custom Update()
            // TODO(BMR-CUSTOM): CorrosiveBile: custom Update()
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x1414u, 0x1416u, 0x1417u], priority: 10));
            ActivatePersistentComponent(new VoidzoneComponent(this, 8f, entityDataId: 2006604u, dropActionId: 5177u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5184u, HazardShape.Cone, 36.875f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5179u, HazardShape.Rect, 32.5f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 5182u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 5188u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class A14EchidnaModule : EncounterModule
    {
        public A14EchidnaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(288f, -126f), 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Alliance/A14Echidna/A14Echidna.cs
            // TODO(BMR-CUSTOM): A14Echidna: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): SplitTether: custom Update()
            // TODO(BMR-CUSTOM): Gehenna: untranslated component 'RaidwideInstant'
            // TODO(BMR-CUSTOM): DemonicDescent: custom overrides on 'StackWithIcon'
            // TODO(BMR-CUSTOM): SickleSlash2: untranslated component 'SickleSlash'
            // TODO(BMR-CUSTOM): SickleSlash1: untranslated component 'SickleSlash'
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x13F6u, 0x13F4u, 0x1464u, 0x13F5u], priority: 10));
            ActivatePersistentComponent(new CleaveComponent(this, 5148u, HazardShape.Cone, 14f, 1.047f));
            ActivatePersistentComponent(new StackWithIconComponent(this, 63u, 5146u, 10f, durationSec: 5.1f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5150u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5149u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5195u, HazardShape.Rect, 62f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5147u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 5374u, invertLookAt: false));
            ActivatePersistentComponent(new Gaze(this, 5154u, invertLookAt: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 5144u, 5f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5144u, HazardShape.Circle, 14f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 5153u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
