using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D12matoyasRelict;

/// <summary>
/// Generated from BossModReborn CFC 746 for duty 'd12matoyas_relict' (Territory 933).
/// </summary>
public sealed class D12matoyasRelictEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d12matoyas_relict";
    public const uint MapTerritoryId = 933u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D12matoyasRelictEncounterScript()
    {
        RegisterBoss(new D121MudmanModule(), [0x300Cu]);
        RegisterBoss(new D122NixieModule(), [0x307Fu]);
        RegisterBoss(new D123MotherPorxieModule(), [0x300Bu]);
    }

    private sealed class D121MudmanModule : EncounterModule
    {
        public D121MudmanModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(-180f, -140f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D12MatoyasRelict/D121Mudman.cs
            // TODO(BMR-CUSTOM): D121Mudman: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): RockyRoll: custom OnMapEffect()
            // TODO(BMR-CUSTOM): RockyRoll: custom Update()
            // TODO(BMR-CUSTOM): RockyRoll: custom AddAIHints()
            // TODO(BMR-CUSTOM): BrittleBreccia: untranslated component 'ConcentricAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 21633u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 2011461u, dropActionId: 0u));
            ActivatePersistentComponent(new StackWithCastComponent(this, 21652u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 21650u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 21631u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class D122NixieModule : EncounterModule
    {
        public D122NixieModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, -150f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D12MatoyasRelict/D122Nixie.cs
            // TODO(BMR-CUSTOM): D122Nixie: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): GeysersCloudPlatform: custom Update()
            // TODO(BMR-CUSTOM): GeysersCloudPlatform: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Crack: untranslated component 'GenericBaitAway'
            // TODO(BMR-CUSTOM): Gurgle: custom OnMapEffect()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 22931u, 6f));
        }
    }

    private sealed class D123MotherPorxieModule : EncounterModule
    {
        public D123MotherPorxieModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(0f, 0f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Shadowbringers/Dungeon/D12MatoyasRelict/D123MotherPorxie.cs
            // TODO(BMR-CUSTOM): D123MotherPorxie: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Barbeque: custom OnMapEffect()
            // TODO(BMR-CUSTOM): Barbeque: custom AddAIHints()
            // TODO(BMR-CUSTOM): MediumRearNeerDoneWell: custom AddAIHints()
            // TODO(BMR-CUSTOM): HuffAndPuff2: custom AddAIHints()
            // TODO(BMR-CUSTOM): HuffAndPuff1: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 22814u, HazardShape.Donut, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 22815u, HazardShape.Donut, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 20045u, HazardShape.Donut, 40f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 22822u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 22807u, HazardShape.Rect, 50f, 2.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 22808u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 22806u, HazardShape.Circle, 30f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 169u, 5f, durationSec: 6.7f, clearActionId: 22819u));
            ActivatePersistentComponent(new KnockbackComponent(this, 22809u, 15f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 22801u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 22803u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
