using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Vaultoneiron;

/// <summary>
/// Generated from BossModReborn CFC 1060 for duty 'vaultoneiron' (Territory 1279).
/// </summary>
public sealed class VaultoneironEncounterScript : MultiBossEncounterScript
{
    public const string Key = "vaultoneiron";
    public const uint MapTerritoryId = 1279u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public VaultoneironEncounterScript()
    {
        RegisterBoss(new VaultGargantuanModule(), [0x4898u]);
        RegisterBoss(new GreatGimmeCatModule(), [0x48ACu]);
        RegisterBoss(new VaultRoadripperModule(), [0x48A1u]);
        RegisterBoss(new FastitocalonModule(), [0x48A8u]);
        RegisterBoss(new PaeoniaModule(), [0x48AEu]);
        RegisterBoss(new OldBitterEyeModule(), [0x48AAu]);
        RegisterBoss(new VaultWindSpiritModule(), [0x489Bu]);
        RegisterBoss(new VaultYanModule(), [0x1EBE48u]);
        RegisterBoss(new VaultBatModule(), [0x489Eu]);
        RegisterBoss(new GildedSentryModule(), [0x48B0u]);
        RegisterBoss(new GwyddneuModule(), [0x48A4u]);
        RegisterBoss(new SpiritOfThunderModule(), [0x48B5u]);
        RegisterBoss(new VaultFluidSoulModule(), [0x4895u]);
        RegisterBoss(new HexapodModule(), [0x48B3u]);
        RegisterBoss(new MobileFortressModule(), [0x48B2u]);
    }

    private sealed class VaultGargantuanModule : EncounterModule
    {
        public VaultGargantuanModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/VaultGargantuan.cs
            // TODO(BMR-CUSTOM): VaultGargantuan: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): VaultGargantuan: custom Raw.Update in 'VaultGargantuanStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43618u, HazardShape.Cone, 15f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43619u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43614u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43612u, HazardShape.Cone, 9f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43613u, HazardShape.Cone, 9f, 2.356f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43616u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43615u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class GreatGimmeCatModule : EncounterModule
    {
        public GreatGimmeCatModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/GreatGimmeCat.cs
            // TODO(BMR-CUSTOM): GreatGimmeCat: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): BaskingBeam: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 43698u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 43696u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43692u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43687u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43688u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43694u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class VaultRoadripperModule : EncounterModule
    {
        public VaultRoadripperModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/VaultRoadripper.cs
            // TODO(BMR-CUSTOM): VaultRoadripper: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): VaultRoadripper: custom Raw.Update in 'VaultRoadripperStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43641u, HazardShape.Cone, 40f, 1.571f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 4f, actionId: 43640u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43637u, HazardShape.Donut, 12f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43636u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43635u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43639u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43638u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class FastitocalonModule : EncounterModule
    {
        public FastitocalonModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/Fastitocalon.cs
            // TODO(BMR-CUSTOM): Fastitocalon: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Tremblor: untranslated component 'ConcentricAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43670u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 43668u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43659u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43660u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43661u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43662u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43672u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class PaeoniaModule : EncounterModule
    {
        public PaeoniaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/Paeonia.cs
            // TODO(BMR-CUSTOM): Paeonia: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): LevinrootRing: untranslated component 'ConcentricAOEs'
            // TODO(BMR-CUSTOM): EpicenterShock: untranslated component 'ConcentricAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43704u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43706u, HazardShape.Cone, 40f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43707u, HazardShape.Cone, 40f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 43714u, 6f));
            ActivatePersistentComponent(new Gaze(this, 43701u, invertLookAt: false));
            ActivatePersistentComponent(new Gaze(this, 43702u, invertLookAt: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43716u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43715u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class OldBitterEyeModule : EncounterModule
    {
        public OldBitterEyeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/OldBitterEye.cs
            // TODO(BMR-CUSTOM): OldBitterEye: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): HundredStoneSwingEyeOfTheThunderstorm: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 43684u, 50f, isRadial: true, ignoreImmunity: false, isDrawIn: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43685u, HazardShape.Rect, 19f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43681u, HazardShape.Rect, 20f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 65f, 4f, actionId: 43682u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43678u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43683u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43675u, HazardShape.Circle, 11f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43677u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Interrupt, ActionId = 43677u, StatusId = 0u, Severity = 4, HintCode = "interrupt" },
            ]));
        }
    }

    private sealed class VaultWindSpiritModule : EncounterModule
    {
        public VaultWindSpiritModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/VaultWindSpirit.cs
            // TODO(BMR-CUSTOM): VaultWindSpirit: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): VaultWindSpirit: custom Raw.Update in 'VaultWindSpiritStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 40f, 4f, actionId: 43623u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43625u, HazardShape.Rect, 60f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43622u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43624u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43621u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43620u, HazardShape.Rect, 14f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43626u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class VaultYanModule : EncounterModule
    {
        public VaultYanModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/VaultYan.cs
            // TODO(BMR-CUSTOM): VaultYan: custom Raw.Update in 'VaultYanStates'
            // TODO(BMR-CUSTOM): CollectSacks: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 44269u, HazardShape.Rect, 20f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
        }
    }

    private sealed class VaultBatModule : EncounterModule
    {
        public VaultBatModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/VaultBat.cs
            // TODO(BMR-CUSTOM): VaultBat: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): VaultBat: custom Raw.Update in 'VaultBatStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43629u, HazardShape.Rect, 40f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43628u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43631u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43632u, HazardShape.Cone, 40f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43627u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 60f, 4f, actionId: 43630u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43633u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class GildedSentryModule : EncounterModule
    {
        public GildedSentryModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/GildedSentry.cs
            // TODO(BMR-CUSTOM): GildedSentry: overrides CalculateModuleAIHints
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43728u, HazardShape.Rect, 75f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43719u, HazardShape.Cross, 50f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43721u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43723u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 43725u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
            ]));
        }
    }

