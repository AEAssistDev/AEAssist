using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D29keeperOfTheLake;

/// <summary>
/// Generated from BossModReborn CFC 32 for duty 'd29keeper_of_the_lake' (Territory 1063).
/// </summary>
public sealed class D29keeperOfTheLakeEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d29keeper_of_the_lake";
    public const uint MapTerritoryId = 1063u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D29keeperOfTheLakeEncounterScript()
    {
        RegisterBoss(new D291EinhanderModule(), [0x3927u]);
        RegisterBoss(new D292MagitekGunshipModule(), [0xE68u]);
        RegisterBoss(new D293MidgardsormrModule(), [0x392Au]);
    }

    private sealed class D291EinhanderModule : EncounterModule
    {
        public D291EinhanderModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D29KeeperOfTheLake/D291Einhander.cs
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29275u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29272u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29271u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 29620u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29273u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D292MagitekGunshipModule : EncounterModule
    {
        public D292MagitekGunshipModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D29KeeperOfTheLake/D292MagitekGunship.cs
            // TODO(BMR-CUSTOM): D292MagitekGunship: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Flamethrower: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1435u, HazardShape.Cone, 10.8f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 1433u, HazardShape.Rect, 32.8f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 8f, entityDataId: 2005194u, dropActionId: 3411u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3392u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D293MidgardsormrModule : EncounterModule
    {
        public D293MidgardsormrModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Dungeon/D29KeeperOfTheLake/D293Midgardsormr.cs
            // TODO(BMR-CUSTOM): AkhMorn: untranslated component 'UniformStackSpread'
            // TODO(BMR-CUSTOM): Antipathy: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): PhantomAdmonishment: untranslated component 'Admonishments'
            // TODO(BMR-CUSTOM): MirageAdmonishment: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): Admonishment: untranslated component 'Admonishments'
            // TODO(BMR-CUSTOM): PhantomInnerTurmoil: untranslated component 'TurmoilInner'
            // TODO(BMR-CUSTOM): InnerTurmoil: untranslated component 'TurmoilInner'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29279u, HazardShape.DonutSector, 39f, 1.571f, 20.5f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29891u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 29602u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29281u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
