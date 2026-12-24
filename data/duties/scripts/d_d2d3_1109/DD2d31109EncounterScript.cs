using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.DD2d31109;

/// <summary>
/// Generated from BossModReborn CFC 31 for duty 'd_d2d3_1109' (Territory 1109).
/// </summary>
public sealed class DD2d31109EncounterScript : MultiBossEncounterScript
{
    public const string Key = "d_d2d3_1109";
    public const uint MapTerritoryId = 1109u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public DD2d31109EncounterScript()
    {
        RegisterBoss(new D051DemonTomeModule(), [0xE82u]);
        RegisterBoss(new D052ByblosModule(), [0xE83u]);
        RegisterBoss(new D053EverlivingBibliotaphModule(), [0xE84u]);
    }

    private sealed class D051DemonTomeModule : EncounterModule
    {
        public D051DemonTomeModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D05GreatGubalLibrary/D051DemonTome.cs
            // TODO(BMR-CUSTOM): DisclosureSpin: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ThinIce: untranslated component 'ThinIce'
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4818u, HazardShape.Rect, 20.5f, 11f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 3519u, 20f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3521u, HazardShape.Rect, 57.84f, 3.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3520u, HazardShape.Rect, 57.84f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 3961u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D052ByblosModule : EncounterModule
    {
        public D052ByblosModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D05GreatGubalLibrary/D052Byblos.cs
            // TODO(BMR-CUSTOM): D052Byblos: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): Bibliocide: custom AddAIHints()
            // TODO(BMR-CUSTOM): PageTear: custom AddAIHints()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 0u, iconId: 0u, tetherId: 3u, isTankBuster: false));
            ActivatePersistentComponent(new VoidzoneComponent(this, 3f, entityDataId: 4293u, dropActionId: 0u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 5058u, HazardShape.Rect, 24.2f, 1.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 4165u, HazardShape.Cone, 12f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 4f, actionId: 4163u, iconId: 0u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new CleaveComponent(this, 4159u, HazardShape.Cone, 8f, 0.785f));
        }
    }

    private sealed class D053EverlivingBibliotaphModule : EncounterModule
    {
        public D053EverlivingBibliotaphModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Heavensward/Dungeon/D05GreatGubalLibrary/D053TheEverlivingBibliotaph.cs
            // TODO(BMR-CUSTOM): D053EverlivingBibliotaph: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): VoidCall: custom Update()
            // TODO(BMR-CUSTOM): VoidSpark: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): VoidSparkBait: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3531u, HazardShape.Rect, 41f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CleaveComponent(this, 3532u, HazardShape.Cone, 7.5f, 0.785f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3535u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3529u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 3528u, HazardShape.Donut, 25f, 12f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }
}
