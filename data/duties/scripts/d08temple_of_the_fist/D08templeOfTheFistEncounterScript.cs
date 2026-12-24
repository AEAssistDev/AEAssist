using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D08templeOfTheFist;

/// <summary>
/// Generated from BossModReborn CFC 236 for duty 'd08temple_of_the_fist' (Territory 663).
/// </summary>
public sealed class D08templeOfTheFistEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d08temple_of_the_fist";
    public const uint MapTerritoryId = 663u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D08templeOfTheFistEncounterScript()
    {
        RegisterBoss(new D083IvonCoeurlfistModule(), [0x1B56u]);
        RegisterBoss(new D082ArbudaModule(), [0x1B55u]);
        RegisterBoss(new D081CoeurlSrutiModule(), [0x1B53u]);
    }

    private sealed class D083IvonCoeurlfistModule : EncounterModule
    {
        public D083IvonCoeurlfistModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-250f, -462f), 20f, 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D08TempleOfTheFist/D083IvonCoeurlfist.cs
            // TODO(BMR-CUSTOM): SpiritOrbs: custom AddAIHints()
            ActivatePersistentComponent(new VoidzoneComponent(this, 3f, entityDataId: 7000u, dropActionId: 0u));
            ActivatePersistentComponent(new VoidzoneComponent(this, 6f, entityDataId: 6999u, dropActionId: 0u));
            ActivatePersistentComponent(new StackWithCastComponent(this, 8174u, 5f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8173u, HazardShape.Circle, 20f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8171u, HazardShape.Rect, 62.5f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8165u, HazardShape.Cone, 8.5f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8175u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 8166u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8167u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D082ArbudaModule : EncounterModule
    {
        public D082ArbudaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D08TempleOfTheFist/D082Arbuda.cs
            // TODO(BMR-CUSTOM): Hellseal: custom AddAIHints()
            // TODO(BMR-CUSTOM): KillerInstinct: untranslated component 'DirectionalParry'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8164u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8157u, HazardShape.Cone, 30.5f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 8153u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D081CoeurlSrutiModule : EncounterModule
    {
        public D081CoeurlSrutiModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D08TempleOfTheFist/D081CoeurlSruti.cs
            // TODO(BMR-CUSTOM): D081CoeurlSruti: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): D081CoeurlSruti: custom Raw.Update in 'D081CoeurlSrutiStates'
            // TODO(BMR-CUSTOM): BasicInstinct: untranslated component 'CastHint'
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 8152u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8148u, HazardShape.Cone, 30.2f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8147u, HazardShape.Circle, 15.2f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8150u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
