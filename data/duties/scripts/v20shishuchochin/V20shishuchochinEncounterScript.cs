using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.V20shishuchochin;

/// <summary>
/// Generated from BossModReborn CFC 945 for duty 'v20shishuchochin' (Territory 1137).
/// </summary>
public sealed class V20shishuchochinEncounterScript : MultiBossEncounterScript
{
    public const string Key = "v20shishuchochin";
    public const uint MapTerritoryId = 1137u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public V20shishuchochinEncounterScript()
    {
        RegisterBoss(new V20ShishuChochinModule(), [0x3EFCu]);
        RegisterBoss(new V21YozakuraModule(), [0x3EDBu]);
        RegisterBoss(new V22MokoOtherPathsModule(), [0x3F81u]);
        RegisterBoss(new V22MokoPath2Module(), [0x3FB3u]);
        RegisterBoss(new V23GoraiModule(), [0x3F5Cu]);
        RegisterBoss(new V24ShishioModule(), [0x3F40u]);
        RegisterBoss(new V25EnenraModule(), [0x3EADu]);
    }

    private sealed class V20ShishuChochinModule : EncounterModule
    {
        public V20ShishuChochinModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V2MountRokkon/V20ShishuChochin/V20ShishuChochin.cs
            // TODO(BMR-CUSTOM): V20ShishuChochin: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): V20ShishuChochin: custom Raw.Update in 'V20ShishuChochinStates'
            // TODO(BMR-CUSTOM): Lanterns: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Lanterns: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33618u, HazardShape.Cone, 6f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class V21YozakuraModule : EncounterModule
    {
        public V21YozakuraModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V2MountRokkon/V21Yozakura/V21Yozakura.cs
            // TODO(BMR-CUSTOM): V21Yozakura: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): V21Yozakura: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): SeasonsOfTheFleeting: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SealOfRiotousBloom: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LevinblossomLance: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): DriftingPetals: custom AddAIHints()
            // TODO(BMR-CUSTOM): WindblossomWhirl: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): RootArrangement: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33641u, HazardShape.Donut, 60f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33640u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33686u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 33693u, invertLookAt: false));
            ActivatePersistentComponent(new Gaze(this, 33694u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33696u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33678u, HazardShape.Rect, 60f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33664u, HazardShape.Rect, 10f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33676u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 33683u, 15f, isRadial: true, ignoreImmunity: true, isDrawIn: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 2013447u, dropActionId: 33674u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33682u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 3f, entityDataId: 16099u, dropActionId: 0u));
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 16097u, dropActionId: 0u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33706u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33646u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 33705u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class V22MokoOtherPathsModule : EncounterModule
    {
        public V22MokoOtherPathsModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V2MountRokkon/V22Moko/V22Moko.cs
            // TODO(BMR-CUSTOM): V22MokoOtherPaths: non-trivial state machine 'V22MokoOtherPathsStates'
        }
    }

    private sealed class V22MokoPath2Module : EncounterModule
    {
        public V22MokoPath2Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V2MountRokkon/V22Moko/V22Moko.cs
            // TODO(BMR-CUSTOM): V22MokoPath2: non-trivial state machine 'V22MokoPath2States'
        }
    }

    private sealed class V23GoraiModule : EncounterModule
    {
        public V23GoraiModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(741f, -190f), 22.5f, 22.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V2MountRokkon/V23Gorai/V23Gorai.cs
            // TODO(BMR-CUSTOM): V23Gorai: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): V23Gorai: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): MalformedPrayer: custom OnMapEffect()
            // TODO(BMR-CUSTOM): MalformedPrayer: custom AddAIHints()
            // TODO(BMR-CUSTOM): MalformedPrayer: custom Update()
            // TODO(BMR-CUSTOM): FlameAndSulphur: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): StringSnap: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): WorldlyPursuit: untranslated component 'GenericRotatingAOE'
            // TODO(BMR-CUSTOM): Thundercall: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 34047u, iconId: 344u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34021u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34023u, HazardShape.Cone, 60f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34024u, HazardShape.Cone, 60f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34039u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 34048u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 34045u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 34041u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 34030u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V24ShishioModule : EncounterModule
    {
        public V24ShishioModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-40f, -300f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V2MountRokkon/V24Shishio/V24Shishio.cs
            // TODO(BMR-CUSTOM): V24Shishio: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Rokujo: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): CloudToCloud3: untranslated component 'CloudToCloud'
            // TODO(BMR-CUSTOM): CloudToCloud2: untranslated component 'CloudToCloud'
            // TODO(BMR-CUSTOM): CloudToCloud1: untranslated component 'CloudToCloud'
            // TODO(BMR-CUSTOM): Levinburst: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Reisho2: custom AddAIHints()
            // TODO(BMR-CUSTOM): FocusedTremorYokiUzu: custom OnMapEffect()
            // TODO(BMR-CUSTOM): FocusedTremorYokiUzu: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 60f, 7f, actionId: 33782u, iconId: 471u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33757u, HazardShape.Rect, 60f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34725u, HazardShape.Rect, 60f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34732u, HazardShape.Rect, 60f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33766u, HazardShape.Rect, 20f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33773u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33771u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33762u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34809u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34811u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 16199u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34604u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33776u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33777u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33775u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33774u, HazardShape.Rect, 20f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33780u, HazardShape.Donut, 30f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33781u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V25EnenraModule : EncounterModule
    {
        public V25EnenraModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(900f, -900f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V2MountRokkon/V25Enenra/V25Enenra.cs
            // TODO(BMR-CUSTOM): V25Enenra: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): StringRock: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): ClearingSmoke: custom AddAIHints()
            // TODO(BMR-CUSTOM): IntoTheFire: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new KnockbackComponent(this, 32850u, 16f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32851u, HazardShape.Circle, 16f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32848u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 32854u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32855u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 60f, 5f, actionId: 0u, iconId: 0u, tetherId: 17u, isTankBuster: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 32834u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
