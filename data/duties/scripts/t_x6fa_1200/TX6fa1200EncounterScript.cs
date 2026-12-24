using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.TX6fa1200;

/// <summary>
/// Generated from BossModReborn CFC 995 for duty 't_x6fa_1200' (Territory 1200).
/// </summary>
public sealed class TX6fa1200EncounterScript : MultiBossEncounterScript
{
    public const string Key = "t_x6fa_1200";
    public const uint MapTerritoryId = 1200u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public TX6fa1200EncounterScript()
    {
        RegisterBoss(new T02ZoraalJaModule(), [0x42A9u]);
        RegisterBoss(new T02ZoraalJaP2Module(), [0x42B4u]);
    }

    private sealed class T02ZoraalJaModule : EncounterModule
    {
        public T02ZoraalJaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Trial/T02ZoraalJa/T02ZoraalJa.cs
            // TODO(BMR-CUSTOM): T02ZoraalJa: custom Raw.Update in 'T02ZoraalJaStates'
            // TODO(BMR-CUSTOM): DoubleEdgedSwords: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 38184u, HazardShape.Rect, 20f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37712u, HazardShape.Rect, 20f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37709u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 37715u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 37707u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 37744u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 37708u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class T02ZoraalJaP2Module : EncounterModule
    {
        public T02ZoraalJaP2Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Trial/T02ZoraalJa/T02ZoraalJaP2.cs
            // TODO(BMR-CUSTOM): T02ZoraalJaP2: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): HalfCircuitRect: untranslated component 'HalfRect'
            // TODO(BMR-CUSTOM): HalfFull: untranslated component 'HalfRect'
            // TODO(BMR-CUSTOM): ForgedTrack: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ChasmOfVollok: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): DawnOfAnAgeArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 37750u, lengthYalms: 100f, halfWidthYalms: 2.5f, durationSec: 5.4f, castActionId: 35567u));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 376u, 6f, durationSec: 5.1f, clearActionId: 37752u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37735u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37743u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37734u, HazardShape.Donut, 30f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 37742u, HazardShape.Donut, 30f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 37754u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 37716u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 37718u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
