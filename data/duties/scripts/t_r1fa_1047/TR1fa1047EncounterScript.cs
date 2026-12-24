using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.TR1fa1047;

/// <summary>
/// Generated from BossModReborn CFC 58 for duty 't_r1fa_1047' (Territory 1047).
/// </summary>
public sealed class TR1fa1047EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "t_r1fa_1047";
    public const uint MapTerritoryId = 1047u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public TR1fa1047EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 21f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: RealmReborn/Trial/T03GarudaN/T03GarudaN.cs
        // TODO(BMR-CUSTOM): T03GarudaN: overrides CalculateModuleAIHints
        // TODO(BMR-CUSTOM): EyeOfTheStorm: untranslated component 'GenericAOEs'
        // TODO(BMR-CUSTOM): Friction: custom AddAIHints()
        ActivatePersistentComponent(new SimpleAoeComponent(this, 661u, HazardShape.Circle, 24.7f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 660u, HazardShape.Cone, 31.7f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new LineOfSightAoeComponent(this, 667u, 31.7f, [0xEDu], mode: LineOfSightMode.Radial));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 659u, HazardShape.Cone, 11.7f, 0.785f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CleaveComponent(this, 657u, HazardShape.Cone, 11.7f, 1.047f));
    }
}
