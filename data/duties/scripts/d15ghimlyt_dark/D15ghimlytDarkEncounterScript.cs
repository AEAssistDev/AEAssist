using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D15ghimlytDark;

/// <summary>
/// Generated from BossModReborn CFC 611 for duty 'd15ghimlyt_dark' (Territory 1174).
/// </summary>
public sealed class D15ghimlytDarkEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d15ghimlyt_dark";
    public const uint MapTerritoryId = 1174u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D15ghimlytDarkEncounterScript()
    {
        RegisterBoss(new D151MarkIIIBMagitekColossusModule(), [0x25DAu]);
        RegisterBoss(new D152PrometheusModule(), [0x2515u]);
        RegisterBoss(new D0150ScholaColossusModule(), [0x2526u]);
        RegisterBoss(new D0150ScholaMarkIIColossusModule(), [0x2528u]);
        RegisterBoss(new D153SoranusDuoModule(), [0x25B0u]);
    }

    private sealed class D151MarkIIIBMagitekColossusModule : EncounterModule
    {
        public D151MarkIIIBMagitekColossusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D15GhimlytDark/D151MarkIIIBMagitekColossus.cs
            // TODO(BMR-CUSTOM): MagitektSlashVoidzone: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): MagitektSlashRotation: untranslated component 'GenericRotatingAOE'
            ActivatePersistentComponent(new StackWithCastComponent(this, 14191u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 14194u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14192u, HazardShape.Rect, 43.5f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14195u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 14190u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D152PrometheusModule : EncounterModule
    {
        public D152PrometheusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D15GhimlytDark/D152Prometheus.cs
            // TODO(BMR-CUSTOM): Heat: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): NitrospinArenaChange: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 13404u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 13402u, HazardShape.Cone, 47.8f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 13398u, HazardShape.Cone, 47.8f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 13401u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 13397u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D0150ScholaColossusModule : EncounterModule
    {
        public D0150ScholaColossusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D15GhimlytDark/D150ScholaColossus.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14965u, HazardShape.Rect, 48.2f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 14468u, 6f));
        }
    }

    private sealed class D0150ScholaMarkIIColossusModule : EncounterModule
    {
        public D0150ScholaMarkIIColossusModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D15GhimlytDark/D150ScholaMarkIIColossus.cs
            // TODO(BMR-CUSTOM): D0150ScholaMarkIIColossus: custom Raw.Update in 'D0150ScholaMarkIIColossusStates'
            // TODO(BMR-CUSTOM): UnbreakableCermetBlade: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): SelfDetonate: untranslated component 'CastHint'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14967u, HazardShape.Cone, 18.4f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14966u, HazardShape.Rect, 43.2f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 15042u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D153SoranusDuoModule : EncounterModule
    {
        public D153SoranusDuoModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D15GhimlytDark/D153SoranusDuo.cs
            // TODO(BMR-CUSTOM): D153SoranusDuo: custom Raw.Update in 'D153SoranusDuoStates'
            // TODO(BMR-CUSTOM): ImperialAuthority: untranslated component 'CastHints'
            // TODO(BMR-CUSTOM): Crosshatch: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): CeruleumTanks: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): CrossbonesKB: untranslated component 'GenericKnockback'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 14108u, 8f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14126u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14098u, HazardShape.Circle, 6.6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14729u, HazardShape.Rect, 26f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14131u, HazardShape.Rect, 41f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14124u, HazardShape.Rect, 45.6f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 2f, actionId: 15488u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 14097u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14120u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 14119u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 14123u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 14122u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 14121u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }
}
