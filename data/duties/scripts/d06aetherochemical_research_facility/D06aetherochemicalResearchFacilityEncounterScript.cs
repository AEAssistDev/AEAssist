using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D06aetherochemicalResearchFacility;

/// <summary>
/// Generated from BossModReborn CFC 38 for duty 'd06aetherochemical_research_facility' (Territory 1110).
/// </summary>
public sealed class D06aetherochemicalResearchFacilityEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d06aetherochemical_research_facility";
    public const uint MapTerritoryId = 1110u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D06aetherochemicalResearchFacilityEncounterScript()
    {
        RegisterBoss(new D060EnforcementDroid210Module(), [0xFA5u]);
        RegisterBoss(new D060ScrambledIronGiantModule(), [0xFA3u]);
        RegisterBoss(new D060SixthLegionMagitekVanguardH1Module(), [0x1350u]);
        RegisterBoss(new D061RegulaModule(), [0xE97u]);
        RegisterBoss(new D060BiocultureNodeModule(), [0xF4Du]);
        RegisterBoss(new D062HarmachisModule(), [0xE9Au]);
        RegisterBoss(new D060FacilityDreadnaughtModule(), [0xF54u]);
        RegisterBoss(new D060ClonedConjurerModule(), [0xF56u]);
        RegisterBoss(new D060CulturedShabtiModule(), [0xF58u]);
        RegisterBoss(new D063LahabreaIgeyorhmModule(), [0x3DA4u]);
        RegisterBoss(new D064AscianPrimeModule(), [0x3DA7u]);
    }

    private sealed class D060EnforcementDroid210Module : EncounterModule
    {
        public D060EnforcementDroid210Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D060Trash1.cs
            ActivatePersistentComponent(new CleaveComponent(this, 4549u, HazardShape.Circle, 6f, 0f));
        }
    }

    private sealed class D060ScrambledIronGiantModule : EncounterModule
    {
        public D060ScrambledIronGiantModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D060Trash1.cs
            // TODO(BMR-CUSTOM): Headspin2: untranslated component 'HeadSpin'
            // TODO(BMR-CUSTOM): Headspin1: untranslated component 'HeadSpin'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 609u, HazardShape.Cone, 7.5f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 33030u, HazardShape.Cone, 16f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D060SixthLegionMagitekVanguardH1Module : EncounterModule
    {
        public D060SixthLegionMagitekVanguardH1Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D060SixthLegionMagitekVanguardH1.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 866u, HazardShape.Rect, 3.5f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 526u, HazardShape.Rect, 8.8f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 316u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class D061RegulaModule : EncounterModule
    {
        public D061RegulaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D061Regula.cs
            // TODO(BMR-CUSTOM): D061Regula: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4316u, HazardShape.Cone, 31.65f, 2.094f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4315u, HazardShape.Rect, 61.65f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4318u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4321u, HazardShape.Rect, 50f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 50f, 2f, actionId: 4321u, iconId: 0u, tetherId: 17u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4322u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 4323u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D060BiocultureNodeModule : EncounterModule
    {
        public D060BiocultureNodeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D060BiocultureNode.cs
            // TODO(BMR-CUSTOM): Hole: custom 'BossComponent' subclass
            ActivatePersistentComponent(new SimpleAoeComponent(this, 917u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4519u, HazardShape.Cone, 9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3343u, HazardShape.Circle, 9.7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3342u, HazardShape.Cone, 9.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3341u, HazardShape.Cone, 9.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3340u, HazardShape.Cone, 9.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4464u, HazardShape.Circle, 7.5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4666u, HazardShape.Cone, 6.9f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4703u, HazardShape.Cone, 7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4465u, HazardShape.Rect, 5.5f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D062HarmachisModule : EncounterModule
    {
        public D062HarmachisModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(248f, 272f), 19.25f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D062Harmachis.cs
            // TODO(BMR-CUSTOM): D062Harmachis: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): ChthonicHush: custom AddAIHints()
            // TODO(BMR-CUSTOM): BallisticMissile: untranslated component 'UniformStackSpread'
            // TODO(BMR-CUSTOM): FormCobra: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): FormMachina: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): FormNaga: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): CircleOfFlames: untranslated component 'UniformStackSpread'
            ActivatePersistentComponent(new CleaveComponent(this, 4327u, HazardShape.Cone, 13.3f, 1.047f));
            ActivatePersistentComponent(new StackWithIconComponent(this, 93u, 4336u, 5f, durationSec: 4.1f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4326u, HazardShape.Cone, 45f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 4331u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4325u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D060FacilityDreadnaughtModule : EncounterModule
    {
        public D060FacilityDreadnaughtModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-360f, -250f), 9f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D060FacilityDreadnaught.cs
            // TODO(BMR-CUSTOM): D060FacilityDreadnaught: dynamic Arena.Bounds changes
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4557u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4825u, HazardShape.Rect, 42.4f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4556u, HazardShape.Cone, 11f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D060ClonedConjurerModule : EncounterModule
    {
        public D060ClonedConjurerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D060ClonedConjurer.cs
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 900u, 6f));
        }
    }

    private sealed class D060CulturedShabtiModule : EncounterModule
    {
        public D060CulturedShabtiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D060CulturedShabti.cs
            // TODO(BMR-CUSTOM): D060CulturedShabti: custom Raw.Update in 'D060CulturedShabtiStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1260u, HazardShape.Rect, 22.2f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1259u, HazardShape.Cone, 8.2f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D063LahabreaIgeyorhmModule : EncounterModule
    {
        public D063LahabreaIgeyorhmModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(230f, -181f), 20.26f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D063LahabreaIgeyorhm.cs
            // TODO(BMR-CUSTOM): D063LahabreaIgeyorhm: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Stars: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 32688u, 6f));
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 33029u, lengthYalms: 50f, halfWidthYalms: 2.5f, durationSec: 6.2f, castActionId: 31892u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32790u, HazardShape.Cone, 40f, 1.309f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31885u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D064AscianPrimeModule : EncounterModule
    {
        public D064AscianPrimeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(230f, 79f), 20.26f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D06AetherochemicalResearchFacility/D064AscianPrime.cs
            // TODO(BMR-CUSTOM): D064AscianPrime: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Stars: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): DarkWhispers: untranslated component 'UniformStackSpread'
            ActivatePersistentComponent(new TetherComponent(this, 9u, TetherMechanicKind.Chains, distanceYalms: 20f));
            ActivatePersistentComponent(new LineStackComponent(this, 0u, 32555u, lengthYalms: 50f, halfWidthYalms: 2.5f, durationSec: 5.2f, castActionId: 31907u));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 31921u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31923u, HazardShape.Cross, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31924u, HazardShape.Cross, 40f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31909u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31915u, HazardShape.Cone, 41f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31916u, HazardShape.Cone, 41f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31917u, HazardShape.Cone, 41f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31918u, HazardShape.Cone, 41f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 31919u, HazardShape.Cone, 41f, 0.175f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 31911u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new StackWithIconComponent(this, 161u, 31904u, 6f, durationSec: 5f));
            ActivatePersistentComponent(new StackWithCastComponent(this, 31901u, 6f, isDonutStack: true, donutInnerRadiusYalms: 10f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31900u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 33024u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31925u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 31910u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
