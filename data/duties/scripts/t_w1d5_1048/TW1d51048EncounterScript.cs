using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.TW1d51048;

/// <summary>
/// Generated from BossModReborn CFC 830 for duty 't_w1d5_1048' (Territory 1048).
/// </summary>
public sealed class TW1d51048EncounterScript : MultiBossEncounterScript
{
    public const string Key = "t_w1d5_1048";
    public const uint MapTerritoryId = 1048u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public TW1d51048EncounterScript()
    {
        RegisterBoss(new T04PortaDecumana1Module(), [0x38FBu]);
        RegisterBoss(new T04PortaDecumana2Module(), [0x3900u]);
    }

    private sealed class T04PortaDecumana1Module : EncounterModule
    {
        public T04PortaDecumana1Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(-772f, -600f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Trial/T04PortaDecumana/T04PortaDecumana1.cs
            // TODO(BMR-CUSTOM): T04PortaDecumana1: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): T04PortaDecumana1: overrides CalculateModuleAIHints
            // TODO(BMR-CUSTOM): VulcanBurst: custom AddAIHints()
            ActivatePersistentComponent(new KnockbackComponent(this, 29003u, 15f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28983u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28997u, HazardShape.Circle, 23f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28980u, HazardShape.Donut, 25f, 12.5f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29001u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29000u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28981u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 28999u, HazardShape.Circle, 25f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29002u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28996u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 28998u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }

    private sealed class T04PortaDecumana2Module : EncounterModule
    {
        public T04PortaDecumana2Module()
            : base(ArenaBoundsSpec.Circle(new Vector2(-704f, 480f), 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: RealmReborn/Trial/T04PortaDecumana/T04PortaDecumana2.cs
            // TODO(BMR-CUSTOM): T04PortaDecumana2: dynamic Arena.Bounds changes
            // TODO(BMR-CUSTOM): Ultima: untranslated component 'CastHint'
            // TODO(BMR-CUSTOM): Explosion: custom AddAIHints()
            // TODO(BMR-CUSTOM): Aetheroplasm: custom AddAIHints()
            // TODO(BMR-CUSTOM): AethericBoom: custom AddAIHints()
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29021u, HazardShape.Circle, 16f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29020u, HazardShape.Rect, 40f, 6f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29019u, HazardShape.Rect, 40f, 2f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new KnockbackComponent(this, 29015u, 30f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
            ActivatePersistentComponent(new StackWithCastComponent(this, 29014u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 29012u, 6f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29008u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29009u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 29010u, HazardShape.Rect, 40f, 3f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
            ActivatePersistentComponent(new CombatHintsComponent(this, [
                new CombatHintRule { Kind = CombatHintKind.TankBuster, ActionId = 29023u, StatusId = 0u, Severity = 4, HintCode = "tankbuster" },
                new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 29022u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
            ]));
        }
    }
}
