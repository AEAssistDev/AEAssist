using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.D04domaCastle;

/// <summary>
/// Generated from BossModReborn CFC 241 for duty 'd04doma_castle' (Territory 1144).
/// </summary>
public sealed class D04domaCastleEncounterScript : MultiBossEncounterScript
{
    public const string Key = "d04doma_castle";
    public const uint MapTerritoryId = 1144u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public D04domaCastleEncounterScript()
    {
        RegisterBoss(new D041MagitekRearguardModule(), [0x1BCCu]);
        RegisterBoss(new D042MagitekHexadroneModule(), [0x1BD0u]);
        RegisterBoss(new D043HypertunedGrynewahtModule(), [0x1BD4u]);
    }

    private sealed class D041MagitekRearguardModule : EncounterModule
    {
        public D041MagitekRearguardModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(124.64f, 17.54f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D04DomaCastle/D041MagitekRearguard.cs
            // TODO(BMR-CUSTOM): SelfDetonate: untranslated component 'Circle6'
            // TODO(BMR-CUSTOM): GarleanFire: untranslated component 'Circle6'
            ActivatePersistentComponent(new VoidzoneComponent(this, 0.9f, entityDataId: 7118u, dropActionId: 0u));
            ActivatePersistentComponent(new CleaveComponent(this, 8349u, HazardShape.Rect, 43.5f, 3f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8353u, HazardShape.Rect, 45.9f, 1f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D042MagitekHexadroneModule : EncounterModule
    {
        public D042MagitekHexadroneModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-240f, 130.5f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D04DomaCastle/D042MagitekHexadrone.cs
            // TODO(BMR-CUSTOM): ChainMine: untranslated component 'GenericAOEs'
            ActivatePersistentComponent(new TowerComponent(this, 8357u, defaultRadiusYalms: 6f, defaultMinSoakers: 1, defaultMaxSoakers: 1));
            ActivatePersistentComponent(new StackWithIconComponent(this, 62u, 8355u, 6f, durationSec: 5.1f));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8354u, HazardShape.Circle, 8.24f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }

    private sealed class D043HypertunedGrynewahtModule : EncounterModule
    {
        public D043HypertunedGrynewahtModule()
            : base(ArenaBoundsSpec.Rect(new Vector2(-240f, -198f), 19.5f, 19.5f))
        {
            RegisterComponents();
        }

        protected override void OnInitializeComponents() => RegisterComponents();

        private void RegisterComponents()
        {
            // Source: Stormblood/Dungeon/D04DomaCastle/D043HypertunedGrynewaht.cs
            // TODO(BMR-CUSTOM): Gunsaw: untranslated component 'GenericBaitAway'
            // TODO(BMR-CUSTOM): ChainMine: custom AddAIHints()
            // TODO(BMR-CUSTOM): Chainsaw: untranslated component 'GenericAOEs'
            // TODO(BMR-CUSTOM): ThermobaricChargeBait: custom AddAIHints()
            ActivatePersistentComponent(new SpreadFromIconComponent(this, 99u, 6f, durationSec: 4f, clearActionId: 8365u));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8369u, HazardShape.Rect, 20f, 4f, 0f, AoeOriginSource.SourceActor, isChargeRect: true));
            ActivatePersistentComponent(new SimpleAoeComponent(this, 8367u, HazardShape.Circle, 30f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        }
    }
}
