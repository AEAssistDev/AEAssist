using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.V1merchantstale;

/// <summary>
/// Generated from BossModReborn CFC 1066 for duty 'v1merchantstale' (Territory 1315).
/// </summary>
public sealed class V1merchantstaleEncounterScript : MultiBossEncounterScript
{
    public const string Key = "v1merchantstale";
    public const uint MapTerritoryId = 1315u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public V1merchantstaleEncounterScript()
    {
        RegisterBoss(new V10RukhkhModule(), [0x4AD5u]);
        RegisterBoss(new V11GenieModule(), [0x4867u]);
        RegisterBoss(new V12PariOfPlentyModule(), [0x4A68u]);
        RegisterBoss(new V13DaryaTheSeamaidModule(), [0x4A8Fu]);
        RegisterBoss(new V14LoneSwordmasterModule(), [0x4B12u]);
        RegisterBoss(new V15DeadlyDandanModule(), [0x4ACFu]);
        RegisterBoss(new V07StonePuppetModule(), [0x4ABCu]);
        RegisterBoss(new V08YawningMawModule(), [0x4AB2u]);
    }

    private sealed class V10RukhkhModule : EncounterModule
    {
        public V10RukhkhModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 17.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Variant/V1MerchantsTale/V10Rukhkh/V10Rukhkh.cs
            // TODO(BMR-CUSTOM): V10Rukhkh: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): FallingRock: custom OnMapEffect()
            // TODO(BMR-CUSTOM): BigBurst: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): WindborneSeeds: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): DryTyphoon: custom AddAIHints()
            // TODO(BMR-CUSTOM): SonicHowl: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SandBurst: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45765u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45763u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46957u, HazardShape.Cone, 20f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46958u, HazardShape.Cone, 20f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45752u, HazardShape.Cone, 20f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46836u, HazardShape.Cone, 20f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 45764u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 45748u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V11GenieModule : EncounterModule
    {
        public V11GenieModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 0f), 17.5f, 17.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Variant/V1MerchantsTale/V11Genie/V11Genie.cs
            // TODO(BMR-CUSTOM): Pyromagicks: untranslated component 'SimpleExaflare'
            // TODO(BMR-CUSTOM): Voyage: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44252u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44344u, HazardShape.Rect, 36f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44771u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44821u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44254u, HazardShape.Cone, 30f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44255u, HazardShape.Cone, 30f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45586u, HazardShape.Rect, 60f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43349u, HazardShape.Rect, 36f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43354u, HazardShape.Cone, 30f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43353u, HazardShape.Cone, 30f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43344u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43343u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43346u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43345u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V12PariOfPlentyModule : EncounterModule
    {
        public V12PariOfPlentyModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-760f, -805f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Variant/V1MerchantsTale/V12PariOfPlenty/V12PariOfPlenty.cs
            // TODO(BMR-CUSTOM): ThievesWeaves: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): StrongWind: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): GaleForce: custom Update()
            // TODO(BMR-CUSTOM): WheelOfFireflight: custom AddAIHints()
            // TODO(BMR-CUSTOM): CarpetRide: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45486u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45512u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45510u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45498u, HazardShape.Cross, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46809u, HazardShape.Cross, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45919u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45460u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45918u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45459u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 45489u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 45480u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 45515u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V13DaryaTheSeamaidModule : EncounterModule
    {
        public V13DaryaTheSeamaidModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(375f, 530f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Variant/V1MerchantsTale/V13DaryaTheSeamaid/V13DaryaTheSeamaid.cs
            // TODO(BMR-CUSTOM): AquaSpear: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): AlluringOrder: untranslated component 'StatusDrivenForcedMarch'
            // TODO(BMR-CUSTOM): BigWave: custom AddAIHints()
            // TODO(BMR-CUSTOM): CeaselessCurrent: custom AddAIHints()
            // TODO(BMR-CUSTOM): NearFarTide: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SunkenTreasure: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Hydrofall: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): EchoedSerenade: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new VoidzoneComponent(this, 2f, entityDataId: 19091u, dropActionId: 0u));
            ActivatePersistentComponent(new KnockbackComponent(this, 45786u, 36f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 70f, 3f, actionId: 45802u, iconId: 471u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45800u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45787u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47052u, HazardShape.Cone, 60f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 45803u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V14LoneSwordmasterModule : EncounterModule
    {
        public V14LoneSwordmasterModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(170f, -815f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Variant/V1MerchantsTale/V14LoneSwordmaster/V14LoneSwordmaster.cs
            // TODO(BMR-CUSTOM): WillOfTheUnderworldRocks: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ConcentrativityRocks: custom AddAIHints()
            // TODO(BMR-CUSTOM): ConcentravityMagnetFloor: custom AddAIHints()
            // TODO(BMR-CUSTOM): ConcentrativityKnockback: untranslated component 'GenericKnockback'
            // TODO(BMR-CUSTOM): UnyieldingWill: custom Update()
            // TODO(BMR-CUSTOM): UnyieldingWill: custom AddAIHints()
            // TODO(BMR-CUSTOM): HeavensConfluenceIcon: custom overrides on 'BaitAwayIcon'
            // TODO(BMR-CUSTOM): HeavensConfluence: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): DebuffTracker: custom 'BossComponent' subclass
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46641u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46640u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46639u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46633u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46643u, HazardShape.Rect, 80f, 40f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47994u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 0u, iconId: 376u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46622u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46620u, HazardShape.Cross, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46619u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 47571u, HazardShape.Rect, 40f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 46614u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 46645u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 46644u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 46638u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 46632u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V15DeadlyDandanModule : EncounterModule
    {
        public V15DeadlyDandanModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(805f, 670f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Variant/V1MerchantsTale/V15DeadlyDandan/V15DeadlyDandan.cs
            // TODO(BMR-CUSTOM): StingingTentacle: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): UnfathomableHorror: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): Devour: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45616u, HazardShape.Cone, 50f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45605u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45610u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 19153u, dropActionId: 0u));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 47398u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45602u, HazardShape.Cone, 50f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 45615u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V07StonePuppetModule : EncounterModule
    {
        public V07StonePuppetModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Variant/V1MerchantsTale/V16StonePuppet.cs
            // TODO(BMR-CUSTOM): V07StonePuppet: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): ForbiddenGolem: custom OnMapEffect()
            // TODO(BMR-CUSTOM): RockHints: custom AddAIHints()
            // TODO(BMR-CUSTOM): RockHints: custom OnMapEffect()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 45721u, iconId: 315u, tetherId: 0u, isTankBuster: false));
        }
    }

    private sealed class V08YawningMawModule : EncounterModule
    {
        public V08YawningMawModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(299.77f, 681.98f), 15f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/Variant/V1MerchantsTale/V17YawningMaw.cs
            // TODO(BMR-CUSTOM): V08YawningMaw: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): ForbiddenGoobue: untranslated component 'GenericInvincible'
            // TODO(BMR-CUSTOM): GemHints: custom AddAIHints()
            // TODO(BMR-CUSTOM): GemHints: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 45719u, HazardShape.Cone, 23f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }
}
