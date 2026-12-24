using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Deepdungeon774;

/// <summary>
/// Generated from BossModReborn CFC 546 for duty 'deepdungeon_774' (Territory 774).
/// </summary>
public sealed class Deepdungeon774EncounterScript : EncounterModule, IEncounterScript
{
    public const string Key = "deepdungeon_774";
    public const uint MapTerritoryId = 774u;

    public string DutyKey => Key;
    public uint TerritoryId => MapTerritoryId;

    public Deepdungeon774EncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(0f, 0f), 20f))
    {
        RegisterComponents();
    }

    public void ApplyStrategy(DutyStrategySelection? selection) => ApplyStrategySelection(selection);
    public new void ResetRun() => base.ResetRun();
    protected override void OnInitializeComponents() => RegisterComponents();

    private void RegisterComponents()
    {
        // Source: Stormblood/DeepDungeon/DD70Kenko.cs
        // TODO(BMR-CUSTOM): HoundOutOfHell: custom AddAIHints()
        // TODO(BMR-CUSTOM): Devour: untranslated component 'GenericBaitAway'
        // TODO(BMR-CUSTOM): InnerspaceVoidzone: custom Update()
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Rect, 20f, 7f, actionId: 12206u, iconId: 0u, tetherId: 0u, isTankBuster: false));
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 12207u, 3f));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 12203u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new SimpleAoeComponent(this, 12205u, HazardShape.Cone, 15f, 1.047f, 0f, AoeOriginSource.SourceActor, isChargeRect: false));
        ActivatePersistentComponent(new CombatHintsComponent(this, [
            new CombatHintRule { Kind = CombatHintKind.Raidwide, ActionId = 12208u, StatusId = 0u, Severity = 3, HintCode = "raidwide" },
        ]));
    }
}
