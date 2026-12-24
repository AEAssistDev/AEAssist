using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D03bardamsMettle;

/// <summary>
/// Generated from BossModReborn CFC 240 for duty 'd03bardams_mettle' (Territory 1143).
/// </summary>
public sealed class D03bardamsMettleEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d03bardams_mettle";
    public const uint MapTerritoryId = 1143u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D03bardamsMettleEncounterScript()
    {
        RegisterBoss(new D033YolModule(), [0x1AA6u]);
        RegisterBoss(new D031GarulaModule(), [0x1A9Eu]);
        RegisterBoss(new D032HunterOfBardamModule(), [0x1AA5u]);
    }

    private sealed class D033YolModule : EncounterModule
    {
        public D033YolModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D03BardamsMettle/D033Yol.cs
            // TODO(BMR-CUSTOM): D033Yol: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): FeatherSquall: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 23u, 6f, durationSec: 5.4f, clearActionId: 7948u));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 42.8f, 0.785f, actionId: 7951u, iconId: 16u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new Gaze(this, 7949u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7953u, HazardShape.Rect, 40.5f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7954u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 7946u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D031GarulaModule : EncounterModule
    {
        public D031GarulaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D03BardamsMettle/D031Garula.cs
            // TODO(BMR-CUSTOM): Rush: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9394u, HazardShape.Circle, 3.7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7932u, HazardShape.Rect, 20f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 4f, 0f, actionId: 7929u, iconId: 0u, tetherId: 10u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9395u, HazardShape.Cone, 29.15f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7927u, HazardShape.Cone, 13f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7955u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D032HunterOfBardamModule : EncounterModule
    {
        public D032HunterOfBardamModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D03BardamsMettle/D032HunterOfBardam.cs
            // TODO(BMR-CUSTOM): D032HunterOfBardam: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): MeteorImpact: custom Update()
            // TODO(BMR-CUSTOM): HeavyStrike: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): TremblorFinal: custom Update()
            // TODO(BMR-CUSTOM): Tremblor: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): CometChase: untranslated component 'StandardChasingAOEs'
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 9602u, 50f, [0x1F4Au], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 7934u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9600u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new TowerComponent(this, 7937u, defaultRadiusYalms: 3f, defaultMinSoakers: 1, defaultMaxSoakers: 1));
            ActivatePersistentComponent(new StackWithCastComponent(this, 9601u, 6f, isDonutStack: true, donutInnerRadiusYalms: 10f));
            ActivatePersistentComponent(new Gaze(this, 7940u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9599u, HazardShape.Rect, 46.25f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9595u, HazardShape.Donut, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9597u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9598u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }
}
