using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D06alaMhigo;

/// <summary>
/// Generated from BossModReborn CFC 247 for duty 'd06ala_mhigo' (Territory 1146).
/// </summary>
public sealed class D06alaMhigoEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d06ala_mhigo";
    public const uint MapTerritoryId = 1146u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D06alaMhigoEncounterScript()
    {
        RegisterBoss(new D061MagitekScorpionModule(), [0x1BA4u]);
        RegisterBoss(new D062AulusMalAsinaModule(), [0x1BA6u]);
        RegisterBoss(new D063ZenosYaeGalvusModule(), [0x1BAAu]);
    }

    private sealed class D061MagitekScorpionModule : EncounterModule
    {
        public D061MagitekScorpionModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D06AlaMhigo/D061MagitekScorpion.cs
            // TODO(BMR-CUSTOM): TargetSearch: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): TailLaser: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 2008685u, dropActionId: 8263u));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8269u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D062AulusMalAsinaModule : EncounterModule
    {
        public D062AulusMalAsinaModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D06AlaMhigo/D062AulusMalAsina.cs
            // TODO(BMR-CUSTOM): MindJack: custom AddAIHints()
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 8286u, 5f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8276u, HazardShape.Rect, 45.6f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8283u, HazardShape.Donut, 15.6f, 11.4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8282u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8271u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D063ZenosYaeGalvusModule : EncounterModule
    {
        public D063ZenosYaeGalvusModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(250f, -353f), 22.5f, 22.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D06AlaMhigo/D063ZenosYaeGalvus.cs
            // TODO(BMR-CUSTOM): LightlessSparkBaitaway: custom AddAIHints()
            // TODO(BMR-CUSTOM): VeinSplitter2: untranslated component 'VeinSplitter'
            // TODO(BMR-CUSTOM): VeinSplitter1: untranslated component 'VeinSplitter'
            // TODO(BMR-CUSTOM): ArtOfTheSword: untranslated component 'GenericBaitAway'
            // TODO(BMR-CUSTOM): ArtOfTheStorm2: untranslated component 'ArtOfTheStorm'
            // TODO(BMR-CUSTOM): ArtOfTheStorm1: untranslated component 'ArtOfTheStorm'
            // TODO(BMR-CUSTOM): UnmovingTroikaLast: untranslated component 'UnmovingTroika'
            // TODO(BMR-CUSTOM): UnmovingTroikaSecond: untranslated component 'UnmovingTroika'
            // TODO(BMR-CUSTOM): UnmovingTroikaFirst: custom AddAIHints()
            // TODO(BMR-CUSTOM): ArtOfTheSwell2: untranslated component 'ArtOfTheSwell'
            // TODO(BMR-CUSTOM): ArtOfTheSwell1: untranslated component 'ArtOfTheSwell'
            // TODO(BMR-CUSTOM): ArenaChange: custom Update()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 40.96f, 0.785f, actionId: 8299u, iconId: 0u, tetherId: 41u, isTankBuster: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8299u, HazardShape.Cone, 40.96f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 8288u, HazardShape.Cone, 9.96f, 1.047f));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8301u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 8304u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
