using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;

namespace AEAssist4.TargetSelector;

// 泰坦歼灭战：优先击破花岗石牢，即使石牢未标为敌对或未进入敌对列表。
[Service(typeof(IDutyTargetRule))]
internal sealed class TitanHardTargetRule : IDutyTargetRule
{
    private const uint TerritoryId = 293;
    private const uint ContentId = 60;
    private const uint GraniteGaolDataId = 1505;

    public IReadOnlyCollection<uint> TerritoryIds { get; } = [TerritoryId];

    public bool IsMechanicTarget(in CombatFrame frame, in EntitySnapshot candidate) =>
        frame.Header.TerritoryId == TerritoryId && frame.Encounter.ContentId is null or ContentId
        && candidate.DataId == GraniteGaolDataId;

    public int? GetPriority(in CombatFrame frame, in EntitySnapshot candidate) =>
        IsMechanicTarget(frame, candidate) ? 1 : 0;
}