    private sealed class GwyddneuModule : EncounterModule
    {
        public GwyddneuModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/Gwyddneu.cs
            // TODO(BMR-CUSTOM): Gwyddneu: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): ShockElectrify: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43652u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 43650u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43645u, HazardShape.Cone, 70f, 0.393f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43648u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43654u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class SpiritOfThunderModule : EncounterModule
    {
        public SpiritOfThunderModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/SpiritOfThunder.cs
            // TODO(BMR-CUSTOM): SpiritOfThunder: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): PowerLine: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 43784u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 43782u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43776u, HazardShape.Cone, 30f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43778u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43779u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43780u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43781u, HazardShape.Rect, 20f, 10f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43773u, HazardShape.Rect, 20f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43774u, HazardShape.Rect, 20f, 5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43786u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class VaultFluidSoulModule : EncounterModule
    {
        public VaultFluidSoulModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/VaultFluidSoul.cs
            // TODO(BMR-CUSTOM): VaultFluidSoul: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): VaultFluidSoul: custom Raw.Update in 'VaultFluidSoulStates'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43609u, HazardShape.Cone, 39f, 0.262f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43606u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43605u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43610u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43603u, HazardShape.Donut, 40f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43602u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 13f, 0.785f, actionId: 43607u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43608u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class HexapodModule : EncounterModule
    {
        public HexapodModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/Hexapod.cs
            // TODO(BMR-CUSTOM): Hexapod: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): PoleShift: custom AddAIHints()
            // TODO(BMR-CUSTOM): Brainjack: custom AddAIHints()
            // TODO(BMR-CUSTOM): Electromine: custom AddAIHints()
            // TODO(BMR-CUSTOM): Electromine: TemporaryObstacles
            // TODO(BMR-CUSTOM): AccelerationBomb: custom overrides on 'StayMove'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 43768u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new ForcedMarchComponent(this, 2162u, backwardStatusId: 2163u, leftStatusId: 2164u, rightStatusId: 0u, marchDistanceYalms: 12f));
            ActivatePersistentComponent(new StayMoveComponent(this, pyreticStatusId: 3802u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43759u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43769u, HazardShape.Cone, 30f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43756u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43755u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43770u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class MobileFortressModule : EncounterModule
    {
        public MobileFortressModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Dawntrail/TreasureHunt/VaultOneiron/MobileFortress.cs
            // TODO(BMR-CUSTOM): MobileFortress: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): SystematicBombardment: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): CarpetBomb: custom Update()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43726u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43727u, HazardShape.Rect, 20f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43734u, HazardShape.Rect, 10f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43735u, HazardShape.Rect, 10f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43736u, HazardShape.Rect, 10f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43737u, HazardShape.Rect, 10f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43732u, HazardShape.Rect, 10f, 20f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 43742u, 6f));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 46f, 5f, actionId: 43748u, iconId: 0u, tetherId: 0u, isTankBuster: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 43746u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 43744u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
