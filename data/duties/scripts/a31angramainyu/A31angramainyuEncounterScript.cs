using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.A31angramainyu;

/// <summary>
/// Generated from BossModReborn CFC 111 for duty 'a31angramainyu' (Territory 151).
/// </summary>
public sealed class A31angramainyuEncounterScript : MultiBossEncounterScript
{
    public const string Key = "a31angramainyu";
    public const uint MapTerritoryId = 151u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public A31angramainyuEncounterScript()
    {
        RegisterBoss(new A32FiveheadedDragonModule(), [0xDFCu]);
        RegisterBoss(new A31AngraMainyuModule(), [0xE00u]);
        RegisterBoss(new A33CerberusModule(), [0xDF6u]);
        RegisterBoss(new A34CloudofDarknessModule(), [0xCFAu]);
        RegisterBoss(new A31GarmModule(), [0xD9Cu]);
        RegisterBoss(new A33QueenScyllaModule(), [0xDA0u]);
        RegisterBoss(new A35AtomosModule(), [0xDA4u]);
    }

    private sealed class A32FiveheadedDragonModule : EncounterModule
    {
        public A32FiveheadedDragonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(200f, 180f), 30f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Alliance/A32FiveheadedDragon/A32FiveheadedDragon.cs
            // TODO(BMR-CUSTOM): HeatWavePyretic: custom overrides on 'StayMove'
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 639u));
            ActivatePersistentComponent(new VoidzoneComponent(this, 12f, entityDataId: 2004779u, dropActionId: 3286u));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xDFFu, 0xE17u], priority: 10));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xDFDu], priority: 10));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xE16u, 0xE13u, 0xE15u, 0xE14u], priority: 10));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 20f, 0f, actionId: 3283u, iconId: 46u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CleaveComponent(this, 3355u, HazardShape.Cone, 14f, 1.047f));
            ActivatePersistentComponent(new StackWithIconComponent(this, 318u, 3287u, 6f, durationSec: 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3286u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3288u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3284u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3285u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3295u, HazardShape.Cone, 30f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3282u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3294u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3289u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class A31AngraMainyuModule : EncounterModule
    {
        public A31AngraMainyuModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-147f, 297f), 30f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Alliance/A31AngraMainyu/A31AngraMainyu.cs
            // TODO(BMR-CUSTOM): DoomPads: custom AddAIHints()
            // TODO(BMR-CUSTOM): Roulette: custom Update()
            // TODO(BMR-CUSTOM): Level150Death: untranslated component 'PlayerCountCircle'
            // TODO(BMR-CUSTOM): Level100Flare: untranslated component 'PlayerCountCircle'
            // TODO(BMR-CUSTOM): Brands: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xE02u, 0xE01u, 0xE4Eu], priority: 10));
            ActivatePersistentComponent(new CleaveComponent(this, 3280u, HazardShape.Rect, 63.2f, 4f));
            ActivatePersistentComponent(new Gaze(this, 3499u, invertLookAt: false));
            ActivatePersistentComponent(new Gaze(this, 3281u, invertLookAt: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 1118u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3358u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3272u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class A33CerberusModule : EncounterModule
    {
        public A33CerberusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, -198f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Alliance/A33Cerberus/A33Cerberus.cs
            // TODO(BMR-CUSTOM): BellyArena: custom Update()
            // TODO(BMR-CUSTOM): BellyArena: custom AddAIHints()
            // TODO(BMR-CUSTOM): SlabberVoidzone: custom AddAIHints()
            // TODO(BMR-CUSTOM): PredatorClaws: custom AddAIHints()
            // TODO(BMR-CUSTOM): Ululation: custom AddAIHints()
            // TODO(BMR-CUSTOM): Mini: custom AddAIHints()
            ActivatePersistentComponent(new CleaveComponent(this, 3245u, HazardShape.Cone, 19.8f, 0.785f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1914u, HazardShape.Circle, 4.8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3247u, HazardShape.Rect, 20f, 7f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3253u, HazardShape.Rect, 20f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3251u, HazardShape.Rect, 40.5f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3250u, HazardShape.Rect, 35.8f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3249u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3241u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3246u, HazardShape.Cone, 19.8f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3254u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class A34CloudofDarknessModule : EncounterModule
    {
        public A34CloudofDarknessModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-300f, -400f), 30f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Alliance/A34CloudofDarkness/A34CloudofDarkness.cs
            // TODO(BMR-CUSTOM): HyperchargedClouds: custom AddAIHints()
            // TODO(BMR-CUSTOM): ParticleBeamTowers: untranslated component 'GenericTowers'
            // TODO(BMR-CUSTOM): FeintParticleBeam: custom AddAIHints()
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xE1Cu, 0xE1Du], priority: 10));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xCFBu], priority: 10));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3298u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3297u, HazardShape.Rect, 74f, 12f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3302u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class A31GarmModule : EncounterModule
    {
        public A31GarmModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-77f, 383f), 30f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Alliance/A31Garm/A31Garm.cs
            // TODO(BMR-CUSTOM): A31Garm: custom Raw.Update in 'A31GarmStates'
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xD9Du, 0xD9Fu, 0xD9Eu], priority: 10));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3348u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3347u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3346u, HazardShape.Cone, 13f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3345u, HazardShape.Cone, 10f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 14f, entityDataId: 2004737u, dropActionId: 3410u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3343u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3344u, HazardShape.Donut, 30f, 8f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3340u, HazardShape.Cone, 9.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3341u, HazardShape.Cone, 9.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3342u, HazardShape.Cone, 9.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 3343u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 3344u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class A33QueenScyllaModule : EncounterModule
    {
        public A33QueenScyllaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(130f, 265f), 30f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Alliance/A33QueenScylla/A33QueenScylla.cs
            // TODO(BMR-CUSTOM): A33QueenScylla: custom Raw.Update in 'A33QueenScyllaStates'
            // TODO(BMR-CUSTOM): FalseChest: custom AddAIHints()
            // TODO(BMR-CUSTOM): FalseChest: InteractWithTarget
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xDA0u, 0xDA3u], priority: 10));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xDA1u, 0xDA2u], priority: 10));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xE73u, 0xE74u], priority: 10));
            ActivatePersistentComponent(new CleaveComponent(this, 2329u, HazardShape.Cone, 8.25f, 0.785f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 2358u, HazardShape.Rect, 63f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 2381u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 2368u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 3412u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3412u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 2347u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 2347u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class A35AtomosModule : EncounterModule
    {
        public A35AtomosModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Alliance/A35Atomos/A35Atomos.cs
            // TODO(BMR-CUSTOM): A35Atomos: custom Raw.Update in 'A35AtomosStates'
            // TODO(BMR-CUSTOM): JumpPads: custom AddAIHints()
            // TODO(BMR-CUSTOM): SacrificedSoldier: custom AddAIHints()
            // TODO(BMR-CUSTOM): BlackHole: custom AddAIHints()
            // TODO(BMR-CUSTOM): ShockwaveHint: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): Shockwave: custom AddAIHints()
            // TODO(BMR-CUSTOM): WhiteHole: custom AddAIHints()
            ActivatePersistentComponent(new CleaveComponent(this, 2346u, HazardShape.Cone, 11f, 0.785f));
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0xDA5u], priority: 10));
            ActivatePersistentComponent(new CleaveComponent(this, 3414u, HazardShape.Cone, 19f, 1.047f));
            ActivatePersistentComponent(new KnockbackComponent(this, 3416u, 19f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3415u, HazardShape.Cone, 19f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }
}
