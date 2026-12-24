using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.V1sildihnsubterrane;

/// <summary>
/// Generated from BossModReborn CFC 868 for duty 'v1sildihnsubterrane' (Territory 1069).
/// </summary>
public sealed class V1sildihnsubterraneEncounterScript : MultiBossEncounterScript
{
    public const string Key = "v1sildihnsubterrane";
    public const uint MapTerritoryId = 1069u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public V1sildihnsubterraneEncounterScript()
    {
        RegisterBoss(new V10DrakesModule(), [0x3CD8u]);
        RegisterBoss(new V11GeryonModule(), [0x398Bu]);
        RegisterBoss(new V12SilkieModule(), [0x39EFu]);
        RegisterBoss(new V13GladiatorModule(), [0x399Fu]);
        RegisterBoss(new V14ZelessGahModule(), [0x39A9u]);
        RegisterBoss(new V15ThorneKnightModule(), [0x3917u]);
    }

    private sealed class V10DrakesModule : EncounterModule
    {
        public V10DrakesModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V1SildihnSubterrane/V10Drakes.cs
            // TODO(BMR-CUSTOM): V10Drakes: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): V10Drakes: custom Raw.Update in 'V10DrakesStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30678u, HazardShape.Cone, 8f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class V11GeryonModule : EncounterModule
    {
        public V11GeryonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V1SildihnSubterrane/V11Geryon/V11Geryon.cs
            // TODO(BMR-CUSTOM): V11Geryon: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): RunawayRunoff: custom AddAIHints()
            // TODO(BMR-CUSTOM): SuddenlySewage: custom OnMapEffect()
            // TODO(BMR-CUSTOM): SuddenlySewage: custom AddAIHints()
            // TODO(BMR-CUSTOM): RollingBoulder: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Intake: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Intake: custom AddAIHints()
            // TODO(BMR-CUSTOM): Shockwave: custom AddAIHints()
            // TODO(BMR-CUSTOM): Gigantomill: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): Explosion: custom OnMapEffect()
            // TODO(BMR-CUSTOM): ArenaChanges: custom OnMapEffect()
            ActivatePersistentComponent(new KnockbackComponent(this, 29911u, 18f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 9f, entityDataId: 2013168u, dropActionId: 29910u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29905u, HazardShape.Cone, 60f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29904u, HazardShape.Cone, 60f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29900u, HazardShape.Rect, 20f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29901u, HazardShape.Rect, 20f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 29903u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29906u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29896u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V12SilkieModule : EncounterModule
    {
        public V12SilkieModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-335f, -155f), 29.5f, 29.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V1SildihnSubterrane/V12Silkie/V12Silkie.cs
            // TODO(BMR-CUSTOM): V12Silkie: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): EasternEwers: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): PuffAndTumble: untranslated component 'SimpleExaflare'
            // TODO(BMR-CUSTOM): SilkenPuff: custom AddAIHints()
            // TODO(BMR-CUSTOM): WashOut: custom AddAIHints()
            // TODO(BMR-CUSTOM): DustBluster: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30513u, HazardShape.Cone, 60f, 1.963f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30516u, HazardShape.Cone, 60f, 1.963f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30511u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30512u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30514u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30515u, HazardShape.Cone, 60f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 2003504u, dropActionId: 30531u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30522u, HazardShape.Rect, 20f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30520u, HazardShape.Cross, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30523u, HazardShape.Cross, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30527u, HazardShape.Cross, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30521u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30524u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30528u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 30534u, 35f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 30532u, 16f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30508u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30532u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 30507u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class V13GladiatorModule : EncounterModule
    {
        public V13GladiatorModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-35f, -271f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V1SildihnSubterrane/V13Gladiator/V13Gladiator.cs
            // TODO(BMR-CUSTOM): SilverFlame: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): ShatteringSteelMeteor: custom overrides on 'CastLineOfSightAOE'
            // TODO(BMR-CUSTOM): RushOfMight: custom AddAIHints()
            // TODO(BMR-CUSTOM): RingOfMight3: untranslated component 'RingOfMight'
            // TODO(BMR-CUSTOM): RingOfMight2: untranslated component 'RingOfMight'
            // TODO(BMR-CUSTOM): RingOfMight1: untranslated component 'RingOfMight'
            // TODO(BMR-CUSTOM): BitingWindUpdraftVoidzone: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30288u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30290u, HazardShape.Rect, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30282u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new LineOfSightAoeComponent(this, 30283u, 60f, [0x39A3u], mode: LineOfSightMode.Radial));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30278u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30285u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 15084u, dropActionId: 31222u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 30281u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 30295u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30284u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 30294u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V14ZelessGahModule : EncounterModule
    {
        public V14ZelessGahModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V1SildihnSubterrane/V14ZelessGah/V14ZelessGah.cs
            // TODO(BMR-CUSTOM): V14ZelessGah: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): BallOfFire: custom Update()
            // TODO(BMR-CUSTOM): TrespassersPyre: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): InfernWellPull: custom AddAIHints()
            // TODO(BMR-CUSTOM): InfernWellAOE: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): InfernGale: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArcaneFont: custom Update()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 50f, 0.785f, actionId: 29868u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29851u, HazardShape.Cone, 50f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29853u, HazardShape.Cone, 50f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29856u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29870u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V15ThorneKnightModule : EncounterModule
    {
        public V15ThorneKnightModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(289f, -230f), 17.5f, 17.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V1SildihnSubterrane/V15ThroneKnight/V15ThorneKnight.cs
            // TODO(BMR-CUSTOM): V15ThorneKnight: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): SpringToLife: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28908u, HazardShape.Cone, 50f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28922u, HazardShape.Cone, 50f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28929u, HazardShape.Cone, 50f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28925u, HazardShape.Cross, 50f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28923u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28921u, HazardShape.Rect, 50f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28928u, HazardShape.Rect, 50f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28907u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 28906u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
