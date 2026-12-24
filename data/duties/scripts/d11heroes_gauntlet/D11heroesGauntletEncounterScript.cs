using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D11heroesGauntlet;

/// <summary>
/// Generated from BossModReborn CFC 737 for duty 'd11heroes_gauntlet' (Territory 916).
/// </summary>
public sealed class D11heroesGauntletEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d11heroes_gauntlet";
    public const uint MapTerritoryId = 916u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D11heroesGauntletEncounterScript()
    {
        RegisterBoss(new D111SpectralThiefModule(), [0x2DECu]);
        RegisterBoss(new D112SpectralNecromancerModule(), [0x2DF1u]);
        RegisterBoss(new D113SpectralBerserkerModule(), [0x2EFDu]);
    }

    private sealed class D111SpectralThiefModule : EncounterModule
    {
        public D111SpectralThiefModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-680f, 450f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D11HeroesGauntlet/D111SpectralThief.cs
            // TODO(BMR-CUSTOM): VacuumBladePapercutter: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20439u, HazardShape.Rect, 60f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 21455u, 5f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20427u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20428u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D112SpectralNecromancerModule : EncounterModule
    {
        public D112SpectralNecromancerModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D11HeroesGauntlet/D112SpectralNecromancer.cs
            // TODO(BMR-CUSTOM): Burst: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Necrobombs: custom AddAIHints()
            // TODO(BMR-CUSTOM): PainMire: custom AddAIHints()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 9.25f, 0f, actionId: 20323u, iconId: 23u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20317u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 8f, entityDataId: 2011180u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20388u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20321u, HazardShape.Cone, 40f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Cleanse, ActionId = 0u, StatusId = 910u, Severity = 4, HintCode = "cleanse" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20320u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 20318u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D113SpectralBerserkerModule : EncounterModule
    {
        public D113SpectralBerserkerModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(750f, 482f), 22.5f, 22.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D11HeroesGauntlet/D113SpectralBerserker.cs
            // TODO(BMR-CUSTOM): D113SpectralBerserker: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): WildRageKnockback: custom AddAIHints()
            // TODO(BMR-CUSTOM): WildAnguish2: custom Update()
            // TODO(BMR-CUSTOM): WildAnguish1: custom AddAIHints()
            // TODO(BMR-CUSTOM): CratersWildRampage: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): FallingRock: custom Update()
            // TODO(BMR-CUSTOM): BeastlyFuryArenaChange: custom OnMapEffect()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21002u, HazardShape.Rect, 50f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21003u, HazardShape.Rect, 50f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20995u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 20996u, 15f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 21000u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 229u, 8.5f, durationSec: 6f, clearActionId: 21001u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 20996u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 21004u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
