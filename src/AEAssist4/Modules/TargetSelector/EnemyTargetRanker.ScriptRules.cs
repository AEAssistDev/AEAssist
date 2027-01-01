using AEAssist4.Mechanics;

namespace AEAssist4.TargetSelector;

/// <summary>Bind immutable stage declarations once per script activation or reload.</summary>
internal sealed partial class EnemyTargetRanker
{
    private DutyEcsBlueprint? _scriptBlueprint;
    private uint _scriptTerritoryId;
    private IDutyTargetRule[]? _scriptRules;

    internal bool HasScriptRules => _scriptRules is not null;

    internal bool BindScriptRules(uint territoryId, uint? contentId, DutyEcsBlueprint? blueprint)
    {
        if (blueprint is not null && (blueprint.TerritoryId != 0 && blueprint.TerritoryId != territoryId
            || blueprint.ContentId != 0 && blueprint.ContentId != contentId))
            blueprint = null;
        if (ReferenceEquals(_scriptBlueprint, blueprint) && _scriptTerritoryId == territoryId)
            return false;

        _scriptBlueprint = blueprint;
        _scriptTerritoryId = territoryId;
        _scriptRules = null;
        if (blueprint is not { TargetRuleSpecs.Count: > 0 })
            return true;

        _dutyRules.TryGetValue(territoryId, out var builtIn);
        var rules = new List<IDutyTargetRule>(blueprint.TargetRuleSpecs.Count + (builtIn?.Length ?? 0));
        foreach (var spec in blueprint.TargetRuleSpecs)
            rules.Add(new DeclarativeDutyTargetRule(spec, territoryId));
        if (builtIn is not null)
            rules.AddRange(builtIn);
        _scriptRules = rules.ToArray();
        return true;
    }

    private bool TryGetRules(uint territoryId, out IDutyTargetRule[] rules)
    {
        if (_scriptRules is not null && territoryId == _scriptTerritoryId)
        {
            rules = _scriptRules;
            return true;
        }
        return _dutyRules.TryGetValue(territoryId, out rules!);
    }
}
