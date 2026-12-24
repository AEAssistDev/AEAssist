using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.V031quaqua;

/// <summary>
/// Generated from BossModReborn CFC 961 for duty 'v031quaqua' (Territory 1176).
/// </summary>
public sealed class V031quaquaEncounterScript : MultiBossEncounterScript
{
    public const string Key = "v031quaqua";
    public const uint MapTerritoryId = 1176u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public V031quaquaEncounterScript()
    {
        RegisterBoss(new V034StaticeModule(), [0x4050u]);
        RegisterBoss(new V031QuaquaModule(), [0x40BAu]);
        RegisterBoss(new V032KetudukeModule(), [0x4091u]);
        RegisterBoss(new V035LoquloquiModule(), [0x3FD6u]);
        RegisterBoss(new V033TheLalaModule(), [0x4039u]);
    }

    private sealed class V034StaticeModule : EncounterModule
    {
        public V034StaticeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(650f, -833f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V3AloaloIsland/V034Statice/V034Statice.cs
            // TODO(BMR-CUSTOM): JackInTheBox: custom Update()
            // TODO(BMR-CUSTOM): SurprisingWeapon: custom AddAIHints()
            // TODO(BMR-CUSTOM): SurprisingMissile: custom AddAIHints()
            // TODO(BMR-CUSTOM): WhoopeeCushion: untranslated component 'GenericTowers'
            // TODO(BMR-CUSTOM): FireSpread: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): TrickReload: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): SurpriseBalloon: custom AddAIHints()
            // TODO(BMR-CUSTOM): HiddenMine: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35136u, HazardShape.Rect, 45f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35135u, HazardShape.Donut, 12f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35131u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35129u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35116u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35120u, HazardShape.Rect, 40f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 35119u, 13f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35122u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35142u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 35112u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35113u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V031QuaquaModule : EncounterModule
    {
        public V031QuaquaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V3AloaloIsland/V031Quaqua/V031Quaqua.cs
            // TODO(BMR-CUSTOM): ArcanePursuit: custom AddAIHints()
            // TODO(BMR-CUSTOM): CloudToGround: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): ScaldingWavesFairSkies: untranslated component 'Exaflare'
            // TODO(BMR-CUSTOM): ScaldingWaves: custom overrides on 'SimpleAOEs'
            // TODO(BMR-CUSTOM): FlowingLance: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArcaneArmamentsPoison: custom AddAIHints()
            // TODO(BMR-CUSTOM): HammerLanding: custom Update()
            // TODO(BMR-CUSTOM): HammerLanding: custom AddAIHints()
            // TODO(BMR-CUSTOM): Rout: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ArcaneArmaments: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new Gaze(this, 35758u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35731u, HazardShape.Rect, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35733u, HazardShape.Cone, 32f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35744u, HazardShape.Circle, 14f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 36119u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35732u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V032KetudukeModule : EncounterModule
    {
        public V032KetudukeModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-790f, -395f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V3AloaloIsland/V032Ketuduke/V032Ketuduke.cs
            // TODO(BMR-CUSTOM): AerialShock: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): HundredLashings: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Roar: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): WavefoamBubbles: custom Update()
            // TODO(BMR-CUSTOM): WavefoamBubbles: custom AddAIHints()
            // TODO(BMR-CUSTOM): Hydrosurge: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): TidalWave: custom AddAIHints()
            // TODO(BMR-CUSTOM): BlowingBubbles: custom AddAIHints()
            // TODO(BMR-CUSTOM): Twintides: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): WaterIII: custom AddAIHints()
            // TODO(BMR-CUSTOM): StrewnBubbles: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SpringCrystals: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new KnockbackComponent(this, 35471u, 20f, isRadial: false, ignoreImmunity: true, isDrawIn: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 36114u, 27f, isRadial: false, ignoreImmunity: true, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35490u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35482u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 35491u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35476u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35457u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 35493u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V035LoquloquiModule : EncounterModule
    {
        public V035LoquloquiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(950f, -860f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V3AloaloIsland/V035Loquloqui/V035Loquloqui.cs
            // TODO(BMR-CUSTOM): Shockwave: custom AddAIHints()
            // TODO(BMR-CUSTOM): BrilliantBlossoms: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): PliantPetals: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): LongLostLight: custom overrides on 'RaidwideCast'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34765u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36152u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34755u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34754u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34753u, HazardShape.Rect, 35f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34752u, HazardShape.Rect, 35f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34749u, HazardShape.Rect, 25f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 34750u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 34748u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class V033TheLalaModule : EncounterModule
    {
        public V033TheLalaModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(135f, -870f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Endwalker/Variant/V3AloaloIsland/V033TheLala/V033TheLala.cs
            // TODO(BMR-CUSTOM): CalculatedTrajectory: untranslated component 'GenericForcedMarch'
            // TODO(BMR-CUSTOM): TargetedLight: custom AddAIHints()
            // TODO(BMR-CUSTOM): Analysis: custom 'BossComponent' subclass
            // TODO(BMR-CUSTOM): ArcanePlot: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArcanePlot: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 36141u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34949u, HazardShape.Rect, 50f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35437u, HazardShape.Rect, 50f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34945u, HazardShape.Donut, 12f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35435u, HazardShape.Donut, 12f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 35436u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34947u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 34931u, HazardShape.Cone, 60f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 34942u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 34943u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
