using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D09drownedCityOfSkalla;

/// <summary>
/// Generated from BossModReborn CFC 279 for duty 'd09drowned_city_of_skalla' (Territory 1172).
/// </summary>
public sealed class D09drownedCityOfSkallaEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d09drowned_city_of_skalla";
    public const uint MapTerritoryId = 1172u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D09drownedCityOfSkallaEncounterScript()
    {
        RegisterBoss(new D091KelpieModule(), [0x1FABu]);
        RegisterBoss(new D092TheOldOneModule(), [0x1FACu]);
        RegisterBoss(new D093HrodricPoisonTongueModule(), [0x1FAEu]);
    }

    private sealed class D091KelpieModule : EncounterModule
    {
        public D091KelpieModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-220f, 4f), 14.5f, 14.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D09DrownedCityOfSkalla/D091Kelpie.cs
            // TODO(BMR-CUSTOM): BloodyPuddle: custom AddAIHints()
            // TODO(BMR-CUSTOM): WaterPuddles: custom AddAIHints()
            // TODO(BMR-CUSTOM): HydroPush: custom AddAIHints()
            // TODO(BMR-CUSTOM): HydroPull: custom AddAIHints()
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 6f, 0f, actionId: 9755u, iconId: 0u, tetherId: 3u, isTankBuster: false));
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 4f, 0f, actionId: 9813u, iconId: 43u, tetherId: 0u, isTankBuster: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 9810u, 20f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 9809u, 20f, isRadial: false, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 9808u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D092TheOldOneModule : EncounterModule
    {
        public D092TheOldOneModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(115f, 4f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D09DrownedCityOfSkalla/D092TheOldOne.cs
            // TODO(BMR-CUSTOM): Invincibility: untranslated component 'InvincibleStatus'
            // TODO(BMR-CUSTOM): Shatterstone: custom AddAIHints()
            ActivatePersistentComponent(new AddsPriorityComponent(this, [0x1FADu], priority: 10));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9817u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9815u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 9819u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 9818u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class D093HrodricPoisonTongueModule : EncounterModule
    {
        public D093HrodricPoisonTongueModule()
            : base(ArenaBoundsSpec.Circle(new Vector2(479f, 4f), 20f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D09DrownedCityOfSkalla/D093HrodricPoisonTongue.cs
            // TODO(BMR-CUSTOM): ChaosBaits: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9826u, HazardShape.Rect, 65f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new Gaze(this, 9829u, invertLookAt: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9828u, HazardShape.Circle, 17f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9827u, HazardShape.Cone, 50f, 0.698f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 9825u, HazardShape.Cone, 17f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }
}
